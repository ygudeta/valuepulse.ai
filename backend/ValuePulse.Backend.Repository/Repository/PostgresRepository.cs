using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Connectors.Model.Postgres;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// Repository for extracting and saving Postgres metadata to a graph database.
    /// Refactored to delegate heavy compute (AI, Profiling, Vectors) to the Job Scheduler.
    /// </summary>
    public class PostgresRepository : IConnectionRepository
    {
        private readonly ILogger<PostgresRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ITableJobScheduler _tableJobScheduler;

        public PostgresRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<PostgresRepository> logger,
            SqlGlotClient sqlGlotClient,
            ITableJobScheduler tableJobScheduler)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
            _tableJobScheduler = tableJobScheduler;
        }

        private string GenerateDeterministicKey(string canonicalString)
        {
            using (var sha256 = SHA256.Create())
            {
                var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(canonicalString));
                return Convert.ToBase64String(hashBytes)
                    .Replace('+', '-')
                    .Replace('/', '_')
                    .TrimEnd('=');
            }
        }

        public async Task<string> SaveMetadataAsync(long connectionId, ConnectionDB authConnection, CancellationToken cancellationToken)
        {
            _logger.LogInformation("Starting metadata extraction for Postgres connection {ConnectionId}", connectionId);

            // 1. Setup local variables
            var connection = await _context.Connections.FindAsync(connectionId);
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };
            string connectionString = builder.ConnectionString;

            // 2. Fetch the current ACTIVE parent job to link child tasks
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 3. Upsert Database Vertex
            string dbCanonical = $"postgres|{connectionId}|{authConnection.Resource.Database}";
            string dbKey = GenerateDeterministicKey(dbCanonical);
            var dbVertex = new DatabaseVertex
            {
                Key = dbKey,
                ConnectionId = connectionId.ToString(),
                Name = authConnection.Resource.Database,
                Type = "Postgres",
                Host = builder.Host,
                LastSeenAt = DateTime.UtcNow,
                CreatedDate = DateTime.UtcNow
            };
            string dbId = await _graphService.UpsertVertexAsync("Database", dbKey, dbVertex);

            // 4. Begin Schema Extraction
            using var context = new InfoSchemaDbContext(connectionString);
            var userSchemas = await context.Schemata
                .Where(s => s.SchemaName != "information_schema" && s.SchemaName != "pg_catalog" && s.SchemaName != "pg_toast" && !s.SchemaName.StartsWith("pg_temp"))
                .Select(s => s.SchemaName)
                .ToListAsync(cancellationToken);

            foreach (var schemaName in userSchemas)
            {
                string schemaCanonical = $"{dbCanonical}|{schemaName}";
                string schemaKey = GenerateDeterministicKey(schemaCanonical);
                var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schemaName, DbName = authConnection.Resource.Database, LastSeenAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow };
                string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

                var tables = await context.Tables.Where(t => t.table_schema == schemaName).ToListAsync(cancellationToken);

                // Prefetch schema-wide constraints to avoid N+1 inside the loop
                var allConstraints = await context.TableConstraints.Where(c => c.table_schema == schemaName).ToListAsync(cancellationToken);
                var keyColumnUsages = await context.KeyColumnUsages.Where(kcu => kcu.table_schema == schemaName).ToListAsync(cancellationToken);
                var referentialConstraints = await context.ReferentialConstraints.Where(rc => rc.constraint_schema == schemaName).ToListAsync(cancellationToken);
                var constraintColumnUsages = await context.ConstraintColumnUsages.Where(ccu => ccu.table_schema == schemaName).ToListAsync(cancellationToken);

                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

                // 5. Parallel Table Processing
                await Parallel.ForEachAsync(tables, parallelOptions, async (t, ct) =>
                {
                    using var scope = _serviceProvider.CreateScope();
                    var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                    var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                    try
                    {
                        using var tableContext = new InfoSchemaDbContext(connectionString);
                        await using var npgConnection = new NpgsqlConnection(connectionString);
                        await npgConnection.OpenAsync(ct);

                        string tableCanonical = $"{schemaCanonical}|{t.table_name}";
                        string tableKey = GenerateDeterministicKey(tableCanonical);
                        string tableId = $"Table/{tableKey}";
                        string tableFullName = $"{t.table_catalog}.{t.table_schema}.{t.table_name}";

                        var columns = await tableContext.Columns
                            .Where(c => c.table_schema == schemaName && c.table_name == t.table_name)
                            .OrderBy(c => c.ordinal_position)
                            .ToListAsync(ct);

                        var pgStats = DatabaseStatsCollector.GetPostgresTableStats(npgConnection)
                            .FirstOrDefault(s => s.TableName == t.table_name && s.SchemaName == t.table_schema);

                        // A. Save Table Vertex (Basic Info)
                        var tableVertex = new TableVertex
                        {
                            Key = tableKey,
                            Name = t.table_name,
                            FullName = tableFullName,
                            Type = t.table_type,
                            DataBaseName = t.table_catalog,
                            SchemaName = t.table_schema,
                            Summary = null, // Populated by AI job later
                            LastSeenAt = DateTime.UtcNow,
                            CreatedDate = DateTime.UtcNow,
                            RowCount = pgStats?.EstimatedRowCount ?? 0
                        };
                        await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                        await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                        // B. Save Columns
                        foreach (var col in columns)
                        {
                            string columnCanonical = $"{tableCanonical}|{col.column_name}";
                            string columnKey = GenerateDeterministicKey(columnCanonical);
                            var columnVertex = new ColumnVertex
                            {
                                Key = columnKey,
                                Name = col.column_name,
                                DataType = col.data_type,
                                IsNullable = col.is_nullable,
                                OrdinalPosition = col.ordinal_position,
                                LastSeenAt = DateTime.UtcNow,
                                CreatedDate = DateTime.UtcNow
                            };

                            // Map Primary Key
                            var pkConstraint = allConstraints.FirstOrDefault(c => c.table_name == t.table_name && c.constraint_type == "PRIMARY KEY" && keyColumnUsages.Any(k => k.constraint_name == c.constraint_name && k.column_name == col.column_name));
                            if (pkConstraint != null) columnVertex.IsPrimaryKey = true;

                            // Map Foreign Key
                            var fkConstraint = allConstraints.FirstOrDefault(c => c.table_name == t.table_name && c.constraint_type == "FOREIGN KEY" && keyColumnUsages.Any(k => k.constraint_name == c.constraint_name && k.column_name == col.column_name));
                            if (fkConstraint != null)
                            {
                                var referential = referentialConstraints.FirstOrDefault(rc => rc.constraint_name == fkConstraint.constraint_name);
                                if (referential != null)
                                {
                                    var target = constraintColumnUsages.FirstOrDefault(cu => cu.constraint_name == referential.unique_constraint_name);
                                    if (target != null)
                                    {
                                        columnVertex.IsForeignKey = true;
                                        columnVertex.ReferencedSchema = target.table_schema;
                                        columnVertex.ReferencedTable = target.table_name;
                                        columnVertex.ReferencedColumn = target.column_name;
                                    }
                                }
                            }

                            string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                            await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                        }

                        // C. Data Quality Rule Suggestions
                        if (!await _graphService.TableHasRulesAsync(tableId))
                        {
                            await scopedRuleService.SuggestAndSaveInitialRulesAsync(tableId, tableFullName);
                        }

                        // D. Stats
                        if (pgStats != null)
                        {
                            string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                            var statsVertex = new TableStatsVertex
                            {
                                Key = statsKey,
                                TableSizeInBytes = pgStats.TableSizeInBytes,
                                TableName = pgStats.TableName,
                                SchemaName = pgStats.SchemaName,
                                DeadRowCount = pgStats.DeadRowCount,
                                EstimatedRowCount = pgStats.EstimatedRowCount,
                                LastActivityTimestamp = pgStats.LastActivityTimestamp,
                                LiveRowCount = pgStats.LiveRowCount,
                                LastSeenAt = DateTime.UtcNow
                            };
                            string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, statsVertex);
                            await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);
                        }

                        // E. Enqueue Pipeline Jobs
                        if (parentJobId > 0)
                        {
                            scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "postgresql");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "CRITICAL FAILURE processing Postgres table {TableName}", t.table_name);
                    }
                });
            }
            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };

            await using var npgConnection = new NpgsqlConnection(builder.ConnectionString);
            await npgConnection.OpenAsync(cancellationToken);
            await npgConnection.CloseAsync();
            return true;
        }

        public async Task<QueryModel> ExecutePostgresQueryAsync(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            return await ExecuteInternal(authConnection, request, true, cancellationToken);
        }

        public async Task<QueryModel> ExecuteQueryWithoutPaging(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            return await ExecuteInternal(authConnection, request, false, cancellationToken);
        }

        private async Task<QueryModel> ExecuteInternal(ConnectionDB authConnection, QueryRequestModel request, bool usePaging, CancellationToken cancellationToken)
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            var columns = new List<ColumnInfo>();
            var rows = new List<List<object>>();
            bool success = false;
            string errorMessage = null;

            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Postgres);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);

            var transpileRequest = new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect };
            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var finalSql = transpileResponse.TranspiledSql;

            if (usePaging)
            {
                var pgLimit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 100;
                var paginationRequest = new PaginationRequest { Sql = finalSql, Dialect = dialect, Limit = pgLimit, Offset = Math.Max(request.Skip, 0) };
                var pagedResult = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);
                finalSql = pagedResult.PaginatedSql;
            }

            try
            {
                // read-only runs (verified answers) use the strict check: no "allow when the parser is down" fallback
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Postgres.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "postgres", cancellationToken);
                if (!isSafe) throw new InvalidOperationException("Unsafe SQL query detected.");

                await using var connection = new NpgsqlConnection(builder.ConnectionString);
                await connection.OpenAsync(cancellationToken);

                // stored SQL served to other people (verified answers) runs in a READ ONLY transaction that is rolled back,
                // so the database itself refuses any write that got past the checks above
                await using var readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Postgres, request.ReadOnlyTransaction, cancellationToken);

                await using var command = readOnlyScope.Enlist(new NpgsqlCommand(finalSql, connection));
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);

                for (int i = 0; i < reader.FieldCount; i++)
                {
                    columns.Add(new ColumnInfo { Name = reader.GetName(i), Type = reader.GetDataTypeName(i) });
                }

                while (await reader.ReadAsync(cancellationToken))
                {
                    var row = new List<object>();
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        row.Add(await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i));
                    }
                    rows.Add(row);
                }
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.ErrorMessage = ex.Message;
            }
            finally
            {
                stopwatch.Stop();
                queryModel.Success = success;
                queryModel.ExecutedSql = finalSql;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                queryModel.Output = new OutputModel
                {
                    Columns = new ColumnDataModel { Total = columns.Count, Data = columns },
                    Rows = new RowDataModel { Total = rows.Count.ToString(), Data = rows }
                };

                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, transpileResponse.TranspiledSql);
            }
            return queryModel;
        }

        /// <summary>
        /// A query whose rows are read as they arrive (large results, Arrow streaming) instead of held in memory. Same
        /// normalisation, safety check and paging as <see cref="ExecuteQuery"/>, with a higher row cap; the caller reads
        /// <see cref="StreamingQuery.Reader"/> and calls <see cref="StreamingQuery.CompleteAsync"/> with the row count.
        /// </summary>
        /// <summary>An unopened connection to the source (bulk loading a WorkIQ sheet as a table).</summary>
        public System.Data.Common.DbConnection CreateConnection(ConnectionDB authConnection)
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };
            return new NpgsqlConnection(builder.ConnectionString);
        }

        /// <summary>Runs one statement that returns no rows (write-back: CREATE VIEW / CREATE TABLE AS). The caller validates it.</summary>
        public async Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken)
        {
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 600 };
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                SslMode = SslMode.Prefer
            };
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Postgres);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            // read-only runs (agents' run_query) use the strict check: no "allow when the parser is down" fallback
            if (!(request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Postgres.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "postgres", cancellationToken)))
                throw new InvalidOperationException("Unsafe SQL query detected.");

            var stopwatch = Stopwatch.StartNew();
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            // a read-only run stays in its read-only (or always rolled back) transaction until the stream is completed
            ReadOnlyScope readOnlyScope;
            try { readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Postgres, request.ReadOnlyTransaction, cancellationToken); }
            catch { await connection.DisposeAsync(); throw; }
            var command = readOnlyScope.Enlist(new NpgsqlCommand(paged.PaginatedSql, connection) { CommandTimeout = 300 });
            System.Data.Common.DbDataReader reader;
            try { reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken); }
            catch (Exception ex)
            {
                await command.DisposeAsync(); await readOnlyScope.DisposeAsync(); await connection.DisposeAsync();
                await LogQueryAsync(request, stopwatch.Elapsed, 0, false, ex.Message, transpiled.TranspiledSql);
                throw;
            }
            return new StreamingQuery(reader, paged.PaginatedSql, async (rows, ok, error) =>
            {
                stopwatch.Stop();
                await reader.DisposeAsync(); await command.DisposeAsync(); await readOnlyScope.DisposeAsync(); await connection.DisposeAsync();
                await LogQueryAsync(request, stopwatch.Elapsed, rows, ok, error, transpiled.TranspiledSql);
            });
        }

        private async Task LogQueryAsync(QueryRequestModel request, TimeSpan duration, int rowCount, bool success, string errorMessage, string normalizedSql)
        {
            QueryAudit.Record(request, rowCount, success, normalizedSql);
            try
            {
                var dialect = request.Dialect ?? "postgres";
                var queryType = await _sqlGlotClient.DetermineQueryTypeAsync(request.Input, dialect);

                var queryLog = new QueryLogDocument
                {
                    _key = Guid.NewGuid().ToString(),
                    Timestamp = DateTimeOffset.UtcNow,
                    UserId = request.UserId ?? "anonymous",
                    SessionId = request.SessionId,
                    QueryText = request.Input,
                    NormalizedQuery = normalizedSql,
                    Dialect = dialect,
                    QueryType = queryType,
                    Source = request.UserPrompt != null ? QueryLogSource.Agent : QueryLogSource.UI,
                    ExecutionStats = new QueryExecutionStats { Duration = duration, RowCount = rowCount, Success = success, ErrorMessage = errorMessage },
                    Context = new QueryContext { ClientIp = request.ClientIp, Purpose = "exploration", UserPrompt = request.UserPrompt },
                    ProductId = request.ProductId,
                    DatabaseId = request.DatabaseId,
                    SchemaName = request.SchemaName,
                    TableName = request.TableName,
                    TableId = request.TableId
                };
                await _graphService.CreateVertexAsync("QueryLog", queryLog);
            }
            catch (Exception logEx) { _logger.LogError(logEx, "Failed to log query."); }
        }
    }
}

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>An open query being read row by row; dispose through <see cref="CompleteAsync"/> (logs the run).</summary>
    public sealed class StreamingQuery
    {
        private readonly Func<int, bool, string, Task> _complete;
        private bool _done;
        public System.Data.Common.DbDataReader Reader { get; }
        public string ExecutedSql { get; }
        public StreamingQuery(System.Data.Common.DbDataReader reader, string sql, Func<int, bool, string, Task> complete) { Reader = reader; ExecutedSql = sql; _complete = complete; }
        public async Task CompleteAsync(int rows, bool success, string error = null)
        {
            if (_done) return;
            _done = true;
            await _complete(rows, success, error);
        }
    }
}
