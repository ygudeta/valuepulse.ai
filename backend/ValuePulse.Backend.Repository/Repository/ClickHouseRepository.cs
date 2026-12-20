using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ClickHouse.Client.ADO;
using DatabaseSchemaExtractor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Model.ClickHouse;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// ClickHouse over its HTTP interface: test, catalog scan (system.tables / system.columns), and read-only queries. Every
    /// query runs with the server setting readonly=2 (no writes, no DDL) after the lexical guard (one SELECT) and the
    /// masking check (a restricted column can't be masked here, so such a query is refused). Write-back is out of scope.
    /// </summary>
    public class ClickHouseRepository : IConnectionRepository
    {
        private readonly ILogger<ClickHouseRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;

        public ClickHouseRepository(AppDbContext context, IServiceProvider serviceProvider, ArangoGraphService graphService,
            ILogger<ClickHouseRepository> logger, SqlGlotClient sqlGlotClient)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
        }

        private static string GenerateDeterministicKey(string canonicalString)
        {
            using var sha256 = SHA256.Create();
            return Convert.ToBase64String(sha256.ComputeHash(Encoding.UTF8.GetBytes(canonicalString))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        private static ClickHouseConnectionParameters Parameters(ResourceDetailPost resource, Credentials credentials) => new()
        {
            Host = resource.Host,
            Port = resource.Port > 0 ? (int)resource.Port : 8123,
            Database = string.IsNullOrWhiteSpace(resource.Database) ? "default" : resource.Database,
            Username = credentials?.Username,
            Password = credentials?.Password,
        };

        private static ClickHouseConnectionParameters Parameters(ConnectionDB c) => Parameters(c.Resource, c.Auth?.Credentials);

        /// <summary>Opens a connection and returns the server version; one plain sentence on any failure.</summary>
        public async Task<string> ProbeAsync(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var p = Parameters(authConnection.Resource, authConnection.Auth?.Credentials);
            try
            {
                await using var conn = new ClickHouseConnection(p.BuildConnectionString());
                await conn.OpenAsync(cancellationToken);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT version()";
                var version = Convert.ToString(await cmd.ExecuteScalarAsync(cancellationToken));
                // the database has to exist and be readable: a bare ping would pass with a wrong database name
                await using var probe = conn.CreateCommand();
                probe.CommandText = "SELECT count() FROM system.tables WHERE database = currentDatabase()";
                await probe.ExecuteScalarAsync(cancellationToken);
                return $"ClickHouse {version}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException(ConnectionErrorExplainer.Explain("ClickHouse", p.Host, p.Port, p.Database, ex));
            }
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            await ProbeAsync(authConnection, cancellationToken);
            return true;
        }

        public async Task<string> SaveMetadataAsync(long connectionId, ConnectionDB authConnection, CancellationToken cancellationToken)
        {
            var connection = await _context.Connections.FindAsync(connectionId);
            var p = Parameters(authConnection);
            var connStr = p.BuildConnectionString();

            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt).FirstOrDefaultAsync(cancellationToken);
            long parentJobId = parentJob?.Id ?? 0;

            var dbCanonical = $"clickhouse|{connectionId}|{p.Database}";
            var dbKey = GenerateDeterministicKey(dbCanonical);
            var dbVertex = new DatabaseVertex { Key = dbKey, ConnectionId = connectionId.ToString(), Name = p.Database, Type = connection.Type, Host = authConnection.Resource.Host, CreatedDate = DateTime.UtcNow };
            var dbId = await _graphService.UpsertVertexAsync("Database", dbKey, dbVertex);

            var schemaCanonical = $"{dbCanonical}|{p.Database}";
            var schemaKey = GenerateDeterministicKey(schemaCanonical);
            var schemaVertex = new SchemaVertex { Key = schemaKey, Name = p.Database, DbName = dbVertex.Name, LastSeenAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow };
            var schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
            await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

            List<string> tables;
            using (var lister = new ClickHouseSchemaExtractor(connStr)) tables = await lister.GetTablesAsync();
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken };

            await Parallel.ForEachAsync(tables, parallel, async (tableName, ct) =>
            {
                using var scope = _serviceProvider.CreateScope();
                var scheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                try
                {
                    using var extractor = new ClickHouseSchemaExtractor(connStr);
                    var tableCanonical = $"{schemaCanonical}|{tableName}";
                    var tableKey = GenerateDeterministicKey(tableCanonical);
                    var tableId = $"Table/{tableKey}";
                    var metrics = await extractor.GetTableMetricsAsync(tableName);
                    var columns = await extractor.GetColumnsAsync(tableName);
                    var constraints = await extractor.GetConstraintsAsync(tableName);

                    await _graphService.UpsertVertexAsync("Table", tableKey, new TableVertex
                    {
                        Key = tableKey, Name = tableName, FullName = $"{schemaVertex.Name}.{tableName}", DataBaseName = dbVertex.Name,
                        SchemaName = schemaVertex.Name, LastSeenAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow, RowCount = metrics?.TableRows ?? 0,
                    });
                    await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                    var pk = constraints.TryGetValue("PRIMARY KEY", out var pks) ? pks.SelectMany(c => c.Columns).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>();
                    foreach (var col in columns)
                    {
                        var columnKey = GenerateDeterministicKey($"{tableCanonical}|{col.ColumnName}");
                        var columnVertex = new ColumnVertex
                        {
                            Key = columnKey, Name = col.ColumnName, DataType = col.DataType, IsNullable = col.IsNullable,
                            OrdinalPosition = col.OrdinalPosition, IsPrimaryKey = pk.Contains(col.ColumnName), IsForeignKey = false,
                            // a short plain-words note where the type behaves unusually (arrays, decimals, time zones, NULL)
                            Comment = ColumnTypeNotes.ClickHouseNote(col.ColumnType),
                            LastSeenAt = DateTime.UtcNow, CreatedDate = DateTime.UtcNow,
                        };
                        var columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                        await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                    }

                    var statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                    var statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, new TableStatsVertex
                    {
                        Key = statsKey, TableSizeInBytes = metrics?.DataLength, EstimatedRowCount = metrics?.TableRows ?? 0,
                        LastActivityTimestamp = metrics?.UpdateTime, TableName = tableName, SchemaName = schemaVertex.Name, LastSeenAt = DateTime.UtcNow,
                    });
                    await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                    if (parentJobId > 0) await scheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "clickhouse");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failure processing ClickHouse table {TableName}", tableName);
                }
            });

            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        /// <summary>A ClickHouse command that the server runs read-only (readonly=2: no writes, no DDL, no change of that setting).</summary>
        private static ClickHouseCommand ReadOnlyCommand(ClickHouseConnection connection, string sql, int timeoutSeconds)
        {
            var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeoutSeconds;
            cmd.CustomSettings["readonly"] = 2;
            return cmd;
        }

        /// <summary>Why this query must not run (read-only, masking); null to run it.</summary>
        private async Task<string?> RefusalAsync(ConnectionDB authConnection, QueryRequestModel request)
        {
            var readOnly = ReadOnlyQueryCheck.Refusal("clickhouse", request.Input);
            if (readOnly != null) return readOnly;
            return await MaskingPolicyGuard.CheckAsync(_graphService, authConnection, request.Input, request.SystemRun);
        }

        public async Task<QueryModel> ExecuteClickHouseQueryAsync(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken = default)
        {
            QueryAudit.Bind(request, authConnection);
            var queryModel = new QueryModel { Input = request.Input, StatementId = Guid.NewGuid().ToString(), StartTimeUtc = DateTime.UtcNow };
            var stopwatch = Stopwatch.StartNew();
            var columns = new List<ValuePulse.Backend.Models.API.Explorer.ColumnInfo>();
            var rows = new List<List<object>>();
            var executed = request.Input;
            var success = false;
            string? errorMessage = null;

            try
            {
                errorMessage = await RefusalAsync(authConnection, request);
                if (errorMessage != null) throw new InvalidOperationException(errorMessage);

                var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.ClickHouse);
                request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
                var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
                var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest
                {
                    Sql = transpiled.TranspiledSql, Dialect = dialect,
                    Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 20, Offset = Math.Max(request.Skip, 0),
                }, cancellationToken);
                executed = paged.PaginatedSql;

                if (!await _sqlGlotClient.QuerySafeAsync(request.Input, dialect, cancellationToken))
                    throw new InvalidOperationException("This ClickHouse connection is read-only: only a single SELECT query can run, nothing was changed.");

                await using var connection = new ClickHouseConnection(Parameters(authConnection).BuildConnectionString());
                await connection.OpenAsync(cancellationToken);
                await using var command = ReadOnlyCommand(connection, executed, 120);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                for (var i = 0; i < reader.FieldCount; i++)
                    columns.Add(new ValuePulse.Backend.Models.API.Explorer.ColumnInfo { Name = reader.GetName(i), Type = reader.GetDataTypeName(i) });
                while (await reader.ReadAsync(cancellationToken))
                {
                    var row = new List<object>(reader.FieldCount);
                    for (var i = 0; i < reader.FieldCount; i++) row.Add(reader.IsDBNull(i) ? null : ClickHouseValues.Normalize(reader.GetValue(i)));
                    rows.Add(row);
                }
                success = true;
                errorMessage = null;
            }
            catch (Exception ex)
            {
                var p = Parameters(authConnection);
                errorMessage = ex is InvalidOperationException ? ex.Message
                    : ConnectionErrorExplainer.Classify(ex) == ConnectionErrorExplainer.Cause.Other ? ex.Message
                    : ConnectionErrorExplainer.Explain("ClickHouse", p.Host, p.Port, p.Database, ex);
                queryModel.ErrorMessage = errorMessage;
            }
            finally
            {
                stopwatch.Stop();
                queryModel.ExecutedSql = executed;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                queryModel.Success = success;
                queryModel.Output = new OutputModel
                {
                    Columns = new ColumnDataModel { Total = columns.Count, Data = columns },
                    Rows = new RowDataModel { Total = rows.Count.ToString(), Data = rows },
                };
                QueryAudit.Record(request, rows.Count, success, executed);
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, executed);
            }
            return queryModel;
        }

        /// <summary>A query whose rows are read as they arrive (Arrow streaming): same checks and read-only run as the regular query.</summary>
        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var refusal = await RefusalAsync(authConnection, request);
            if (refusal != null) throw new InvalidOperationException(refusal);
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.ClickHouse);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            if (!await _sqlGlotClient.QuerySafeAsync(request.Input, dialect, cancellationToken))
                throw new InvalidOperationException("This ClickHouse connection is read-only: only a single SELECT query can run, nothing was changed.");
            var stopwatch = Stopwatch.StartNew();
            var connection = new ClickHouseConnection(Parameters(authConnection).BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            var command = ReadOnlyCommand(connection, paged.PaginatedSql, 300);
            System.Data.Common.DbDataReader reader;
            try { reader = await command.ExecuteReaderAsync(cancellationToken); }
            catch (Exception ex)
            {
                await command.DisposeAsync(); await connection.DisposeAsync();
                await LogQueryAsync(request, stopwatch.Elapsed, 0, false, ex.Message, transpiled.TranspiledSql);
                throw;
            }
            return new StreamingQuery(reader, paged.PaginatedSql, async (rows, ok, error) =>
            {
                stopwatch.Stop();
                await reader.DisposeAsync(); await command.DisposeAsync(); await connection.DisposeAsync();
                await LogQueryAsync(request, stopwatch.Elapsed, rows, ok, error, transpiled.TranspiledSql);
            });
        }

        private async Task LogQueryAsync(QueryRequestModel request, TimeSpan duration, int rowCount, bool success, string? errorMessage, string normalizedSql)
        {
            try
            {
                var dialect = "clickhouse";
                var queryLog = new QueryLogDocument
                {
                    _key = Guid.NewGuid().ToString(), Timestamp = DateTimeOffset.UtcNow, UserId = request.UserId ?? "anonymous", SessionId = request.SessionId,
                    QueryText = request.Input, NormalizedQuery = normalizedSql, Dialect = dialect, QueryType = QueryLogType.Select, // only SELECT runs here
                    Source = request.UserPrompt != null ? QueryLogSource.Agent : QueryLogSource.UI,
                    ExecutionStats = new QueryExecutionStats { Duration = duration, RowCount = rowCount, Success = success, ErrorMessage = errorMessage },
                    Context = new QueryContext { ClientIp = request.ClientIp, Purpose = "exploration", UserPrompt = request.UserPrompt },
                    ProductId = request.ProductId, DatabaseId = request.DatabaseId, SchemaName = request.SchemaName, TableName = request.TableName, TableId = request.TableId,
                };
                await _graphService.CreateVertexAsync("QueryLog", queryLog);
            }
            catch (Exception logEx) { _logger.LogError(logEx, "Failed to log query."); }
        }
    }
}
