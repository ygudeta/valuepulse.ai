using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.Services
{
    public interface IRelationshipDiscoveryService
    {
        Task DiscoverAndPersistRelationshipsAsync(List<string> repositoryIds, ConnectionDB connection);
    }

    public class RelationshipDiscoveryService : IRelationshipDiscoveryService
    {
        private readonly ArangoGraphService _arangoService;
        private readonly DataRelationshipDiscoveryTool _discoveryTool;
        private readonly ISemanticViewRepository _semanticRepo;
        private readonly ILogger<RelationshipDiscoveryService> _logger;

        public RelationshipDiscoveryService(
            ArangoGraphService arangoService,
            DataRelationshipDiscoveryTool discoveryTool,
            ISemanticViewRepository semanticRepo,
            ILogger<RelationshipDiscoveryService> logger)
        {
            _arangoService = arangoService;
            _discoveryTool = discoveryTool;
            _semanticRepo = semanticRepo;
            _logger = logger;
        }

        public async Task DiscoverAndPersistRelationshipsAsync(List<string> repositoryIds, ConnectionDB connection)
        {
            if (repositoryIds == null || repositoryIds.Count < 2)
            {
                _logger.LogInformation("Relationship discovery skipped: Fewer than 2 repositories provided.");
                return;
            }
            if (connection == null)
            {
                _logger.LogWarning("Relationship discovery skipped: No valid ConnectionDB provided.");
                return;
            }

            _logger.LogInformation("Starting Relationship Discovery (union-of-3) for {Count} tables...", repositoryIds.Count);

            // Run discovery three times and union the results. The AI proposer is "mostly"
            // deterministic (temperature=0 + seed) but can still drop a small number of
            // semantic joins on a given run. Unioning three independent runs captures any
            // relationship found by any of them, maximizing recall without manual tuning.
            var relsA = await RunDiscoveryOnceAsync(repositoryIds, connection);
            var relsB = await RunDiscoveryOnceAsync(repositoryIds, connection);
            var relsC = await RunDiscoveryOnceAsync(repositoryIds, connection);
            var union = UnionRelationships(UnionRelationships(relsA, relsB), relsC);

            _logger.LogInformation(
                "Discovery union: runA={A}, runB={B}, runC={C}, union={U} relationships.",
                relsA.Count, relsB.Count, relsC.Count, union.Count);

            // Apply the union to a FRESH set of views and persist once.
            var finalViews = await BuildViewsAsync(repositoryIds);
            if (finalViews.Count < 2)
            {
                _logger.LogWarning("Not enough valid semantic views found to persist discovery results.");
                return;
            }

            try
            {
                _discoveryTool.ApplyDiscoveredRelationships(finalViews, union);

                foreach (var view in finalViews)
                {
                    view.Table = null;
                    view.Columns = null;
                    await _arangoService.UpdateVertexAsync("SemanticView", view.Key, view);
                    _logger.LogWarning(
                        "[REL-DIAG] Updated view {TableId} key {ViewKey} with {RelationshipCount} relationships: {RelationshipNames}",
                        view.TableId,
                        view.Key,
                        view.Relationships?.Count ?? 0,
                        string.Join(" | ", view.Relationships?.Select(r => r.Name) ?? Enumerable.Empty<string>()));
                }

                _logger.LogInformation("Semantic Views updated successfully in ArangoDB.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Critical error while persisting Relationship Discovery results.");
            }
        }

        private async Task<List<Relationship>> RunDiscoveryOnceAsync(List<string> repositoryIds, ConnectionDB connection)
        {
            var views = await BuildViewsAsync(repositoryIds);
            if (views.Count < 2) return new List<Relationship>();

            var context = new OrchestrationContext
            {
                SemanticViews = views,
                AreRelationshipsInfered = false,
                Connection = connection,
                ReportProgressAsync = (_, _, _) => Task.CompletedTask
            };

            try
            {
                var rels = await _discoveryTool.ExecuteAsync(
                    new Dictionary<string, object> { { "scope_name", "360_product_init" } },
                    context) as List<Relationship>;
                return rels ?? new List<Relationship>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during a single discovery pass; returning empty set for union.");
                return new List<Relationship>();
            }
        }

        private async Task<List<SemanticViewVertex>> BuildViewsAsync(List<string> repositoryIds)
        {
            var views = new List<SemanticViewVertex>();
            foreach (var repoId in repositoryIds)
            {
                var tableId = repoId.StartsWith("Table/") ? repoId : $"Table/{repoId}";
                var view = await _semanticRepo.GetLatestViewForTableAsync(tableId);
                if (view == null) continue;

                var tableNode = await _arangoService.GetTableByIdAsync(tableId);
                if (tableNode != null)
                {
                    view.Provenance = new Provenance { SourceTable = tableNode.FullName };
                    view.Table = tableNode;
                }

                // Clear old relationships so stale ones don't carry forward.
                view.Relationships = new List<Relationship>();

                // Columns is a DTO-only field (wiped on save); hydrate from the graph so
                // candidate generation can iterate real columns.
                if (view.Columns == null || view.Columns.Count == 0)
                {
                    view.Columns = await _arangoService.GetColumnsForTable(tableId);
                }

                views.Add(view);
            }
            return views;
        }

        private static List<Relationship> UnionRelationships(List<Relationship> a, List<Relationship> b)
        {
            var dict = new Dictionary<string, Relationship>(StringComparer.Ordinal);
            foreach (var list in new[] { a, b })
            {
                if (list == null) continue;
                foreach (var r in list)
                {
                    var key = r.JoinExpression ?? r.Name ?? Guid.NewGuid().ToString();
                    if (!dict.TryGetValue(key, out var existing) || ConfidenceRank(r.Confidence) > ConfidenceRank(existing.Confidence))
                        dict[key] = r;
                }
            }
            return dict.Values.ToList();
        }

        private static int ConfidenceRank(string c) => c switch
        {
            "Verified" => 5,
            "Inferred - AI Verified" => 4,
            "Inferred - FK" => 3,
            "Inferred - Heuristic" => 3,
            "Inferred - AI Proposed" => 3,
            "Unverified - probe failed" => 1,
            "Unverified - AI skipped" => 1,
            _ => 0
        };
    }
}
