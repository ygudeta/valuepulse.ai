using DatabaseSchemaExtractor;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Connectors.Model.Oracle;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;
using ValuePulse.Backend.Models.API.Explorer;
using ColumnInfo = ValuePulse.Backend.Models.API.Explorer.ColumnInfo;
using DatabaseSchemaExtractor.OracleModels;
using ValuePulse.Backend.Connectors.SqLGlot;
using System.Diagnostics;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.DataQuality;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// Repository for extracting and saving Oracle metadata to a graph database.
    /// Refactored to delegate heavy compute (AI, Profiling, Vectors) to the Job Scheduler.
    /// </summary>
    public class OracleRepository : IConnectionRepository
    {
        private readonly ILogger<OracleRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ITableJobScheduler _tableJobScheduler;

        public OracleRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<OracleRepository> logger,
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
            var connection = await _context.Connections.FindAsync(new object[] { connectionId }, cancellationToken);
            var connectionParameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            var connStr = connectionParameters.BuildConnectionString();

            // 2. Fetch the current ACTIVE parent job to link child tasks
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 3. Upsert Database
            string dbCanonical = $"oracle|{connectionId}|{authConnection.Resource.Database}";
            string dbKey = GenerateDeterministicKey(dbCanonical);
            var dbVertex = new DatabaseVertex { Key = dbKey, ConnectionId = connectionId.ToString(), Name = authConnection.Resource.Database, Type = "Oracle", Host = authConnection.Resource.Host, CreatedDate = DateTime.UtcNow };
            string dbId = await _graphService.UpsertVertexAsync("Database", dbKey, dbVertex);

            // 4. Begin Extraction
            using var schemaExtractor = new OracleSchemaExtractor(connStr, authConnection.Auth.Credentials.Username);
            var schemas = await schemaExtractor.GetAllOwnersAsync();

            foreach (var schema in schemas)
            {
                string schemaCanonical = $"{dbCanonical}|{schema}";
                string schemaKey = GenerateDeterministicKey(schemaCanonical);
                var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schema, DbName = authConnection.Resource.Database, CreatedDate = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow };
                string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

                var tables = await schemaExtractor.GetTablesAsync(schema);
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = cancellationToken };

                // 5. Parallel Table Processing
                await Parallel.ForEachAsync(tables, parallelOptions, async (table, ct) =>
                {
                    using var scope = _serviceProvider.CreateScope();
                    var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                    var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                    try
                    {
                        // Use a fresh extractor/connection per thread
                        using var tableExtractor = new OracleSchemaExtractor(connStr, authConnection.Auth.Credentials.Username);

                        string tableCanonical = $"{schemaCanonical}|{table.Name}";
                        string tableKey = GenerateDeterministicKey(tableCanonical);
                        string tableId = $"Table/{tableKey}";
                        string tableFullName = $"{schema}.{table.Name}";

                        var metrics = await tableExtractor.GetTableMetricsAsync(table.Name, schema);
                        var columns = await tableExtractor.GetColumnsAsync(table.Name, schema);
                        var constraints = await tableExtractor.GetConstraintsAsync(table.Name, schema);

                        // A. Save Table Vertex (Basic Info)
                        var tableVertex = new TableVertex
                        {
                            Key = tableKey,
                            Name = table.Name,
                            FullName = tableFullName,
                            SchemaName = schema,
                            DataBaseName = authConnection.Resource.Database,
                            Summary = null, // Populated by AI job later
                            LastSeenAt = DateTime.UtcNow,
                            CreatedDate = DateTime.UtcNow,
                            RowCount = metrics.RowCount ?? 0
                        };
                        await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                        await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                        // B. Save Columns
                        foreach (var col in columns)
                        {
                            string columnCanonical = $"{tableCanonical}|{col.Name}";
                            string columnKey = GenerateDeterministicKey(columnCanonical);
                            var columnVertex = new ColumnVertex
                            {
                                Key = columnKey,
                                Name = col.Name,
                                DataType = col.DataType,
                                IsNullable = col.IsNullable.ToString(),
                                LastSeenAt = DateTime.UtcNow,
                                CreatedDate = DateTime.UtcNow
                            };

                            // Map Constraints
                            foreach (var cons in constraints)
                            {
                                if (cons.Columns.Contains(col.Name))
                                {
                                    if (cons.Type == OracleConstraintType.PrimaryKey) columnVertex.IsPrimaryKey = true;
                                    else if (cons.Type == OracleConstraintType.ForeignKey)
                                    {
                                        columnVertex.IsForeignKey = true;
                                        columnVertex.ReferencedSchema = cons.ReferencedTableOwner;
                                        columnVertex.ReferencedTable = cons.ReferencedTableName;
                                        int idx = cons.Columns.IndexOf(col.Name);
                                        if (idx >= 0 && idx < cons.ReferencedColumns.Count)
                                            columnVertex.ReferencedColumn = cons.ReferencedColumns[idx];
                                    }
                                }
                            }

                            string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                            await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                        }

                        // C. Data Quality Rule Suggestions
                        if (!await _graphService.TableHasRulesAsync(tableId))
                        {
                            await scopedRuleService.SuggestAndSaveInitialRulesAsync(tableId, tableVertex.FullName);
                        }

                        // D. Stats
                        string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                        var tableStatsVertex = new TableStatsVertex
                        {
                            Key = statsKey,
                            TableName = table.Name,
                            SchemaName = schema,
                            EstimatedRowCount = metrics.RowCount ?? 0,
                            LiveRowCount = metrics.RowCount ?? 0,
                            TableSizeInBytes = metrics.SizeBytes,
                            LastActivityTimestamp = metrics.LastAnalyzed ?? DateTime.MinValue,
                            LastSeenAt = DateTime.UtcNow
                        };
                        string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                        await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                        // E. Enqueue Pipeline Jobs
                        if (parentJobId > 0)
                        {
                            scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "oracle");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "CRITICAL FAILURE processing Oracle table {TableName}", table.Name);
                    }
                });
            }
            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var connectionParameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };

            await using var conn = new OracleConnection(connectionParameters.BuildConnectionString());
            await conn.OpenAsync(cancellationToken);
            await conn.CloseAsync();
            return true;
        }

        public async Task<QueryModel> ExecuteOracleQueryAsync(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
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
            var connectionParameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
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

            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Oracle);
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
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Oracle.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "oracle", cancellationToken);
                if (!isSafe) throw new InvalidOperationException("Unsafe SQL query detected.");

                await using var connection = new OracleConnection(connectionParameters.BuildConnectionString());
                await connection.OpenAsync(cancellationToken);

                // verified answers: SET TRANSACTION READ ONLY (Oracle refuses DML), always rolled back
                await using var readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Oracle, request.ReadOnlyTransaction, cancellationToken);

                await using var command = readOnlyScope.Enlist(new OracleCommand(finalSql, connection));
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
                        row.Add(await reader.IsDBNullAsync(i, cancellationToken) ? null : ReadOracleValue(reader, i));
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
            var parameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            return new OracleConnection(parameters.BuildConnectionString());
        }

        /// <summary>Runs one statement that returns no rows (write-back: CREATE VIEW / CREATE TABLE AS). The caller validates it.</summary>
        public async Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken)
        {
            var parameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            await using var connection = new OracleConnection(parameters.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = 600;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var parameters = new OracleConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                ServiceName = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Oracle);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            // read-only runs (agents' run_query) use the strict check: no "allow when the parser is down" fallback
            if (!(request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Oracle.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "oracle", cancellationToken)))
                throw new InvalidOperationException("Unsafe SQL query detected.");
            var stopwatch = Stopwatch.StartNew();
            var connection = new OracleConnection(parameters.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            // a read-only run stays in its read-only (or always rolled back) transaction until the stream is completed
            ReadOnlyScope readOnlyScope;
            try { readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Oracle, request.ReadOnlyTransaction, cancellationToken); }
            catch { await connection.DisposeAsync(); throw; }
            var command = readOnlyScope.Enlist(connection.CreateCommand());
            command.CommandText = paged.PaginatedSql;
            command.CommandTimeout = 300;
            System.Data.Common.DbDataReader reader;
            try
            {
                reader = await command.ExecuteReaderAsync(cancellationToken); // ODP.NET prefetches rows only without SequentialAccess
                // NUMBER results such as AVG() carry more digits than System.Decimal holds: round instead of throwing
                if (reader is Oracle.ManagedDataAccess.Client.OracleDataReader ora) ora.SuppressGetDecimalInvalidCastException = true;
            }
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
                var dialect = request.Dialect ?? "oracle";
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
    
        /// <summary>
        /// A cell as a .NET value. Oracle NUMBER carries up to 38 digits; an AVG or a division (1/3) does not fit in a .NET
        /// decimal (28), and GetValue throws "Specified cast is not valid". Such values are read as OracleDecimal and
        /// rounded to 28 significant digits.
        /// </summary>
        internal static object ReadOracleValue(System.Data.Common.DbDataReader reader, int i)
        {
            try { return reader.GetValue(i); }
            catch (InvalidCastException) when (reader is Oracle.ManagedDataAccess.Client.OracleDataReader oracle)
            {
                var value = oracle.GetOracleDecimal(i);
                return Oracle.ManagedDataAccess.Types.OracleDecimal.SetPrecision(value, 28).Value;
            }
        }
}
}