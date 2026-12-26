using MySql.Data.MySqlClient;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Connectors.Model.MySQL;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Connectors.Providers;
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
using DatabaseSchemaExtractor;

namespace ValuePulse.Backend.Repository.Repository
{
    public class MySQLRepository : IConnectionRepository
    {
        private readonly ILogger<MySQLRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ITableJobScheduler _tableJobScheduler;

        public MySQLRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<MySQLRepository> logger,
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
            var connection = await _context.Connections.FindAsync(connectionId);
            var connectionParameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            var connStr = connectionParameters.BuildConnectionString();

            // 1. Get the current ACTIVE parent job
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 2. Upsert Database Vertex
            string dbCanonical = $"mysql|{connectionId}|{authConnection.Resource.Database}";
            string dbKey = GenerateDeterministicKey(dbCanonical);
            var dbVertex = new DatabaseVertex { Key = dbKey, ConnectionId = connectionId.ToString(), Name = authConnection.Resource.Database, Type = connection.Type, Host = authConnection.Resource.Host, CreatedDate = DateTime.UtcNow };
            string dbId = await _graphService.UpsertVertexAsync("Database", dbKey, dbVertex);

            // 3. Upsert Schema Vertex
            string schemaName = authConnection.Resource.Database;
            string schemaCanonical = $"{dbCanonical}|{schemaName}";
            string schemaKey = GenerateDeterministicKey(schemaCanonical);
            var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schemaName, DbName = dbVertex.Name, LastSeenAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow };
            string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
            await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

            // 4. Parallel Extraction
            using var mysqlExtractor = new MySqlSchemaExtractor(connStr);
            var tables = await mysqlExtractor.GetTablesAsync();
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

