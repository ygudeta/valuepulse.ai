using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Snowflake.Data.Client;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Connectors.Model.SnowFlake;
using System.Text;
using System.Security.Cryptography;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Connectors.Lineage;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Connectors.SQLRunner;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.SqLGlot;
using Microsoft.Extensions.Logging;
using ColumnInfo = ValuePulse.Backend.Models.API.Explorer.ColumnInfo;
using System.Diagnostics;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.DataQuality;
using ValuePulse.Backend.Repository.Helper;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// Repository for extracting and saving Snowflake metadata to a graph database.
    /// Refactored to delegate heavy compute (AI, Profiling, Vectors) to the Job Scheduler.
    /// </summary>
    public class SnowflakeRepository : IConnectionRepository
    {
        private readonly ILogger<SnowflakeRepository> _logger;
        private readonly IServiceProvider _serviceProvider;
        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }
        private readonly SqlGlotClient _sqlGlotClient;
        private readonly ITableJobScheduler _tableJobScheduler;

        public SnowflakeRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<SnowflakeRepository> logger,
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

        private string GenerateDeterministicKey(params string[] components)
        {
            var canonicalString = string.Join("|", components).ToLowerInvariant();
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
            string connIdString = connectionId.ToString();

            var snowflakeParameters = new SnowflakeConnectionParameters
            {
                Account = authConnection.Resource.Account,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                PrivateKey = PrivateKeyOf(authConnection),
                Role = authConnection.Resource.Role,
                Warehouse = authConnection.Resource.Warehouse,
                Database = authConnection.Resource.Database
            };
            var snoflakeConnectionString = snowflakeParameters.BuildConnectionString();

            // 2. Initialize Extractors
            var metadataExtractor = new SnowflakeMetadataExtractor(snoflakeConnectionString);
            var lineageClient = new SnowflakeLineageClient(snoflakeConnectionString, _logger);

            // 3. Fetch the current ACTIVE parent job to link child tasks
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 4. Begin Extraction
            var databases = await metadataExtractor.GetDatabasesAsync();

            foreach (var dbName in databases.Where(d => d.ToLower() == authConnection.Resource.Database.ToLower()))
            {
                string dbKey = GenerateDeterministicKey("snowflake", connIdString, dbName);
                var databaseVertex = new DatabaseVertex
                {
                    Key = dbKey,
                    ConnectionId = connIdString,
                    Name = dbName,
                    Type = "Snowflake Database",
                    CreatedDate = DateTime.UtcNow,
                    LastSeenAt = DateTime.UtcNow
                };
                string dbId = await _graphService.UpsertVertexAsync("Database", dbKey, databaseVertex);

                var schemas = await metadataExtractor.GetSchemasAsync(dbName);
                // a connection scoped to schemas (Schema: "ACME_SALES" or "SILVER, GOLD") reads only those; empty = all
                var wanted = (authConnection.Resource.Schema ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (wanted.Length > 0)
                    schemas = schemas.Where(sc => wanted.Any(w => string.Equals(w, sc, StringComparison.OrdinalIgnoreCase))).ToList();

                foreach (var schemaName in schemas)
                {
                    string schemaKey = GenerateDeterministicKey("snowflake", connIdString, dbName, schemaName);
                    var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schemaName, CreatedDate = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow };
                    string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                    await _graphService.UpsertEdgeAsync("HasSchema", dbId, schemaId);

                    var tables = await metadataExtractor.GetTablesAsync(dbName, schemaName);
                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

                    // 5. Parallel Table Processing
                    await Parallel.ForEachAsync(tables, parallelOptions, async (table, ct) =>
                    {
                        using var scope = _serviceProvider.CreateScope();
                        var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                        var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                        try
                        {
                            string tableFullName = $"{dbName}.{schemaName}.{table.Name}";
                            string tableKey = GenerateDeterministicKey("snowflake", connIdString, dbName, schemaName, table.Name);
                            string tableId = $"Table/{tableKey}";

                            // A. Fetch Columns
                            var columns = await metadataExtractor.GetColumnsAsync(dbName, schemaName, table.Name);

                            // B. Save Table Vertex (Basic Info)
                            var tableVertex = new TableVertex
                            {
                                Key = tableKey,
                                Name = table.Name,
                                FullName = tableFullName,
                                Type = table.Kind,
                                Summary = null, // Populated by AI job later
                                SchemaName = schemaName,
                                DataBaseName = dbName,
                                CreatedDate = DateTime.UtcNow,
                                LastSeenAt = DateTime.UtcNow,
                                RowCount = table.RowCount
                            };

                            await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                            await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                            // C. Save Columns
                            var tableConstraints = await metadataExtractor.GetTableConstraintsAsync(dbName, schemaName, table.Name);

                            foreach (var col in columns)
                            {
                                string columnKey = GenerateDeterministicKey("snowflake", connIdString, dbName, schemaName, table.Name, col.Name);
                                var columnVertex = new ColumnVertex
                                {
                                    Key = columnKey,
                                    Name = col.Name,
                                    DataType = col.DataType,
                                    IsNullable = col.IsNullable.ToString(),
                                    LastSeenAt = DateTime.UtcNow,
                                    CreatedDate = DateTime.UtcNow,
                                    LastUpdatedAt = DateTime.UtcNow
                                };

                                // Map Constraints
                                var fkConstraint = tableConstraints.FirstOrDefault(c => c.Type == "FOREIGN KEY" && c.Columns.Contains(col.Name));
                                if (fkConstraint?.ForeignKeyDetails != null)
                                {
                                    columnVertex.IsForeignKey = true;
                                    columnVertex.ReferencedSchema = fkConstraint.ForeignKeyDetails.UniqueConstraintSchema;
                                    columnVertex.ReferencedTable = fkConstraint.ForeignKeyDetails.ReferencedTable;
                                    int idx = fkConstraint.Columns.IndexOf(col.Name);
                                    if (idx >= 0 && idx < fkConstraint.ForeignKeyDetails.ReferencedColumns.Count)
                                    {
                                        columnVertex.ReferencedColumn = fkConstraint.ForeignKeyDetails.ReferencedColumns[idx];
                                    }
                                }

                                var pkConstraint = tableConstraints.FirstOrDefault(c => c.Type == "PRIMARY KEY" && c.Columns.Contains(col.Name));
                                if (pkConstraint != null) columnVertex.IsPrimaryKey = true;

                                string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                                await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                            }

                            // D. Data Quality Rule Suggestions
                            if (!await _graphService.TableHasRulesAsync(tableId))
                            {
                                await scopedRuleService.SuggestAndSaveInitialRulesAsync(tableId, tableVertex.FullName);
                            }

                            // E. Lineage
                            try
                            {
                                var lineageResult = await lineageClient.GetFullLineageWithStatus(tableFullName);
                                var snowFlakeLineage = lineageResult.Relationships;
                                var stored = snowFlakeLineage.Any() ? null : (await _graphService.GetTableLineagesByTableIdAsync(tableId))?.TableLineageResponse;
                                var previouslyFlagged = !lineageResult.Unavailable && !snowFlakeLineage.Any() && stored?.LineageUnavailable == true;
                                var tableLineage = LineageForStorage(
                                    snowFlakeLineage.Any() ? MapSnowflakeLineageToResponse(snowFlakeLineage, tableFullName) : null,
                                    lineageResult.Unavailable, previouslyFlagged, stored);
                                if (tableLineage != null)
                                {
                                    if (snowFlakeLineage.Any())
                                        tableLineage.ColumnLineage = await SqlColumnLineage.ForTableAsync(_sqlGlotClient,
                                            await BuildStatementsAsync(snoflakeConnectionString, dbName, schemaName, table.Name),
                                            "snowflake", dbName, schemaName, table.Name, tableLineage.Upstreams, CancellationToken.None);
                                    string lineageKey = GenerateDeterministicKey("snowflake", connIdString, dbName, schemaName, table.Name, "lineage");
                                    var lineageVertex = new TableLineageVertex
                                    {
                                        Key = lineageKey,
                                        TableLineageResponse = tableLineage,
                                        Catalog = dbName,
                                        Schema = schemaName,
                                        Table = table.Name,
                                        LastSeenAt = DateTime.UtcNow
                                    };
                                    string lineageId = await _graphService.UpsertVertexAsync("TableLineage", lineageKey, lineageVertex);
                                    await _graphService.UpsertEdgeAsync("HasLineage", tableId, lineageId);
                                }
                            }
                            catch (Exception ex) { _logger.LogWarning(ex, "Lineage fetch failed for {TableName}", tableFullName); }

                            // F. Stats
                            var tableMetrics = await metadataExtractor.GetTableMetricsAsync(dbName, schemaName, table.Name);
                            string statsKey = GenerateDeterministicKey("snowflake", connIdString, dbName, schemaName, table.Name, "stats");
                            var tableStatsVertex = new TableStatsVertex
                            {
                                Key = statsKey,
                                TableName = table.Name,
                                SchemaName = schemaName,
                                EstimatedRowCount = tableMetrics?.RowCount ?? table.RowCount,
                                TableSizeInBytes = tableMetrics?.SizeInBytes ?? table.Bytes,
                                LastActivityTimestamp = tableMetrics?.LastAltered ?? table.CreatedOn,
                                LastSeenAt = DateTime.UtcNow
                            };
                            string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                            await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                            // G. Enqueue Pipeline Jobs
                            if (parentJobId > 0)
                            {
                                scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId, "snowflake");
                            }
                            else
                            {
                                _logger.LogWarning("No active parent job found. Skipping enrichment pipeline for table {Table}", table.Name);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "CRITICAL FAILURE processing Snowflake table {TableName}", table.Name);
                        }
                    });
                }
            }

            return "Metadata Saved & Pipeline Jobs Enqueued";
        }

        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            var snowflakeParameters = new SnowflakeConnectionParameters
            {
                Account = authConnection.Resource.Account,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                PrivateKey = PrivateKeyOf(authConnection),
                Role = authConnection.Resource.Role,
                Warehouse = authConnection.Resource.Warehouse,
                Database = authConnection.Resource.Database
            };

            var snowflakeConnectionString = snowflakeParameters.BuildConnectionString();

            try
            {
                await using var snowflakeDbConnection = new SnowflakeDbConnection(snowflakeConnectionString);
                await OpenResilientAsync(snowflakeDbConnection, cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Snowflake connection test failed.");
                throw;
            }
        }

        /// <summary>
        /// The statements that built a table or view, newest first: the view's DDL, and CREATE … AS SELECT / INSERT /
        /// MERGE statements naming it in the database's query history (INFORMATION_SCHEMA keeps 7 days).
        /// </summary>
        private async Task<List<string>> BuildStatementsAsync(string connectionString, string db, string schema, string table)
        {
            var list = new List<string>();
            try
            {
                await using var conn = new SnowflakeDbConnection(connectionString);
                await OpenResilientAsync(conn, CancellationToken.None);
                var full = $"\"{db}\".\"{schema}\".\"{table}\"";
                try
                {
                    await using var ddl = conn.CreateCommand();
                    ddl.CommandText = $"SELECT GET_DDL('VIEW', '{full.Replace("'", "''")}')";
                    if (await ddl.ExecuteScalarAsync() is string v && v.Length > 0) list.Add(v);
                }
                catch { /* not a view */ }
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $@"SELECT query_text FROM TABLE(""{db.Replace("\"", "")}"".INFORMATION_SCHEMA.QUERY_HISTORY(RESULT_LIMIT => 10000))
                    WHERE execution_status = 'SUCCESS' AND query_type IN ('CREATE_TABLE_AS_SELECT', 'INSERT', 'MERGE', 'CREATE_VIEW')
                      AND query_text ILIKE '%{table.Replace("'", "''").Replace("%", "")}%'
                    ORDER BY start_time DESC LIMIT 20";
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) if (!r.IsDBNull(0)) list.Add(r.GetString(0));
            }
            catch (Exception ex) { _logger.LogWarning("Snowflake statements for column lineage of {Table}: {Error}", table, ex.Message); }
            return list;
        }

        /// <summary>
        /// Decides what lineage to store. Nothing is stored for a healthy empty result (as before),
        /// unless a "lineage unavailable" flag is stored from an earlier scan and must be cleared.
        /// When lineage cannot be read, lineage stored by an earlier scan is kept (only the flag is set),
        /// so a short outage does not wipe it.
        /// </summary>
        public static TableLineageResponse LineageForStorage(TableLineageResponse mapped, bool unavailable, bool previouslyFlagged, TableLineageResponse stored = null)
        {
            if (unavailable)
            {
                if (stored != null && ((stored.Upstreams?.Any() ?? false) || (stored.Downstreams?.Any() ?? false) || (stored.ColumnLineage?.Any() ?? false)))
                {
                    stored.LineageUnavailable = true;
                    return stored;
                }
                return new TableLineageResponse
                {
                    Upstreams = new List<LineageTableReference>(),
                    Downstreams = new List<LineageTableReference>(),
                    Notebooks = new List<NotebookInfo>(),
                    Jobs = new List<JobInfo>(),
                    ColumnLineage = new List<ColumnLineageEntry>(),
                    LineageUnavailable = true
                };
            }
            if (mapped != null)
            {
                mapped.LineageUnavailable = null;
                return mapped;
            }
            return previouslyFlagged
                ? new TableLineageResponse
                {
                    Upstreams = new List<LineageTableReference>(),
                    Downstreams = new List<LineageTableReference>(),
                    Notebooks = new List<NotebookInfo>(),
                    Jobs = new List<JobInfo>(),
                    ColumnLineage = new List<ColumnLineageEntry>()
                }
                : null;
        }

        public TableLineageResponse MapSnowflakeLineageToResponse(List<LineageRelationship> relationships, string centralObjectName)
        {
            var response = new TableLineageResponse
            {
                Upstreams = new List<LineageTableReference>(),
                Downstreams = new List<LineageTableReference>(),
                Notebooks = new List<NotebookInfo>(),
                Jobs = new List<JobInfo>(),
                ColumnLineage = new List<ColumnLineageEntry>()
            };

            foreach (var rel in relationships)
            {
                if (rel.Source != null && rel.Source.ObjectName.Equals(centralObjectName, StringComparison.OrdinalIgnoreCase))
                {
                    if (rel.Target != null && !string.IsNullOrWhiteSpace(rel.Target.ObjectName))
                    {
                        var downstream = new LineageTableReference
                        {
                            TableInfo = ParseObjectNameToTableInfo(rel.Target.ObjectName),
                            SourceType = rel.Target.ObjectDomain?.ToLower(),
                            QueryId = rel.QueryId,
                            QueryTime = rel.QueryTime,
                            QueryType = rel.QueryType,
                            Distance = rel.Distance,
                            Status = rel.TargetStatus
                        };
                        response.Downstreams.Add(downstream);
                    }
                }
                else if (rel.Target != null && rel.Target.ObjectName.Equals(centralObjectName, StringComparison.OrdinalIgnoreCase))
                {
                    if (rel.Source != null && !string.IsNullOrWhiteSpace(rel.Source.ObjectName))
                    {
                        var upstream = new LineageTableReference
                        {
                            TableInfo = ParseObjectNameToTableInfo(rel.Source.ObjectName),
                            SourceType = rel.Source.ObjectDomain?.ToLower(),
                            QueryId = rel.QueryId,
                            QueryTime = rel.QueryTime,
                            QueryType = rel.QueryType,
                            Distance = rel.Distance,
                            Status = rel.SourceStatus
                        };
                        response.Upstreams.Add(upstream);
                    }
                }
            }

            response.Upstreams = response.Upstreams
                .GroupBy(u => $"{u.TableInfo.CatalogName}.{u.TableInfo.SchemaName}.{u.TableInfo.Name}")
                .Select(g => g.First())
                .ToList();

            response.Downstreams = response.Downstreams
                .GroupBy(d => $"{d.TableInfo.CatalogName}.{d.TableInfo.SchemaName}.{d.TableInfo.Name}")
                .Select(g => g.First())
                .ToList();

            return response;
        }

        private TableInfo ParseObjectNameToTableInfo(string objectName)
        {
            var parts = objectName?.Split('.');
            if (parts?.Length == 3)
            {
                return new TableInfo
                {
                    CatalogName = parts[0],
                    SchemaName = parts[1],
                    Name = parts[2]
                };
            }
            return new TableInfo { Name = objectName ?? "" };
        }

        /// <summary>The PEM private key of a key-pair connection (credentials.privateKey), or null.</summary>
        public static string PrivateKeyOf(ConnectionDB c) => PrivateKeyOf(c.Auth?.Credentials);
        public static string PrivateKeyOf(ConnectionPost c) => PrivateKeyOf(c.Auth?.Credentials);
        private static string PrivateKeyOf(Credentials creds) =>
            creds?.ExtensionData != null && creds.ExtensionData.TryGetValue("privateKey", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                ? v.GetString() : null;

        public static string ConnectionStringOf(ConnectionDB c) => new SnowflakeConnectionParameters
        {
            Account = c.Resource.Account, Username = c.Auth.Credentials.Username, Password = c.Auth.Credentials.Password,
            PrivateKey = PrivateKeyOf(c), Role = c.Resource.Role, Warehouse = c.Resource.Warehouse, Database = c.Resource.Database
        }.BuildConnectionString();

        /// <summary>An unopened connection to the source (bulk loading a WorkIQ sheet as a table).</summary>
        /// <summary>
        /// Opens a connection; when the driver answers "Unable to connect" (270001) from a stuck pooled session (the account
        /// and network are fine: it lasts until the pool is dropped), the pool is cleared and the open tried once more.
        /// </summary>
        internal static async Task OpenResilientAsync(SnowflakeDbConnection connection, CancellationToken ct)
        {
            try { await connection.OpenAsync(ct); }
            catch (Exception ex) when (ex.Message.Contains("Unable to connect", StringComparison.OrdinalIgnoreCase) ||
                                       (ex is Snowflake.Data.Client.SnowflakeDbException sf && sf.ErrorCode == 270001))
            {
                Snowflake.Data.Client.SnowflakeDbConnectionPool.ClearAllPools();
                await connection.OpenAsync(ct);
            }
        }

        public System.Data.Common.DbConnection CreateConnection(ConnectionDB authConnection) => new SnowflakeDbConnection(ConnectionStringOf(authConnection));

        /// <summary>Runs one statement that returns no rows (write-back DDL). The caller validates it.</summary>
        public async Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken)
        {
            await using var connection = new SnowflakeDbConnection(ConnectionStringOf(authConnection));
            await OpenResilientAsync(connection, cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = 600;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        /// <summary>A query whose rows are read as they arrive (large results, Arrow streaming), with the regular normalisation, safety check and a higher row cap.</summary>
        public async Task<StreamingQuery> OpenStreamAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Snowflake);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, dialect);
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            // read-only runs (agents' run_query) use the strict check: no "allow when the parser is down" fallback
            if (!(request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Snowflake.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "snowflake", cancellationToken)))
                throw new InvalidOperationException("Unsafe SQL query detected.");
            var stopwatch = Stopwatch.StartNew();
            var connection = new SnowflakeDbConnection(ConnectionStringOf(authConnection));
            await OpenResilientAsync(connection, cancellationToken);
            // a read-only run stays in its read-only (or always rolled back) transaction until the stream is completed
            ReadOnlyScope readOnlyScope;
            try { readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Snowflake, request.ReadOnlyTransaction, cancellationToken); }
            catch { await connection.DisposeAsync(); throw; }
            var command = readOnlyScope.Enlist(connection.CreateCommand());
            command.CommandText = paged.PaginatedSql;
            command.CommandTimeout = 600;
            System.Data.Common.DbDataReader reader;
            try { reader = await command.ExecuteReaderAsync(cancellationToken); }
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

        public async Task<QueryModel> ExecuteQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var snowflakeParameters = new SnowflakeConnectionParameters
            {
                Account = authConnection.Resource.Account,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
                PrivateKey = PrivateKeyOf(authConnection),
                Role = authConnection.Resource.Role,
                Warehouse = authConnection.Resource.Warehouse,
                Database = authConnection.Resource.Database,
                Schema = authConnection.Resource.Schema
            };

            var sqlRunner = new SnowflakeSqlRunner(snowflakeParameters);

            var queryModel = new QueryModel
            {
                Input = request.Input,
                StatementId = Guid.NewGuid().ToString(),
                StartTimeUtc = DateTime.UtcNow
            };

            var stopwatch = Stopwatch.StartNew();
            bool success = false;
            string errorMessage = null;
            var rows = new List<List<object>>();
            var columns = new List<ColumnInfo>();

            var sourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Snowflake);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, sourceDialect);

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = sourceDialect,
                TargetDialect = sourceDialect
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var effectiveLimit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 200;
            request.Limit = effectiveLimit;
            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = sourceDialect,
                Limit = effectiveLimit,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);

            try
            {
                // read-only runs (verified answers) use the strict check: no "allow when the parser is down" fallback
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Snowflake.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "snowflake", cancellationToken);
                if (!isSafe)
                {
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                request.Input = finalQuery.PaginatedSql;
                // read-only runs always go through the driver (never the stateless REST call), so they can sit in a
                // transaction that is rolled back
                if (!string.IsNullOrWhiteSpace(snowflakeParameters.PrivateKey) || request.ReadOnlyTransaction)
                {
                    // key-pair service users: the SQL REST API wants a bearer token; the driver signs its own JWT
                    // (as streaming and write-back do), so dashboards and the JSON query path work too
                    await using var connection = new SnowflakeDbConnection(ConnectionStringOf(authConnection));
                    await OpenResilientAsync(connection, cancellationToken);
                    // verified answers: no read-only transaction in Snowflake, so BEGIN … ROLLBACK always (DDL would
                    // commit implicitly; the guard and the strict parse refuse it before this point)
                    await using var readOnlyScope = await ReadOnlyExecution.BeginAsync(connection, ReadOnlyExecution.Snowflake, request.ReadOnlyTransaction, cancellationToken);
                    await using var command = readOnlyScope.Enlist(connection.CreateCommand());
                    command.CommandText = finalQuery.PaginatedSql;
                    command.CommandTimeout = 600;
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    for (var i = 0; i < reader.FieldCount; i++)
                        columns.Add(new ColumnInfo { Name = reader.GetName(i), Type = reader.GetDataTypeName(i) });
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        var row = new List<object>(reader.FieldCount);
                        for (var i = 0; i < reader.FieldCount; i++)
                            row.Add(await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i));
                        rows.Add(row);
                    }
                    queryModel.ExecutedSql = finalQuery.PaginatedSql;
                    queryModel.Output = new OutputModel
                    {
                        Columns = new ColumnDataModel { Total = columns.Count, Data = columns },
                        Rows = new RowDataModel { Total = rows.Count.ToString(), Data = rows }
                    };
                    queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                    queryModel.EndTimeUtc = DateTime.UtcNow;
                    success = true;
                }
                else
                {
                var result = await sqlRunner.ExecuteQueryAsync(request, snowflakeParameters.Warehouse, snowflakeParameters.Database, snowflakeParameters.Schema);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;

                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                success = true;
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.Success = false;
                queryModel.ErrorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
            }
            finally
            {
                stopwatch.Stop();
                queryModel.Success = success;
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, transpiledQuery);
            }

            return queryModel;
        }

        private async Task LogQueryAsync(QueryRequestModel request, TimeSpan duration, int rowCount, bool success, string errorMessage, string normalizedSql)
        {
            QueryAudit.Record(request, rowCount, success, normalizedSql);
            try
            {
                var dialect = request.Dialect ?? "snowflake";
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
                    ExecutionStats = new QueryExecutionStats
                    {
                        Duration = duration,
                        RowCount = rowCount,
                        Success = success,
                        ErrorMessage = errorMessage
                    },
                    Context = new QueryContext
                    {
                        ClientIp = request.ClientIp,
                        Purpose = "exploration",
                        UserPrompt = request.UserPrompt
                    },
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
                _logger.LogError(logEx, "Failed to log query for Snowflake.");
            }
        }
    }
}