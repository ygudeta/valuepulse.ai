using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.Model.Common;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Base;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.DB;
using Npgsql;
using ValuePulse.Backend.Connectors.Lineage;
using ValuePulse.Backend.Models.Graph.DTO;
using System.Text.Json;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Connectors.SQLRunner;
using ValuePulse.Backend.Models.AI;
using Microsoft.Extensions.AI;
using ValuePulse.Backend.Connectors.Model;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.SqLGlot;
using System.Diagnostics;
using ColumnInfo = ValuePulse.Backend.Models.API.Explorer.ColumnInfo;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Connectors.Search;
using ValuePulse.Backend.Repository.DataQuality;
using System.Security.Cryptography;
using System.Text;
using static Google.Apis.Requests.BatchRequest;
using Hangfire;
using ValuePulse.Backend.Repository.Helper;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Connectors.Helpers;

namespace ValuePulse.Backend.Repository.Repository
{
    /// <summary>
    /// Repository for extracting and saving Databricks metadata to a graph database.
    /// Refactored to delegate heavy compute (AI, Profiling, Vectors) to the Job Scheduler.
    /// </summary>
    public class DatabricksRepository : IConnectionRepository
    {
        private readonly ILogger<DatabricksRepository> _logger;
        private readonly IServiceProvider _serviceProvider;

        public AppDbContext _context { get; set; }
        public ArangoGraphService _graphService { get; set; }

        // REMOVED: OpenAiConnector, QdrantVectorService (Moved to Pipeline Service)

        private readonly SqlGlotClient _sqlGlotClient;
        private readonly IOpenSearchService _openSearchService;

        public DatabricksRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<DatabricksRepository> logger,
            SqlGlotClient sqlGlotClient,
            IOpenSearchService openSearchService)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
            _openSearchService = openSearchService;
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
            long tenantId = connection.CompanyId;

            string baseUri = authConnection.Resource.Host;
            string patToken = authConnection.Auth.Credentials.Password;
            string warehouseId = authConnection.Resource.Cluster;
            string catalogName = authConnection.Resource.Catalog;

            if (string.IsNullOrWhiteSpace(catalogName))
            {
                throw new InvalidOperationException($"Databricks connection {connectionId} is missing a configured catalog ('Resource.Catalog'). Catalog-level scoping is required.");
            }

            // 2. Initialize Extractors
            var metadataExtractor = new DatabricksSqlMetadataExtractor(baseUri, patToken, warehouseId, (ex, msg) => _logger.LogError(ex, msg));
            using var lineageClient = new DatabricksLineageClient(baseUri: baseUri, patToken: patToken);

            // 3. Fetch the current ACTIVE parent job to link child tasks
            // We do this before the loop so we have the ID ready to pass down.
            var parentJob = await _context.JobExecutions
                .Where(j => j.ConnectionId == connectionId && j.Status == JobStatus.Running && j.JobType == JobType.MetadataExtraction)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            long parentJobId = parentJob?.Id ?? 0;

