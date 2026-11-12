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
        private readonly IOpenSearchService _openSearchService;
        private readonly ITableJobScheduler _tableJobScheduler;

        public SnowflakeRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<SnowflakeRepository> logger,
            SqlGlotClient sqlGlotClient,
            IOpenSearchService openSearchService,
            ITableJobScheduler tableJobScheduler)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
            _openSearchService = openSearchService;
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
                Role = authConnection.Resource.Role,
                Warehouse = authConnection.Resource.Warehouse,
                Database = authConnection.Resource.Database
            };
            var snoflakeConnectionString = snowflakeParameters.BuildConnectionString();

            // 2. Initialize Extractors
            var metadataExtractor = new SnowflakeMetadataExtractor(snoflakeConnectionString);
            var lineageClient = new SnowflakeLineageClient(snoflakeConnectionString);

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
                                var snowFlakeLineage = await lineageClient.GetFullLineage_Preview(tableFullName);
                                if (snowFlakeLineage.Any())
                                {
                                    var tableLineage = MapSnowflakeLineageToResponse(snowFlakeLineage, tableFullName);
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
                Role = authConnection.Resource.Role,
                Warehouse = authConnection.Resource.Warehouse,
                Database = authConnection.Resource.Database
            };

            var snowflakeConnectionString = snowflakeParameters.BuildConnectionString();

            try
            {
                await using var snowflakeDbConnection = new SnowflakeDbConnection(snowflakeConnectionString);
                await snowflakeDbConnection.OpenAsync(cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Snowflake connection test failed.");
                throw;
            }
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

        public async Task<QueryModel> ExecuteQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            var snowflakeParameters = new SnowflakeConnectionParameters
            {
                Account = authConnection.Resource.Account,
                Username = authConnection.Auth.Credentials.Username,
                Password = authConnection.Auth.Credentials.Password,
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
                bool isSafe = await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "snowflake", cancellationToken);
                if (!isSafe)
                {
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                request.Input = finalQuery.PaginatedSql;
                var result = await sqlRunner.ExecuteQueryAsync(request, snowflakeParameters.Warehouse, snowflakeParameters.Database, snowflakeParameters.Schema);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;

                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                success = true;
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