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
using LineageColumn = ValuePulse.Backend.Models.Graph.DTO.ColumnInfo;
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

        public DatabricksRepository(
            AppDbContext context,
            IServiceProvider serviceProvider,
            ArangoGraphService graphService,
            ILogger<DatabricksRepository> logger,
            SqlGlotClient sqlGlotClient)
        {
            _context = context;
            _serviceProvider = serviceProvider;
            _graphService = graphService;
            _logger = logger;
            _sqlGlotClient = sqlGlotClient;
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
                    var columnFlows = await LoadColumnFlowsAsync(metadataExtractor, catalog.Name, schema.Name, cancellationToken);
                    var currentSchema = schema;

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
                                // Unchanged columns: refresh the size/row figures only (cheap DESCRIBE DETAIL)
                                try
                                {
                                    if (isStreaming) await metadataExtractor.PopulateStreamingTableDetailAsync(table, ct);
                                    else if (!isView) await metadataExtractor.PopulateTableDetailAsync(table, ct);
                                }
                                catch (Exception ex) { _logger.LogWarning(ex, "Detail refresh failed for {TableName}", table.FullName); }

                                long previousRows = existingVertex.RowCount;
                                if (table.RowCount.HasValue)
                                {
                                    existingVertex.RowCount = table.RowCount.Value;
                                    if (previousRows > 0 && Math.Abs(table.RowCount.Value - previousRows) > previousRows * 0.10)
                                        _logger.LogInformation("Row count of {TableName} moved more than 10% ({Before} → {After}); profiles may be stale.", table.FullName, previousRows, table.RowCount.Value);
                                }
                                existingVertex.LastSeenAt = DateTime.UtcNow;
                                await _graphService.UpsertVertexAsync("Table", tableKey, existingVertex);
                                await _graphService.UpsertEdgeAsync("HasTable", schemaId, tableId);
                            }

                            // A table that was marked removed is back in the source (upserts skip nulls, so clear explicitly)
                            if (existingVertex?.RemovedAt != null)
                            {
                                await _graphService.QueryAsync<object>("UPDATE @key WITH { removedAt: null } IN Table OPTIONS { keepNull: false } RETURN null",
                                    new Dictionary<string, object> { { "key", tableKey } });
                                _logger.LogInformation("Table {TableName} is back in the source; no longer marked removed.", table.FullName);
                            }

                            // F. Lineage (every run: table + column lineage, rewritten only when it changed)
                            try
                            {
                                await UpsertTableLineageAsync(tableCanonical, tableId, catalog.Name, currentSchema.Name, table,
                                    lineageClient, metadataExtractor, columnFlows, ct);
                            }
                            catch (Exception ex) { _logger.LogWarning(ex, "Lineage fetch failed for {TableName}", table.FullName); }

                            // G. Stats (every run)
                            if (!isView)
                            {
                                string statsKey = GenerateDeterministicKey($"{tableCanonical}|stats");
                                var tableStatsVertex = new TableStatsVertex
                                {
                                    Key = statsKey,
                                    TableName = table.Name,
                                    SchemaName = currentSchema.Name,
                                    EstimatedRowCount = table.RowCount ?? existingVertex?.RowCount ?? 0,
                                    TableSizeInBytes = table.SizeInBytes ?? 0,
                                    LastActivityTimestamp = table.LastModified ?? DateTime.MinValue,
                                    LastSeenAt = DateTime.UtcNow
                                };
                                string statsId = await _graphService.UpsertVertexAsync("TableStats", statsKey, tableStatsVertex);
                                await _graphService.UpsertEdgeAsync("HasStats", tableId, statsId);
                            }

                            
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "CRITICAL FAILURE processing table {TableName}", table.FullName);
                        }
                    });

                    try { await MarkRemovedTablesAsync(schemaId, schema.Tables.Select(t => t.Name)); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Could not check removed tables in {Schema}", schema.Name); }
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

        /// <summary>
        /// Reloads table lineage only (no metadata, profiles or stats) for the connection's catalog, optionally one
        /// schema. Same keys as the full extraction, so each table's lineage record is replaced in place.
        /// </summary>
        public async Task<(int Tables, int WithLineage, List<string> Failed)> RefreshLineageAsync(long connectionId, string? schemaName, CancellationToken cancellationToken)
        {
            var connection = await _context.Connections.FindAsync(new object[] { connectionId }, cancellationToken)
                             ?? throw new InvalidOperationException($"Connection {connectionId} not found.");
            string baseUri = connection.Resource.Host;
            string patToken = connection.Auth.Credentials.Password;
            string warehouseId = connection.Resource.Cluster;
            string catalogName = connection.Resource.Catalog;
            if (string.IsNullOrWhiteSpace(catalogName))
                throw new InvalidOperationException($"Databricks connection {connectionId} has no catalog configured.");

            var metadataExtractor = new DatabricksSqlMetadataExtractor(baseUri, patToken, warehouseId, (ex, msg) => _logger.LogError(ex, msg));
            using var lineageClient = new DatabricksLineageClient(baseUri: baseUri, patToken: patToken);

            int tables = 0, withLineage = 0;
            var failed = new List<string>();
            string catalogCanonical = $"databricks|{connectionId}|{catalogName}";
            var schemas = await metadataExtractor.GetUnitySchemasAsync(catalogName, cancellationToken);
            foreach (var schema in schemas.Where(s => s.Name.ToLower() != "information_schema"
                                                     && (string.IsNullOrWhiteSpace(schemaName) || string.Equals(s.Name, schemaName, StringComparison.OrdinalIgnoreCase))))
            {
                string schemaCanonical = $"{catalogCanonical}|{schema.Name}";
                var schemaTables = await metadataExtractor.GetUnityTablesAsync(catalogName, schema.Name, cancellationToken);
                var columnFlows = await LoadColumnFlowsAsync(metadataExtractor, catalogName, schema.Name, cancellationToken);
                foreach (var table in schemaTables)
                {
                    string tableCanonical = $"{schemaCanonical}|{table.Name}";
                    string tableId = $"Table/{GenerateDeterministicKey(tableCanonical)}";
                    if (await _graphService.GetTableByIdAsync(tableId) == null) continue; // never extracted: nothing to attach to
                    tables++;
                    try
                    {
                        if (await UpsertTableLineageAsync(tableCanonical, tableId, catalogName, schema.Name, table,
                                lineageClient, metadataExtractor, columnFlows, cancellationToken) != LineageWrite.None)
                            withLineage++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Lineage refresh failed for {TableName}", table.FullName);
                        failed.Add(table.Name);
                    }
                }
            }
            return (tables, withLineage, failed);
        }

        private enum LineageWrite { None, Unchanged, Written }

        /// <summary>
        /// Column flows of one schema from system.access.column_lineage, or null when the system table cannot be read
        /// (system schema not enabled or no grant); then each table falls back to the REST column-lineage API.
        /// </summary>
        private async Task<List<DatabricksColumnFlow>?> LoadColumnFlowsAsync(DatabricksSqlMetadataExtractor extractor, string catalog, string schema, CancellationToken ct)
        {
            try { return await extractor.GetColumnLineageAsync(catalog, schema, 365, ct); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "system.access.column_lineage not readable for {Catalog}.{Schema}; using the column-lineage API per column.", catalog, schema);
                return null;
            }
        }

        /// <summary>
        /// Table lineage (REST table-lineage API) plus column lineage (system table, or REST per column), stored as the
        /// table's TableLineage record. The record is rewritten only when its stable content changed; otherwise only
        /// RefreshedAt moves.
        /// </summary>
        private async Task<LineageWrite> UpsertTableLineageAsync(string tableCanonical, string tableId, string catalog, string schema, DatabricksTable table,
            DatabricksLineageClient lineageClient, DatabricksSqlMetadataExtractor extractor, List<DatabricksColumnFlow>? schemaFlows, CancellationToken ct)
        {
            var lineage = await lineageClient.GetTableLineageWithColumnsNewAsync(table.FullName?.Replace("`", ""));
            if (lineage == null) return LineageWrite.None;
            await EnrichLineageWithColumnsAsync(lineage, extractor);
            lineage.ColumnLineage = await ColumnLineageForAsync(catalog, schema, table, lineage, lineageClient, extractor, schemaFlows, ct);

            string lineageKey = GenerateDeterministicKey($"{tableCanonical}|lineage");
            string hash = LineageHash(lineage);
            var now = DateTime.UtcNow;
            TableLineageVertex? existing = null;
            try { existing = await _graphService.GetVertexByKeyAsync<TableLineageVertex>("TableLineage", lineageKey); } catch { }
            if (existing != null && existing.ContentHash == hash)
            {
                await _graphService.PatchVertexAsync("TableLineage", lineageKey, new Dictionary<string, object> { { "refreshedAt", now } });
                return LineageWrite.Unchanged;
            }

            var lineageVertex = new TableLineageVertex
            {
                Key = lineageKey,
                TableLineageResponse = lineage,
                Catalog = catalog,
                Schema = schema,
                Table = table.Name,
                ContentHash = hash,
                RefreshedAt = now,
                ChangedAt = now,
                CreatedDate = existing?.CreatedDate is { } c && c > DateTime.MinValue ? c : now,
                LastUpdatedAt = now,
            };
            string lineageId = await _graphService.UpsertVertexAsync("TableLineage", lineageKey, lineageVertex);
            await _graphService.UpsertEdgeAsync("HasLineage", tableId, lineageId);
            return LineageWrite.Written;
        }

        private async Task<List<ColumnLineageEntry>> ColumnLineageForAsync(string catalog, string schema, DatabricksTable table, TableLineageResponse lineage,
            DatabricksLineageClient lineageClient, DatabricksSqlMetadataExtractor extractor, List<DatabricksColumnFlow>? schemaFlows, CancellationToken ct)
        {
            static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            static LineageColumn Col(string? cat, string? sch, string? tbl, string? col) =>
                new LineageColumn { Name = col, TableInfo = new TableInfo { CatalogName = cat, SchemaName = sch, Name = tbl } };

            var entries = new List<ColumnLineageEntry>();
            if (schemaFlows != null)
            {
                foreach (var f in schemaFlows)
                {
                    bool isTarget = Same(f.TargetCatalog, catalog) && Same(f.TargetSchema, schema) && Same(f.TargetTable, table.Name);
                    bool isSource = Same(f.SourceCatalog, catalog) && Same(f.SourceSchema, schema) && Same(f.SourceTable, table.Name);
                    if (!isTarget && !isSource) continue;
                    entries.Add(new ColumnLineageEntry
                    {
                        SourceColumn = Col(f.SourceCatalog, f.SourceSchema, f.SourceTable, f.SourceColumn),
                        TargetColumn = Col(f.TargetCatalog, f.TargetSchema, f.TargetTable, f.TargetColumn),
                        Direction = isTarget ? "upstream" : "downstream",
                        EntityType = f.EntityType,
                        LastSeen = f.LastSeen,
                    });
                }
            }
            else if ((lineage.Upstreams?.Count ?? 0) + (lineage.Downstreams?.Count ?? 0) > 0)
            {
                // REST fallback: one call per column, only for tables that have table-level lineage at all
                var columns = table.Columns?.Count > 0 ? table.Columns : await extractor.GetUnityColumnsAsync(table, ct);
                using var gate = new SemaphoreSlim(4);
                var tasks = columns.Select(async c =>
                {
                    await gate.WaitAsync(ct);
                    try { return await lineageClient.GetColumnLineageAsync(table.FullName, c.Name, ct); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Column lineage failed for {Table}.{Column}", table.FullName, c.Name); return new List<ColumnLineageEntry>(); }
                    finally { gate.Release(); }
                });
                foreach (var list in await Task.WhenAll(tasks)) entries.AddRange(list);
            }

            static string Key(LineageColumn c) => $"{c.TableInfo?.CatalogName}.{c.TableInfo?.SchemaName}.{c.TableInfo?.Name}.{c.Name}".ToLowerInvariant();
            return entries
                .GroupBy(e => $"{e.Direction}|{Key(e.SourceColumn)}|{Key(e.TargetColumn)}")
                .Select(g => g.OrderByDescending(e => e.LastSeen).First())
                .OrderBy(e => e.Direction).ThenBy(e => Key(e.TargetColumn)).ThenBy(e => Key(e.SourceColumn))
                .ToList();
        }

        /// <summary>Hash of what the lineage says, leaving out timestamps and query history that change every run.</summary>
        private static string LineageHash(TableLineageResponse l)
        {
            static string T(LineageTableReference r) => $"{r.TableInfo?.CatalogName}.{r.TableInfo?.SchemaName}.{r.TableInfo?.Name}|{r.FileInfo?.Path}|{r.SourceType}|"
                + string.Join(",", (r.Columns ?? new()).Select(c => c.Name + ":" + c.DataType).OrderBy(x => x))
                + "|" + string.Join(",", r.JobInfos.Select(j => j.JobId).Concat(r.PipelineInfos.Select(p => p.PipelineId)).Concat(r.NotebookInfos.Select(n => n.NotebookId)).OrderBy(x => x));
            var parts = new List<string>();
            parts.AddRange((l.Upstreams ?? new()).Select(r => "U" + T(r)).OrderBy(x => x));
            parts.AddRange((l.Downstreams ?? new()).Select(r => "D" + T(r)).OrderBy(x => x));
            parts.AddRange((l.ColumnLineage ?? new()).Select(e => $"C{e.Direction}|{e.SourceColumn?.TableInfo?.CatalogName}.{e.SourceColumn?.TableInfo?.SchemaName}.{e.SourceColumn?.TableInfo?.Name}.{e.SourceColumn?.Name}>{e.TargetColumn?.TableInfo?.CatalogName}.{e.TargetColumn?.TableInfo?.SchemaName}.{e.TargetColumn?.TableInfo?.Name}.{e.TargetColumn?.Name}|{e.EntityType}".ToLowerInvariant()).OrderBy(x => x));
            parts.AddRange((l.Jobs ?? new()).Select(j => "J" + j.JobId).OrderBy(x => x));
            parts.AddRange((l.Pipelines ?? new()).Select(p => "P" + p.PipelineId).OrderBy(x => x));
            parts.AddRange((l.Notebooks ?? new()).Select(n => "N" + n.NotebookId).OrderBy(x => x));
            parts.AddRange((l.Dashboards ?? new()).Select(d => "B" + d.DashboardId).OrderBy(x => x));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", parts))));
        }

        /// <summary>
        /// Tables of this schema that the source no longer lists get RemovedAt (kept, not deleted, so products and
        /// history that reference them still resolve). A table that comes back is cleared on its next run.
        /// </summary>
        private async Task MarkRemovedTablesAsync(string schemaId, IEnumerable<string> sourceTableNames)
        {
            var present = new HashSet<string>(sourceTableNames, StringComparer.OrdinalIgnoreCase);
            var graphTables = await _graphService.GetTablesForSchema(schemaId);
            foreach (var t in graphTables.Where(t => t.RemovedAt == null && !present.Contains(t.Name)))
            {
                await _graphService.PatchVertexAsync("Table", t.Key, new Dictionary<string, object> { { "removedAt", DateTime.UtcNow } });
                _logger.LogInformation("Table {Table} is no longer in the source; marked removed.", t.FullName ?? t.Name);
            }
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
            QueryAudit.Bind(request, authConnection);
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
                // read-only runs (verified answers): Databricks has no read-only transaction or dry run, so it is guard-only
                // (ReadOnlyExecution.Databricks): the strict parse in the databricks dialect, failing closed when unavailable
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Databricks.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken);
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

        /// <summary>
        /// A query whose result comes back as Arrow chunks (cloud fetch) for the canvas grid: same normalisation, safety
        /// check and paging as <see cref="ExecuteQuery"/>, with a higher row cap. Each chunk goes to <paramref name="onChunk"/>.
        /// </summary>
        /// <summary>Runs one statement that returns no rows (write-back DDL) on the connection's SQL warehouse.</summary>
        public Task ExecuteStatementAsync(ConnectionDB authConnection, string sql, CancellationToken cancellationToken) =>
            new DatabricksSqlExecutor(authConnection.Resource.Host, authConnection.Auth.Credentials.Password).ExecuteStatementAsync(sql, authConnection.Resource.Cluster, cancellationToken);

        public async Task<long> StreamArrowAsync(ConnectionDB authConnection, QueryRequestModel request, int maxRows, Func<System.IO.Stream, CancellationToken, Task> onChunk, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
            var runner = new DatabricksSqlExecutor(authConnection.Resource.Host, authConnection.Auth.Credentials.Password);
            var dialect = SqlDialectMapper.ToSqlGlotString(SqlDialect.Databricks);
            request.Input = SqlIdentifierQuoter.QuoteIdentifiers(request.Input, "databricks");
            var transpiled = await _sqlGlotClient.TranspileSafeAsync(new TranspileRequest { Sql = request.Input, SourceDialect = dialect, TargetDialect = dialect });
            var paged = await _sqlGlotClient.AddPaginationSafeAsync(new PaginationRequest { Sql = transpiled.TranspiledSql, Dialect = dialect, Limit = Math.Max(1, maxRows), Offset = Math.Max(request.Skip, 0) }, cancellationToken);
            if (!await _sqlGlotClient.QuerySafeWithFallbackAsync(paged.PaginatedSql, request.Dialect ?? "databricks", cancellationToken))
                throw new InvalidOperationException("Unsafe SQL query detected. Execution has been blocked.");
            var stopwatch = Stopwatch.StartNew();
            long rows = 0;
            try
            {
                rows = await runner.FetchArrowChunksAsync(paged.PaginatedSql, authConnection.Resource.Cluster, maxRows, onChunk, cancellationToken);
                await LogQueryAsync(request, stopwatch.Elapsed, (int)Math.Min(rows, int.MaxValue), true, null, new List<List<object>>(), new List<ColumnInfo>(), transpiled.TranspiledSql);
                return rows;
            }
            catch (Exception ex)
            {
                await LogQueryAsync(request, stopwatch.Elapsed, 0, false, ex.Message, new List<List<object>>(), new List<ColumnInfo>(), transpiled.TranspiledSql);
                throw;
            }
        }

        public async Task<QueryModel> ExecuteQueryWithoutPaging(ConnectionDB authConnection, QueryRequestModel request, CancellationToken cancellationToken)
        {
            QueryAudit.Bind(request, authConnection);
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
                // read-only runs (verified answers): Databricks has no read-only transaction or dry run, so it is guard-only
                // (ReadOnlyExecution.Databricks): the strict parse in the databricks dialect, failing closed when unavailable
                bool isSafe = request.ReadOnlyTransaction
                    ? await _sqlGlotClient.QuerySafeAsync(request.Input, ReadOnlyExecution.Databricks.Dialect, cancellationToken)
                    : await _sqlGlotClient.QuerySafeWithFallbackAsync(request.Input, request.Dialect ?? "mysql", cancellationToken);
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
                queryModel.Success = false;
                queryModel.ErrorMessage = ex.Message;
                queryModel.EndTimeUtc = DateTime.UtcNow;
                queryModel.ExecutionTimeMs = stopwatch.Elapsed.TotalMilliseconds;
                // no SQL text or user data in this line: the reason goes back to the caller and to the audit log
                _logger?.LogError("SQL execution failed on Databricks (run without paging): {ErrorType}", ex.GetType().Name);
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
            QueryAudit.Bind(request, authConnection);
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
            QueryAudit.Record(request, rowCount, success, normalizedSql);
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
                _logger?.LogWarning(logEx, "Failed to write QueryLog entry for {Platform} query", "databricks");
            }
        }
    }
}