            // 4. Begin Extraction (catalog-level scoping)
            foreach (var catalog in new[] { new DatabricksCatalog { Name = catalogName } })
            {
                string catalogCanonical = $"databricks|{connectionId}|{catalog.Name}";
                string catalogKey = GenerateDeterministicKey(catalogCanonical);
                var catalogVertex = new DatabaseVertex { Key = catalogKey, ConnectionId = connectionId.ToString(), Name = catalog.Name, Type = "Catalog", CreatedDate = DateTime.UtcNow };
                string catalogId = await _graphService.UpsertVertexAsync("Database", catalogKey, catalogVertex);

                catalog.Schemas = await metadataExtractor.GetUnitySchemasAsync(catalog.Name, cancellationToken);

                foreach (var schema in catalog.Schemas.Where(s => s.Name.ToLower() != "information_schema"))
                {
                    string schemaCanonical = $"{catalogCanonical}|{schema.Name}";
                    string schemaKey = GenerateDeterministicKey(schemaCanonical);
                    var schemaVertex = new SchemaVertex { Key = schemaKey, Name = schema.Name, DbName = catalog.Name, CreatedDate = DateTime.UtcNow, LastSeenAt = DateTime.UtcNow };
                    string schemaId = await _graphService.UpsertVertexAsync("Schema", schemaKey, schemaVertex);
                    await _graphService.UpsertEdgeAsync("HasSchema", catalogId, schemaId);

                    schema.Tables = await metadataExtractor.GetUnityTablesAsync(catalog.Name, schema.Name, cancellationToken);

                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = cancellationToken };

                    // 5. Parallel Table Processing (WITH CONCURRENCY FIX)
                    await Parallel.ForEachAsync(schema.Tables, parallelOptions, async (table, ct) =>
                    {

                        // This ensures every parallel task gets its own DbContext instance.
                        using var scope = _serviceProvider.CreateScope();

                        // Resolve services that depend on AppDbContext from this local scope
                        var scopedScheduler = scope.ServiceProvider.GetRequiredService<ITableJobScheduler>();
                        var scopedRuleService = scope.ServiceProvider.GetRequiredService<IDqRuleSuggestionOrchestrator>();

                        try
                        {
                            string tableCanonical = $"{schemaCanonical}|{table.Name}";
                            string tableKey = GenerateDeterministicKey(tableCanonical);
                            string tableId = $"Table/{tableKey}";
                            bool isStreaming = table.TableType == "STREAMING_TABLE";
                            bool isView = table.TableType == "VIEW" || table.TableType == "MATERIALIZED_VIEW";

                            // A. Fetch Columns
                            table.Columns = await metadataExtractor.GetUnityColumnsAsync(table, ct);

                            //Compute the Local Hash
                            string currentSchemaHash = SchemaHashUtil.ComputeHash(table.Columns);
                            var existingVertex = await _graphService.GetTableByIdAsync(tableId);

                            // Determine if Change Occurred
                            bool isNew = existingVertex == null;
                            bool schemaChanged = !isNew && existingVertex.SchemaHash != currentSchemaHash;
                            bool rowCountChanged = !isNew && Math.Abs((table.RowCount ?? 0) - existingVertex.RowCount) > 100; // Optional fuzzy buffer

                            // UPDATE GRAPH LOGIC
                            if (isNew || schemaChanged)
                            {
                                // B. Fetch Details & Constraints
                                List<DatabricksConstraint> fullConstraints = new();

                                if (isStreaming)
                                {
                                    await metadataExtractor.PopulateStreamingTableDetailAsync(table, ct);
                                }
                                else if (!isView)
                                {
                                    fullConstraints = await metadataExtractor.GetConstraintsAsync(table.Catalog, table.Schema, table.Name, ct);
                                    table.Constraints = fullConstraints.Select(c => c.Name).ToList();
                                    await metadataExtractor.PopulateTableDetailAsync(table, ct);
                                }

                                // C. Save Table Vertex (Basic Info)
                                var tableVertex = new TableVertex
                                {
                                    Key = tableKey,
                                    Name = table.Name,
                                    FullName = table.FullName?.Replace("`", ""),
                                    SchemaName = schema.Name,
                                    DataBaseName = catalog.Name,
                                    Summary = null, // Will be populated by AI job later
                                    LastSeenAt = DateTime.UtcNow,
                                    RowCount = table.RowCount ?? 0,
                                    TableType = table.TableType,
                                    CreatedDate = DateTime.UtcNow,
                                    PipelineId = table.StreamingDetails?.PipelineId,
                                    PipelineState = table.StreamingDetails?.PipelineState,
                                    LastCommitTimestamp = table.StreamingDetails?.LastCommitTimestamp,
                                    LastCommitVersion = table.StreamingDetails?.LastCommitVersion,
                                    SchemaHash = currentSchemaHash, 
                                    LastUpdatedAt = DateTime.UtcNow
                                };

                                await _graphService.UpsertVertexAsync("Table", tableKey, tableVertex);
                                await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);

                                // D. Save Columns
                                var unifiedTable = UnifiedConverter.FromDatabricks(table);

                                foreach (var col in unifiedTable.Columns)
                                {
                                    string columnKey = GenerateDeterministicKey($"{tableCanonical}|{col.Name}");
                                    var columnVertex = new ColumnVertex
                                    {
                                        Key = columnKey,
                                        Name = col.Name,
                                        DataType = col.DataType,
                                        IsNullable = col.IsNullable.ToString(),
                                        Classification = null, // Will be populated by Classification job
                                        Description = col.Description,
                                        BusinessMeaning = null,
                                        LastSeenAt = DateTime.UtcNow,
                                        CreatedDate = DateTime.UtcNow
                                    };

                                    // Map Constraints (PK/FK)
                                    if (!isView && !isStreaming)
                                    {
                                        columnVertex.IsPrimaryKey = false;
                                        columnVertex.IsForeignKey = false;
                                        foreach (var constraint in fullConstraints)
                                        {
                                            if (constraint.Columns.Contains(col.Name))
                                            {
                                                if (constraint.Type == "PRIMARY KEY") columnVertex.IsPrimaryKey = true;
                                                else if (constraint.Type == "FOREIGN KEY")
                                                {
                                                    columnVertex.IsForeignKey = true;
                                                    if (constraint.ForeignKeyDetails != null)
                                                    {
                                                        int idx = constraint.Columns.IndexOf(col.Name);
                                                        if (idx >= 0 && idx < constraint.ForeignKeyDetails.ReferencedColumns.Count)
                                                        {
                                                            columnVertex.ReferencedSchema = constraint.ForeignKeyDetails.UniqueConstraintSchema;
                                                            columnVertex.ReferencedTable = constraint.ForeignKeyDetails.UniqueConstraintName;
                                                            columnVertex.ReferencedColumn = constraint.ForeignKeyDetails.ReferencedColumns[idx];
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    string columnId = await _graphService.UpsertVertexAsync("Column", columnKey, columnVertex);
                                    await _graphService.UpsertEdgeAsync("HasColumn", tableId, columnId);
                                }

                                // E. Data Quality Rule Suggestions (Using scoped service)
                                //if (!await _graphService.TableHasRulesAsync(tableId))
                                //{
                                //    await scopedRuleService.SuggestAndSaveInitialRulesAsync(tableId, tableVertex.FullName);
                                //}

                                // F. Lineage
                                try
                                {
                                    var lineage = await lineageClient.GetTableLineageWithColumnsNewAsync(table.FullName?.Replace("`", ""));
                                    if (lineage != null)
                                    {
                                        string lineageKey = GenerateDeterministicKey($"{tableCanonical}|lineage");
                                        await EnrichLineageWithColumnsAsync(lineage, metadataExtractor);

                                        var lineageVertex = new TableLineageVertex
                                        {
                                            Key = lineageKey,
                                            TableLineageResponse = lineage,
                                            Catalog = catalog.Name,
                                            Schema = schema.Name,
                                            Table = table.Name
                                        };
                                        string lineageId = await _graphService.UpsertVertexAsync("TableLineage", lineageKey, lineageVertex);
                                        await _graphService.UpsertEdgeAsync("HasLineage", tableId, lineageId);
                                    }
                                }
                                catch (Exception ex) { _logger.LogWarning(ex, "Lineage fetch failed for {TableName}", table.FullName); }

                                // G. Stats
                                string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                                var tableStatsVertex = new TableStatsVertex
                                {
                                    Key = statsKey,
                                    TableName = table.Name,
                                    SchemaName = schema.Name,
                                    EstimatedRowCount = table.RowCount ?? 0,
                                    TableSizeInBytes = table.SizeInBytes ?? 0,
                                    LastActivityTimestamp = table.LastModified ?? DateTime.MinValue
                                };
                                string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                                await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);

                                // H. Enqueue Pipeline Jobs (Using scoped scheduler)
                                if (parentJobId > 0)
                                {
                                    scopedScheduler.EnqueueTablePipeline(parentJobId, tableId, tableKey, connectionId);
                                }
                                else
                                {
                                    _logger.LogWarning("No active parent job found. Skipping enrichment pipeline for table {Table}", table.Name);
                                }
                            }
                            else
                            {
                                existingVertex.LastSeenAt = DateTime.UtcNow;
                                await _graphService.UpsertVertexAsync("Table", tableKey, existingVertex); 
                                await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);
                            }

                            
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "CRITICAL FAILURE processing table {TableName}", table.FullName);
                        }
                    });
                }
            }
            return "Metadata Saved & Pipeline Jobs Enqueued";
        }
        public async Task<bool> TestConnection(ConnectionPost authConnection, CancellationToken cancellationToken)
        {
            string baseUri = authConnection.Resource.Host;
            string patToken = authConnection.Auth.Credentials.Password;
            string warehouseId = authConnection.Resource.Cluster;
            string catalogName = authConnection.Resource.Catalog;

            var metadataExtractor = new DatabricksSqlMetadataExtractor(baseUri, patToken, warehouseId);

            if (!string.IsNullOrWhiteSpace(catalogName))
            {
                await metadataExtractor.GetUnitySchemasAsync(catalogName, cancellationToken);
            }
            else
            {
                await metadataExtractor.GetUnityCatalogsAsync(cancellationToken);
            }
            return true;
        }

