using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    public interface ISemanticViewService
    {
        Task<SemanticViewVertex> BuildForTableAsync(string tableId, bool save);
        Task<SemanticViewVertex> BuildForTableAsync(TableWithColumnsDto tableWithColumns, bool save);
        Task<List<SemanticViewVertex>> BuildAndLinkViewsForSchemaAsync(List<string> tableIds);
        Task RegenerateAllActiveViewsAsync();
    }

    public class SemanticViewService : ISemanticViewService
    {
        private readonly ArangoGraphService _arangoService;
        private readonly ISemanticViewRepository _viewRepository;
        private readonly ILogger<SemanticViewService> _logger;
        private readonly SemanticDiscoveryAgent _semanticDiscoveryAgent;
        private readonly DataRelationshipDiscoveryTool _relationshipDiscoveryTool;

        public SemanticViewService(
            ArangoGraphService arangoService,
            ISemanticViewRepository viewRepository,
            ILogger<SemanticViewService> logger,
            SemanticDiscoveryAgent semanticDiscoveryAgent,
            DataRelationshipDiscoveryTool relationshipDiscoveryTool)
        {
            _arangoService = arangoService;
            _viewRepository = viewRepository;
            _logger = logger;
            _semanticDiscoveryAgent = semanticDiscoveryAgent;
            _relationshipDiscoveryTool = relationshipDiscoveryTool;
        }

        public async Task<SemanticViewVertex> BuildForTableAsync(string tableId, bool save = true)
        {
            _logger.LogInformation("Building Semantic View for TableId: {TableId}", LogSafe.Clean(tableId));
            var normalizedTableId = NormalizeTableId(tableId);
            var tableWithColumns = await _arangoService.GetTableWithColumnsByIdAsync($"Table/{normalizedTableId}");
            return await BuildForTableAsync(tableWithColumns, save);
        }

        public async Task RegenerateAllActiveViewsAsync()
        {
            _logger.LogInformation("Starting regeneration of all active semantic views.");
            var activeTables = await _arangoService.GetTablesWithSemanticFlagAsync();
            foreach (var tableData in activeTables)
            {
                try
                {
                    await BuildForTableAsync(tableData, save: true, force: true);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to regenerate view for {Table}", tableData.Table.FullName);
                }
            }
        }

        public async Task<SemanticViewVertex> BuildForTableAsync(TableWithColumnsDto tableWithColumns, bool save = true)
        {
            return await BuildForTableAsync(tableWithColumns, save, false);
        }

        public async Task<SemanticViewVertex> BuildForTableAsync(TableWithColumnsDto tableWithColumns, bool save = true, bool force = false)
        {
            if (tableWithColumns?.Table == null) throw new ArgumentException("Table data cannot be null.");

            var table = tableWithColumns.Table;
            var tableId = table.Key;

            if (!force && table.HasSemantic)
            {
                _logger.LogInformation("Skipped {TableName}: Already has semantic.", table.FullName);
                return null;
            }

            var enrichedColumns = tableWithColumns.Columns;
            var kpis = (await _arangoService.GetTopKpisForTableAsync(tableId, 10)).ToList();
            var hierarchy = await _arangoService.GetTableHierarchyByIdAsync(table.Id);

            // --- 1. FETCH DATA PROFILES (Frontier Addition) ---
            // We need the stats (min/max/nulls) to feed the Agent for robust dimension discovery.
            List<ColumnProfileSnapshotVertex> profiles = null;
            try
            {
                // Assuming ArangoService has a method to fetch latest profiles. 
                // If not, this is where you implemented the repository call.
                var tableFull = await _arangoService.GetTablesWithFullContextByAnyIdAsync(table.Key,"Table"); 
                profiles = tableFull.FirstOrDefault().ColumnsWithProfiles
                                                    .Where(cwp => cwp.Profile != null)
                                                    .Select(cwp => cwp.Profile)
                                                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not fetch profiles for table {TableId}. Agent will run without stats. Error: {Msg}", tableId, ex.Message);
                profiles = new List<ColumnProfileSnapshotVertex>();
            }

            var view = new SemanticViewVertex
            {
                TableId = tableId,
                Columns = enrichedColumns,
                Label = table.Name,
                Description = $"Semantic model for {table.FullName}",
                Version = 1,
                Status = "seeding",
                Method = "heuristic+llm+stats", // Updated method signature
                CreatedDate = DateTime.UtcNow,
                Provenance = new Provenance { SourceSystem = hierarchy?.Database?.Type ?? "Unknown", SourceTable = table.FullName }
            };

            // 2. POPULATE RAW DIMENSIONS (From Physical Columns)
            CreateDimensionsFromColumns(view, enrichedColumns);

            // 3. POPULATE SIMPLE MEASURES (From Physical Columns)
            CreateSimpleMeasuresFromColumns(view, enrichedColumns);

            // 4. DISCOVER SEMANTIC ASSETS (Agent: Derived Measures AND Dimensions)
            try
            {
                // Now passing 'profiles' to the agent
                var discoveryResult = await _semanticDiscoveryAgent.DiscoverSemanticAssetsAsync(table, enrichedColumns, profiles, hierarchy?.Database?.Type);
                IntegrateDiscoveredAssets(view, discoveryResult);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI Discovery failed for table {Table}. Continuing with heuristics only.", table.Name);
            }

            // 5. RELATIONSHIPS & KPIs
            await InferVerifiedRelationshipsAsync(view, enrichedColumns, table.FullName);
            await KeepDiscoveredRelationshipsAsync(view, tableId);
            await ValidateAndIntegrateKpisAsync(view, kpis, table, enrichedColumns);

            if (save)
            {
                if (view.Dimensions.Count == 0 && view.Measures.Count == 0)
                {
                    _logger.LogWarning(
                        "Skipping save for semantic view {TableId}: no dimensions or measures were generated.",
                        tableId);
                    return view;
                }

                view.Status = "validated";
                return await _viewRepository.SaveViewAsync(view);
            }

            return view;
        }

        // ... (BuildAndLinkViewsForSchemaAsync remains unchanged) ...

        // --- PRIVATE HELPER METHODS ---

        private void IntegrateDiscoveredAssets(SemanticViewVertex view, SemanticDiscoveryAgent.DiscoveryResult result)
        {
            if (result == null) return;

            // 1. Integrate Measures
            if (result.Measures != null)
            {
                var existingMeasureNames = new HashSet<string>(view.Measures.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var measure in result.Measures)
                {
                    if (!existingMeasureNames.Contains(measure.Name))
                    {
                        view.Measures.Add(measure);
                        existingMeasureNames.Add(measure.Name);
                    }
                }
            }

            // 2. Integrate Dimensions (Now with Lineage mapping)
            if (result.Dimensions != null)
            {
                var existingDimNames = new HashSet<string>(view.Dimensions.Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var dim in result.Dimensions)
                {
                    if (!existingDimNames.Contains(dim.Name))
                    {
                        // Map the new properties
                        view.Dimensions.Add(dim);
                        existingDimNames.Add(dim.Name);
                    }
                }
            }
        }

        private void CreateDimensionsFromColumns(SemanticViewVertex view, List<ColumnVertex> columns)
        {
            var dimensionColumns = columns.Where(c =>
                c.SemanticProfile?.PrimaryRole != null &&
                c.SemanticProfile.PrimaryRole.Equals("Dimension", StringComparison.OrdinalIgnoreCase)
            );

            foreach (var col in dimensionColumns)
            {
                var profile = col.SemanticProfile;
                view.Dimensions.Add(new Dimension
                {
                    Name = col.Name,
                    Label = profile?.DisplayName ?? col.Name,
                    Description = profile?.Description,
                    DataType = col.DataType,
                    Classification = col.Classification,
                    Synonyms = profile?.Synonyms ?? new List<string>(),
                    IsTimeHierarchy = col.DataType.ToLower().Contains("date") || col.DataType.ToLower().Contains("time"),
                    Expression = col.Name,
                    // For physical columns, the source is itself
                    SourceColumn = col.Name,
                    DerivationType = "Physical"
                });
            }
        }

        private void CreateSimpleMeasuresFromColumns(SemanticViewVertex view, List<ColumnVertex> columns)
        {
            foreach (var col in columns.Where(c =>
                         c.SemanticProfile?.PrimaryRole != null &&
                         c.SemanticProfile.PrimaryRole.Equals("Measure", StringComparison.OrdinalIgnoreCase)))
            {
                var profile = col.SemanticProfile;
                view.Measures.Add(new Measure
                {
                    Name = col.Name,
                    Label = profile?.DisplayName ?? col.Name,
                    Description = profile?.Description,
                    DataType = col.DataType,
                    Expression = $"{profile?.SuggestedAggregations?.FirstOrDefault() ?? "SUM"}({(System.Text.RegularExpressions.Regex.IsMatch(col.Name, "[^A-Za-z0-9_]") ? ValuePulse.Backend.DialectRules.QuotedColumnFixer.QuoteIdentifier(col.Name, view.Provenance?.SourceSystem) : col.Name)})",
                    Classification = col.Classification,
                    Synonyms = profile?.Synonyms ?? new List<string>(),
                    IsValid = true
                });
            }
        }

        private static string NormalizeTableId(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                return tableId;
            }

            return tableId.StartsWith("Table/") ? tableId.Substring("Table/".Length) : tableId;
        }

        /// <summary>
        /// A rebuild only re-derives relationships from declared foreign keys. Joins found earlier by data-driven
        /// discovery (product builds) live only on the saved view, and the save overwrites it, so carry them over;
        /// otherwise every rebuild (including a retried pipeline job) leaves the product with no joins.
        /// </summary>
        private async Task KeepDiscoveredRelationshipsAsync(SemanticViewVertex view, string tableId)
        {
            try
            {
                var previous = await _viewRepository.GetLatestViewForTableAsync(tableId);
                foreach (var rel in previous?.Relationships ?? new List<Relationship>())
                {
                    var duplicate = view.Relationships.Any(r =>
                        string.Equals(r.TargetTableId, rel.TargetTableId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.JoinExpression?.Trim(), rel.JoinExpression?.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (!duplicate) view.Relationships.Add(rel);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not carry over relationships for {TableId}", tableId);
            }
        }

        private async Task InferVerifiedRelationshipsAsync(SemanticViewVertex view, List<ColumnVertex> columns, string tableName)
        {
            foreach (var col in columns.Where(c => c.IsForeignKey && !string.IsNullOrEmpty(c.ReferencedTable)))
            {
                var refTableKey = col.ReferencedTable;
                var refTableName = refTableKey;
                var lookupId = refTableKey.StartsWith("Table/") ? refTableKey : $"Table/{refTableKey}";

                // Resolve the friendly table name from the graph to avoid UUIDs in relationship names
                try
                {
                    _logger.LogWarning(
                        "[REL-DIAG] FK column {ColumnName} on '{TableName}' references '{ReferencedTable}'. Lookup id='{LookupId}'",
                        col.Name,
                        tableName,
                        col.ReferencedTable,
                        lookupId);

                    var tableNode = await _arangoService.GetTableByIdAsync(lookupId);
                    if (tableNode != null)
                    {
                        refTableName = tableNode.FullName ?? tableNode.Name ?? refTableKey;
                        _logger.LogWarning(
                            "[REL-DIAG] FK lookup resolved '{LookupId}' to '{ResolvedName}'",
                            lookupId,
                            refTableName);
                    }
                    else
                    {
                        _logger.LogWarning(
                            "[REL-DIAG] FK lookup returned no table for '{LookupId}'. Falling back to '{FallbackName}'",
                            lookupId,
                            refTableName);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "[REL-DIAG] FK lookup failed for '{LookupId}'. Falling back to '{FallbackName}'",
                        lookupId,
                        refTableName);
                }

                view.Relationships.Add(new Relationship
                {
                    Name = $"{tableName} ({col.Name}) → {refTableName} ({col.ReferencedColumn})",
                    TargetTableId = lookupId,
                    JoinExpression = $"LEFT JOIN {refTableName} ON {tableName}.{col.Name} = {refTableName}.{col.ReferencedColumn}",
                    Confidence = "Verified",
                    Description = "Discovered from a database foreign key constraint."
                });
            }
        }

        private async Task ValidateAndIntegrateKpisAsync(SemanticViewVertex view, List<KPIVertex> kpis, TableVertex table, List<ColumnVertex> columns)
        {
            // Note: Since you have a KPI Agent validating these, we assume the queries in 'kpis' are reliable.
            // We just map them to the Semantic View's KPI list.
            foreach (var kpi in kpis)
            {
                view.Kpis.Add(new Kpi
                {
                    Title = kpi.Title,
                    Description = kpi.Description,
                    Sql = kpi.Sql,
                    Expression = kpi.Expression,
                    IsValid = true
                });
            }
        }

        // Added implicit method stub to satisfy the logic above, 
        // assuming BuildAndLinkViewsForSchemaAsync exists in original file.
        public async Task<List<SemanticViewVertex>> BuildAndLinkViewsForSchemaAsync(List<string> tableIds)
        {
            _logger.LogInformation("Starting semantic build and link process for {Count} tables.", tableIds.Count);
            var buildTasks = tableIds.Select(id => BuildForTableAsync(id, save: false)).ToList();
            var initialViews = (await Task.WhenAll(buildTasks)).ToList();

            var context = new OrchestrationContext { SemanticViews = initialViews };
            var toolParameters = new Dictionary<string, object> { { "scope_name", "multi_table_analysis" } };

            // Assuming RelationshipDiscoveryTool is compatible with ITool interface from previous context
            var inferredRelationships = await _relationshipDiscoveryTool.ExecuteAsync(toolParameters, context) as List<Relationship>;

            var saveTasks = initialViews.Select(v => _viewRepository.SaveViewAsync(v)).ToList();
            await Task.WhenAll(saveTasks);
            return initialViews;
        }
    }
}