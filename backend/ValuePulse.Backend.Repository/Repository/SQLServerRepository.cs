using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.DB;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Connectors.SqLGlot;
using System.Diagnostics;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.DataQuality;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// Repository for extracting and saving SQL Server metadata to a graph database.
    /// Refactored to delegate heavy compute (AI, Profiling, Vectors) to the Job Scheduler.
    /// </summary>
    public class SQLServerRepository : IConnectionRepository
    {
        private readonly ILogger<SQLServerRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ITableJobScheduler _tableJobScheduler;

        public SQLServerRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<SQLServerRepository> logger,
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
            // 1. Setup local variables
            var connection = await _context.Connections.FindAsync(connectionId);
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false
            };
            string connectionString = builder.ConnectionString;
            var metadataExtractor = new SqlServerMetadataExtractor(connectionString);

            // 2. Fetch the current ACTIVE parent job to link child tasks
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 3. Upsert Database
            string dbCanonical = $"sqlserver|{connectionId}|{authConnection.Resource.Database}";
            string dbKey = GenerateDeterministicKey(dbCanonical);
            var dbVertex = new DatabaseVertex
            {
                Key = dbKey,
                ConnectionId = connectionId.ToString(),
                Name = authConnection.Resource.Database,
                Type = "SQL Server",
                Host = authConnection.Resource.Host,
                CreatedDate = DateTime.UtcNow
            };
            string dbId = await _graphService.UpsertVertexAsync("Database", dbKey, dbVertex);

            // 4. Begin Extraction
            var schemas = await metadataExtractor.GetSchemasAsync(cancellationToken);
            var allColumns = await metadataExtractor.GetColumnsAsync(schemas, cancellationToken);
            var allPrimaryKeys = await metadataExtractor.GetPrimaryKeysAsync(schemas, cancellationToken);
            var allForeignKeys = await metadataExtractor.GetForeignKeysAsync(schemas, cancellationToken);

            foreach (var schemaName in schemas)
            {
                string schemaCanonical = $"{dbCanonical}|{schemaName}";
                string schemaKey = GenerateDeterministicKey(schemaCanonical);
                var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schemaName, DbName = authConnection.Resource.Database, CreatedDate = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow };
                string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

                var tables = await metadataExtractor.GetTablesBySchemaAsync(schemaName, cancellationToken);
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

                // 5. Parallel Table Processing
                await Parallel.ForEachAsync(tables, parallelOptions, async (table, ct) =>
                {
                    using var scope = _serviceProvider.CreateScope();
                    var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                    var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                    try
                    {
                        string tableCanonical = $"{schemaCanonical}|{table.Name}";
                        string tableKey = GenerateDeterministicKey(tableCanonical);
                        string tableId = $"Table/{tableKey}";
                        string tableFullName = $"{authConnection.Resource.Database}.{table.Schema}.{table.Name}";

                        // A. Save Table Vertex (Basic Info)
                        var tableVertex = new TableVertex
                        {
                            Key = tableKey,
                            Name = table.Name,
                            FullName = tableFullName,
                            Type = "BASE TABLE",
                            Summary = null, // Populated by AI job later
                            SchemaName = table.Schema,
                            DataBaseName = authConnection.Resource.Database,
                            LastSeenAt = DateTime.UtcNow,
                            CreatedDate = DateTime.UtcNow,
                            RowCount = table.RowCount
                        };
                        await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                        await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                        // B. Save Columns
                        var tableColumns = allColumns.Where(c => c.Schema == table.Schema && c.Table == table.Name).ToList();
                        var tablePrimaryKeys = allPrimaryKeys.Where(pk => pk.Schema == table.Schema && pk.Table == table.Name).ToList();
                        var tableForeignKeys = allForeignKeys.Where(fk => fk.Schema == table.Schema && fk.Table == table.Name).ToList();

                        foreach (var col in tableColumns)
                        {
                            string columnCanonical = $"{tableCanonical}|{col.Name}";
                            string columnKey = GenerateDeterministicKey(columnCanonical);
                            var columnVertex = new ColumnVertex
                            {
                                Key = columnKey,
                                Name = col.Name,
                                DataType = col.DataType,
                                IsNullable = col.IsNullable.ToString(),
                                IsPrimaryKey = tablePrimaryKeys.Any(pk => pk.Column == col.Name),
                                IsForeignKey = tableForeignKeys.Any(fk => fk.Column == col.Name),
                                LastSeenAt = DateTime.UtcNow,
                                CreatedDate = DateTime.UtcNow
                            };

                            var fkInfo = tableForeignKeys.FirstOrDefault(fk => fk.Column == col.Name);
                            if (fkInfo != null)
                            {
                                columnVertex.ReferencedSchema = fkInfo.ReferencedSchema;
                                columnVertex.ReferencedTable = fkInfo.ReferencedTable;
                                columnVertex.ReferencedColumn = fkInfo.ReferencedColumn;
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
                        string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                        var tableStatsVertex = new TableStatsVertex
                        {
                            Key = statsKey,
                            TableName = table.Name,
                            SchemaName = table.Schema,
                            EstimatedRowCount = table.RowCount,
                            LiveRowCount = table.RowCount,
                            LastActivityTimestamp = table.LastModifiedAt,
                            LastSeenAt = DateTime.UtcNow
                        };
                        string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                        await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                        // E. Enqueue Pipeline Jobs
                        if (parentJobId > 0)
                        {
                            scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "mssql");
                        }
                        else
                        {
                            _logger.LogWarning("No active parent job found. Skipping enrichment pipeline for table {Table}", table.Name);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "CRITICAL FAILURE processing SQL Server table {TableName}", table.Name);
                    }
                });
            }
            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false
            };

            await using var sqlConnection = new SqlConnection(builder.ConnectionString);
            await sqlConnection.OpenAsync(cancellationToken);
            await sqlConnection.CloseAsync();
            return true;
        }

        public async Task<QueryModel> ExecuteSqlServerQueryAsync(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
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
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false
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

            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.TSQL);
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
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.SqlServer.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "tsql", cancellationToken);
                if (!isSafe) throw new InvalidOperationException("Unsafe SQL query detected.");

                await using var sqlConnection = new SqlConnection(builder.ConnectionString);
                await sqlConnection.OpenAsync(cancellationToken);

                // verified answers: no read-only transaction in SQL Server, so the run is in a transaction that is always rolled back
                await using var readOnlyScope = await ReadOnlyExecution.BeginAsync(sqlConnection, ReadOnlyExecution.SqlServer, request.ReadOnlyTransaction, cancellationToken);

                await using var command = readOnlyScope.Enlist(new SqlCommand(finalSql, sqlConnection));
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
        /// A query whose rows are read as they arrive (large results, Arrow streaming): same normalisation, safety check
        /// and paging as the regular query, with a higher row cap. The caller reads the reader, then completes.
        /// </summary>
        /// <summary>An unopened connection to the source (bulk loading a WorkIQ sheet as a table).</summary>
        public System.Data.Common.DbConnection CreateConnection(ConnectionDB authConnection)
        {
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false,
                PacketSize = 32_767
            };
            return new SqlConnection(builder.ConnectionString);
        }

        /// <summary>Runs one statement that returns no rows (write-back: CREATE VIEW / CREATE TABLE AS). The caller validates it.</summary>
        public async Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken)
        {
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false,
                PacketSize = 32_767
            };
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = 600;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = authConnection.Resource.Host,
                InitialCatalog = authConnection.Resource.Database,
                UserID = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                Encrypt = false,
                PacketSize = 32_767
            };
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.TSQL);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            // read-only runs (agents' run_query) use the strict check: no "allow when the parser is down" fallback
            if (!(request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.SqlServer.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "tsql", cancellationToken)))
                throw new InvalidOperationException("Unsafe SQL query detected.");
            var stopwatch = Stopwatch.StartNew();
            var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            // a read-only run stays in its read-only (or always rolled back) transaction until the stream is completed
            ReadOnlyScope readOnlyScope;
            try { readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.SqlServer, request.ReadOnlyTransaction, cancellationToken); }
            catch { await connection.DisposeAsync(); throw; }
            var command = readOnlyScope.Enlist(connection.CreateCommand());
            command.CommandText = paged.PaginatedSql;
            command.CommandTimeout = 300;
            System.Data.Common.DbDataReader reader;
            try { reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, cancellationToken); }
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
                var dialect = request.Dialect ?? "tsql";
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