        private async Task EnrichLineageWithColumnsAsync(TableLineageResponse lineage, DatabricksSqlMetadataExtractor metadataExtractor)
        {
            async Task PopulateColumnsAsync(List<LineageTableReference> tables)
            {
                if (tables == null) return;

                foreach (var tableRef in tables)
                {
                    if (tableRef?.TableInfo == null || tableRef.SourceType == "file") continue;

                    try
                    {
                        var databricksTable = new DatabricksTable
                        {
                            Name = tableRef.TableInfo.Name,
                            Catalog = tableRef.TableInfo.CatalogName,
                            Schema = tableRef.TableInfo.SchemaName
                        };

                        var databricksColumns = await metadataExtractor.GetUnityColumnsAsync(databricksTable);

                        tableRef.Columns = databricksColumns
                            .Select(dc => new ColumnVertex
                            {
                                Name = dc.Name,
                                DataType = dc.Type
                            })
                            .ToList();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Column enrichment failed for lineage table {Catalog}.{Schema}.{Table}",
                            tableRef.TableInfo.CatalogName, tableRef.TableInfo.SchemaName, tableRef.TableInfo.Name);
                    }
                }
            }

            await PopulateColumnsAsync(lineage.Upstreams);
            await PopulateColumnsAsync(lineage.Downstreams);
        }

        public async Task<QueryModel> ExecuteQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            string baseUri = authConnection.Resource.Host;
            string patToken = authConnection.Auth.Credentials.Password;
            string warehouseId = authConnection.Resource.Cluster;

            var sqlrunner = new DatabricksSqlExecutor(baseUri, patToken);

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

            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, "databricks");

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
                TargetDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks)
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
                Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 1000,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);
            request.Input = finalQuery.PaginatedSql;

            
            try
            {
                bool isSafe = await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken);
                if (!isSafe)
                {
                    _logger?.LogWarning("Blocked unsafe SQL query from user {UserId}: {Query}", request.UserId ?? "anonymous", request.Input);
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                var result = await sqlrunner.ExecuteQueryAsync(request, warehouseId);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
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
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }

        public async Task<QueryModel> ExecuteQueryWithoutPaging(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            string baseUri = authConnection.Resource.Host;
            string patToken = authConnection.Auth.Credentials.Password;
            string warehouseId = authConnection.Resource.Cluster;

            var sqlrunner = new DatabricksSqlExecutor(baseUri, patToken);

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

            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, "databricks");

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
                TargetDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks)
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            try
            {
                bool isSafe = await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken);
                if (!isSafe)
                {
                    _logger?.LogWarning("Blocked unsafe SQL query from user {UserId}: {Query}", request.UserId ?? "anonymous", request.Input);
                    throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
                }

                var result = await sqlrunner.ExecuteQueryAsync(request, warehouseId);

                queryModel.ExecutedSql = transpiledQuery;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
                success = true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                Console.Error.WriteLine($"[LOGGING ERROR] Failed to log query: {ex}");
            }
            finally
            {
                stopwatch.Stop();
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }


        public async Task<QueryModel> ExecuteProfilingQuery(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            string baseUri = authConnection.Resource.Host;
            string patToken = authConnection.Auth.Credentials.Password;
            string warehouseId = authConnection.Resource.Cluster;

            var sqlrunner = new DatabricksSqlExecutor(baseUri, patToken);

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

            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, "databricks");

            var transpileRequest = new TranspileRequest
            {
                Sql = request.Input,
                SourceDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
                TargetDialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks)
            };

            var transpileResponse = await _sqlGlotClient.TranspileSafeAsync(transpileRequest);
            var transpiledQuery = transpileResponse.TranspiledSql;

            var paginationRequest = new PaginationRequest
            {
                Sql = transpiledQuery,
                Dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks),
                Limit = request.Limit > 0 ? Math.Min(request.Limit, 1000) : 1000,
                Offset = Math.Max(request.Skip, 0)
            };
            var finalQuery = await _sqlGlotClient.AddPaginationSafeAsync(paginationRequest, cancellationToken);
            request.Input = finalQuery.PaginatedSql;

            try
            {


                var result = await sqlrunner.ExecuteQueryAsync(request, warehouseId);

                queryModel.ExecutedSql = finalQuery.PaginatedSql;
                queryModel.Output = result.Output;
                queryModel.ExecutionTimeMs = result.ExecutionTimeMs;
                queryModel.EndTimeUtc = result.EndTimeUtc;
                rows = result.Output?.Rows?.Data ?? new List<List<object>>();
                columns = result.Output?.Columns?.Data ?? new List<ColumnInfo>();
                queryModel.Success = true;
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
                await LogQueryAsync(request, stopwatch.Elapsed, rows.Count, success, errorMessage, rows, columns, transpiledQuery);
            }
            return queryModel;
        }

        private async Task LogQueryAsync(QueryRequestModel request, TimeSpan duration, int rowCount, bool success, string errorMessage, List<List<object>> rows, List<ColumnInfo> columns, string normalizedSql)
        {
            try
            {
                //var queryType = await _sqlGlotClient.DetermineQueryTypeAsync(request.Input, request.Dialect ?? "spark");

                var queryLog = new QueryLogDocument
                {
                    _key = Guid.NewGuid().ToString(),
                    Timestamp = DateTimeOffset.UtcNow,
                    UserId = request.UserId ?? "anonymous",
                    SessionId = request.SessionId,
                    QueryText = request.Input,
                    NormalizedQuery = normalizedSql,
                    Dialect = request.Dialect ?? "spark",
                    //QueryType = queryType,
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
                        AgentId = null,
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
                Console.Error.WriteLine($"[LOGGING ERROR] Failed to log query: {logEx.Message}");
            }
        }
    }
}