            await Parallel.ForEachAsync(tables, parallelOptions, async (tableName, ct) =>
            {
                using var scope = _serviceProvider.CreateScope();
                var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                try
                {
                    using var tableExtractor = new MySqlSchemaExtractor(connStr);
                    string tableCanonical = $"{schemaCanonical}|{tableName}";
                    string tableKey = GenerateDeterministicKey(tableCanonical);
                    string tableId = $"Table/{tableKey}";
                    string tableFullName = $"{schemaVertex.Name}.{tableName}";

                    var metrics = await tableExtractor.GetTableMetricsAsync(tableName);
                    var columns = await tableExtractor.GetColumnsAsync(tableName);
                    var constraints = await tableExtractor.GetConstraintsAsync(tableName);

                    // A. Save Table Vertex
                    var tableVertex = new TableVertex
                    {
                        Key = tableKey,
                        Name = tableName,
                        FullName = tableFullName,
                        DataBaseName = dbVertex.Name,
                        SchemaName = schemaVertex.Name,
                        Summary = null, // Will be populated by AI job
                        LastSeenAt = DateTime.UtcNow,
                        CreatedDate = DateTime.UtcNow,
                        RowCount = metrics.TableRows ?? 0
                    };
                    await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                    await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                    // B. Save Column Vertices
                    foreach (var col in columns)
                    {
                        string columnCanonical = $"{tableCanonical}|{col.ColumnName}";
                        string columnKey = GenerateDeterministicKey(columnCanonical);
                        var columnVertex = new ColumnVertex
                        {
                            Key = columnKey,
                            Name = col.ColumnName,
                            DataType = col.DataType,
                            IsNullable = col.IsNullable,
                            // MariaDB: a short plain-words note where the type behaves unusually (decimal scale, zero dates, unsigned, NULL)
                            Comment = ReadOnlyQueryCheck.AppliesTo(authConnection.PlatformName) ? ColumnTypeNotes.MySqlNote(col.ColumnType, col.IsNullable) : null,
                            IsPrimaryKey = false,
                            IsForeignKey = false,
                            LastSeenAt = DateTime.UtcNow,
                            CreatedDate = DateTime.UtcNow
                        };

                        // Mapping constraints (PK/FK)
                        foreach (var constraintType in constraints)
                        {
                            foreach (var cons in constraintType.Value)
                            {
                                if (cons.Columns.Contains(col.ColumnName))
                                {
                                    if (cons.ConstraintType == "PRIMARY KEY") columnVertex.IsPrimaryKey = true;
                                    else if (cons.ConstraintType == "FOREIGN KEY")
                                    {
                                        columnVertex.IsForeignKey = true;
                                        columnVertex.ReferencedSchema = cons.ReferencedTableSchema;
                                        columnVertex.ReferencedTable = cons.ReferencedTableName;
                                        int idx = cons.Columns.IndexOf(col.ColumnName);
                                        if (idx >= 0 && idx < cons.ReferencedColumns.Count)
                                            columnVertex.ReferencedColumn = cons.ReferencedColumns[idx];
                                    }
                                }
                            }
                        }
                        string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                        await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                    }

                    // C. Data Quality Suggestions
                    //if (!await _graphService.TableHasRulesAsync(tableId))
                    //{
                    //    await scopedRuleService.SuggestAndSaveInitialRulesAsync(tableId, tableFullName);
                    //}

                    // D. Stats
                    string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                    var tableStatsVertex = new TableStatsVertex
                    {
                        Key = statsKey,
                        TableSizeInBytes = metrics.DataLength,
                        EstimatedRowCount = metrics.TableRows ?? 0,
                        LastActivityTimestamp = metrics.UpdateTime,
                        TableName = tableName,
                        SchemaName = schemaName,
                        LastSeenAt = DateTime.UtcNow
                    };
                    string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                    await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                    // E. Enqueue Jobs
                    if (parentJobId > 0)
                    {
                        scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "mysql");
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failure processing MySQL table {TableName}", tableName);
                }
            });

            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var connectionParameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };

            await using var conn = new MySqlConnection(connectionParameters.BuildConnectionString());
            await conn.OpenAsync(cancellationToken);
            await conn.CloseAsync();
            return true;
        }

        /// <summary>
        /// MariaDB test: opens a connection and returns the server version ("MariaDB 11.4.2"); a failure is one plain sentence
        /// (unreachable host, refused credentials, unknown database) with no stack trace.
        /// </summary>
        public async Task<string> ProbeMariaDbAsync(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var p = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = authConnection.Resource.Port > 0 ? (int)authConnection.Resource.Port : 3306,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth?.Credentials?.Username,
                Password = authConnection.Auth?.Credentials?.Password
            };
            try
            {
                // a short connect timeout: an unreachable host is reported within seconds
                var cs = p.BuildConnectionString() + ";Connection Timeout=15";
                await using var conn = new MySqlConnection(cs);
                await conn.OpenAsync(cancellationToken);
                var version = conn.ServerVersion ?? "";
                await conn.CloseAsync();
                return version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase) ? version : $"MariaDB {version}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException(ConnectionErrorExplainer.Explain("MariaDB", p.Host, p.Port, p.Database, ex));
            }
        }

        /// <summary>ClickHouse connections reach the same call sites as MySQL-family ones (one dispatch key); they are run by their own repository.</summary>
        private static bool IsClickHouse(ConnectionDB c) => string.Equals(c?.PlatformName, "clickhouse", StringComparison.OrdinalIgnoreCase);

        public async Task<QueryModel> ExecuteMySqlQueryAsync(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken = default)
        {
            if (IsClickHouse(authConnection))
                return await _serviceProvider.GetRequiredService<ClickHouseRepository>().ExecuteClickHouseQueryAsync(authConnection, request, cancellationToken);
            QueryAudit.Bind(request, authConnection);
            var connectionParameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };

            var connectionString = connectionParameters.BuildConnectionString();

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            // Resolve clash by using the fully qualified name for ColumnInfo
            var columns = new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
            var rows = new List<List<object>>();

            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, "mysql");

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.MySQL),
                TargetDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.MySQL)
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.MySQL),
                Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 20,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);

            bool success = false;
            string errorMessage = null;

            // MariaDB connections are read-only in ValuePulse: every run is a read-only transaction, after the plain-words refusal below
            var mariaDb = ReadOnlyQueryCheck.AppliesTo(authConnection.PlatformName);
            // sqlglot's MySQL dialect writes REGEXP as REGEXP_LIKE(), which MariaDB doesn't have
            if (mariaDb) finalQuery.PaginatedSql = MariaDbSql.FromSqlGlot(finalQuery.PaginatedSql);
            var readOnlyRun = request.ReadOnlyTransaction || mariaDb;
            try
            {
                if (mariaDb)
                {
                    var refusal = ReadOnlyQueryCheck.Refusal(authConnection.PlatformName, request.Input)
                        ?? await MaskingPolicyGuard.CheckAsync(_graphService, authConnection, request.Input, request.SystemRun);
                    if (refusal != null) throw new InvalidOperationException(refusal);
                }
                // read-only runs (verified answers) use the strict check: no "allow when the parser is down" fallback
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.MySql.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken);
                if (!isSafe)
                {
                    _logger?.LogWarning("Blocked unsafe SQL query from user {UserId}: {Query}", request.UserId ?? "anonymous", request.Input);
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                await using var connection = new MySqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);

                // verified answers: START TRANSACTION READ ONLY (MySQL refuses writes), always rolled back
                await using var readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, mariaDb ? ReadOnlyExecution.MariaDb : ReadOnlyExecution.MySql, readOnlyRun, cancellationToken);

                await using var command = readOnlyScope.Enlist(new MySqlCommand(finalQuery.PaginatedSql, connection));
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);

                for (int i = 0; i < reader.FieldCount; i++)
                {
                    columns.Add(new ValuePulse.Backend.Models.API.Explorer.ColumnInfo
                    {
                        Name = reader.GetName(i),
                        Type = reader.GetDataTypeName(i)
                    });
                }

                while (await reader.ReadAsync(cancellationToken))
                {
                    var row = new List<object>();
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        var val = await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i);
                        row.Add(val);
                    }
                    rows.Add(row);
                }
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.Success = false;
                queryModel.ErrorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                Console.Error.WriteLine($"[SQL EXECUTION ERROR] {ex.Message}");
            }
            finally
            {
                stopwatch.Stop();
                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                queryModel.Success = success;
                queryModel.Output = new OutputModel
                {
                    Columns = new ColumnDataModel { Total = columns.Count, Data = columns.Cast<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>().ToList() },
                    Rows = new RowDataModel { Total = rows.Count.ToString(), Data = rows }
                };

                QueryAudit.Record(request, rows.Count, success, finalQuery.PaginatedSql); // the audit log, like the other platforms

                // Logging logic remains the same...
                try
                {
                    var parseResponse = await _sqlGlotClient.ParseAsync(new SQLRequest { Sql = request.Input, Dialect = request.Dialect ?? "mysql" });
                    var queryType = await _sqlGlotClient.DetermineQueryTypeAsync(request.Input, request.Dialect ?? "mysql");
                    var normalizedSql = _sqlGlotClient.ExtractNormalizedSql(parseResponse) ?? request.Input;

                    var queryLog = new QueryLogDocument
                    {
                        _key = Guid.NewGuid().ToString(),
                        Timestamp = DateTimeOffset.UtcNow,
                        UserId = request.UserId ?? "anonymous",
                        SessionId = request.SessionId,
                        QueryText = request.Input,
                        NormalizedQuery = normalizedSql,
                        Dialect = request.Dialect ?? "mysql",
                        QueryType = queryType,
                        Source = request.UserPrompt != null ? QueryLogSource.Agent : QueryLogSource.UI,
                        ExecutionStats = new QueryExecutionStats { Duration = stopwatch.Elapsed, RowCount = rows.Count, Success = success, ErrorMessage = errorMessage },
                        Context = new QueryContext { ClientIp = request.ClientIp, Purpose = "exploration", UserPrompt = request.UserPrompt },
                        ProductId = request.ProductId,
                        DatabaseId = request.DatabaseId,
                        SchemaName = request.SchemaName,
                        TableName = request.TableName,
                        TableId = request.TableId
                    };
                    await _graphService.CreateVertexAsync("QueryLog", queryLog);
                }
                catch (Exception logEx)
                {
                    // the query itself succeeded or failed on its own terms; only the QueryLog write failed, so a warning
                    _logger?.LogWarning(logEx, "Failed to write QueryLog entry for {Platform} query", authConnection.PlatformName);
                }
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
            var parameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            return new MySqlConnection(parameters.BuildConnectionString());
        }

        /// <summary>Runs one statement that returns no rows (write-back: CREATE VIEW / CREATE TABLE AS). The caller validates it.</summary>
        public async Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken)
        {
            var parameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            await using var connection = new MySqlConnection(parameters.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = 600;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            if (IsClickHouse(authConnection))
                return await _serviceProvider.GetRequiredService<ClickHouseRepository>().OpenStreamAsync(authConnection, request, maxRows, cancellationToken);
            QueryAudit.Bind(request, authConnection);
            var parameters = new MySqlConnectionParameters
            {
                Host = authConnection.Resource.Host,
                Port = (int)authConnection.Resource.Port,
                Database = authConnection.Resource.Database,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password
            };
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.MySQL);
            var mariaDb = ReadOnlyQueryCheck.AppliesTo(authConnection.PlatformName);
            if (mariaDb)
            {
                var refusal = ReadOnlyQueryCheck.Refusal(authConnection.PlatformName, request.Input)
                    ?? await MaskingPolicyGuard.CheckAsync(_graphService, authConnection, request.Input, request.SystemRun);
                if (refusal != null) throw new InvalidOperationException(refusal);
            }
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            if (mariaDb) paged.PaginatedSql = MariaDbSql.FromSqlGlot(paged.PaginatedSql); // REGEXP, not MySQL 8's REGEXP_LIKE()
            // read-only runs (agents' run_query) use the strict check: no "allow when the parser is down" fallback
            if (!(request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.MySql.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken)))
                throw new InvalidOperationException("Unsafe SQL query detected.");
            var stopwatch = Stopwatch.StartNew();
            var connection = new MySqlConnection(parameters.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            // a read-only run stays in its read-only (or always rolled back) transaction until the stream is completed
            ReadOnlyScope readOnlyScope;
            try { readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, mariaDb ? ReadOnlyExecution.MariaDb : ReadOnlyExecution.MySql, request.ReadOnlyTransaction || mariaDb, cancellationToken); }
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
                var dialect = request.Dialect ?? "mysql";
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