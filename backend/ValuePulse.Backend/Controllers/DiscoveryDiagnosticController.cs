using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace ValuePulse.Backend.API.Controllers
{
    [Route("discovery-diagnostic")]
    [ApiController]
    // DEV-ONLY tool: signed-in people only, and only in Development (it used to be anonymous and read every company's products)
    public class DiscoveryDiagnosticController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ArangoGraphService _arangoService;
        private readonly ISemanticViewRepository _semanticRepo;
        private readonly DataRelationshipDiscoveryTool _discoveryTool;

        public DiscoveryDiagnosticController(
            AppDbContext context,
            ArangoGraphService arangoService,
            ISemanticViewRepository semanticRepo,
            DataRelationshipDiscoveryTool discoveryTool)
        {
            _context = context;
            _arangoService = arangoService;
            _semanticRepo = semanticRepo;
            _discoveryTool = discoveryTool;
        }

        /// <summary>
        /// DEV-ONLY. Runs the relationship-discovery tool N times against a 360 product
        /// (found by exact name, case-insensitive) WITHOUT persisting, then returns each
        /// run's discovered relationships plus a determinism diff across runs.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Run(
            [FromQuery] string name,
            [FromQuery] int runs = 5,
            [FromQuery] int union = 1)
        {
            if (!HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment()) return NotFound();
            if (!long.TryParse(User.FindFirst("company_id")?.Value, out var companyId)) return Unauthorized();
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(new { message = "'name' query parameter is required." });
            if (runs < 1 || runs > 20) runs = 5;
            if (union < 1 || union > 5) union = 1;

            var nameLower = name.Trim().ToLowerInvariant();

            var candidates = await _context.Products
                .Where(p => p.CompanyId == companyId && p.Name.ToLower() == nameLower)
                .ToListAsync();

            if (candidates.Count == 0)
            {
                var fuzzy = await _context.Products
                    .Where(p => p.CompanyId == companyId && p.Name.ToLower().Contains(nameLower))
                    .Select(p => new { p.Id, p.Name, p.Kit })
                    .ToListAsync();
                return NotFound(new
                {
                    message = $"No product with Name == '{name}' (case-insensitive).",
                    fuzzyMatches = fuzzy
                });
            }

            var product = candidates.First();
            if (!string.Equals(product.Kit, "360", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { message = $"Product '{product.Name}' (id={product.Id}) is Kit='{product.Kit}', not '360'." });
            if (product.Assets == null || product.Assets.Count < 2)
                return BadRequest(new { message = $"360 product has {product.Assets?.Count ?? 0} assets; need >= 2 for discovery." });

            // Resolve child asset products -> repoIds + active connection (mirrors ProductJobService).
            var assetProducts = await _context.Products
                .Where(p => product.Assets.Contains(p.Id))
                .Include(p => p.Connection)
                .ToListAsync();

            var repoIds = assetProducts
                .Select(p => p.RepositoryId)
                .Where(r => !string.IsNullOrEmpty(r))
                .ToList()!;

            var activeConnection = assetProducts.FirstOrDefault(p => p.Connection != null)?.Connection;

            if (repoIds.Count < 2)
                return BadRequest(new { message = $"Only {repoIds.Count} asset(s) resolve to a repository; need >= 2." });

            // Each "logical run" executes the tool `union` times and UNIONS the results,
            // to validate that union-of-N defeats residual AI-proposer variance.
            var runResults = new List<List<Relationship>>();
            for (int i = 0; i < runs; i++)
            {
                var acc = new List<Relationship>();
                for (int u = 0; u < union; u++)
                {
                    var views = await BuildViewsAsync(repoIds);
                    var orchestration = new OrchestrationContext
                    {
                        SemanticViews = views,
                        AreRelationshipsInfered = false,
                        Connection = activeConnection,
                        ReportProgressAsync = (_, _, _) => Task.CompletedTask
                    };

                    var rels = await _discoveryTool.ExecuteAsync(
                        new Dictionary<string, object> { { "scope_name", "diagnostic" } },
                        orchestration) as List<Relationship>;

                    acc = UnionRelationships(acc, rels ?? new List<Relationship>());
                }
                runResults.Add(acc);
            }

            return Ok(BuildDiff(product, repoIds, activeConnection, runResults, union));
        }

        internal static List<Relationship> UnionRelationships(List<Relationship> a, List<Relationship> b)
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

        internal static int ConfidenceRank(string c) => c switch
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

        private async Task<List<SemanticViewVertex>> BuildViewsAsync(List<string> repoIds)
        {
            var views = new List<SemanticViewVertex>();
            foreach (var repoId in repoIds)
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

                view.Relationships = new List<Relationship>();

                if (view.Columns == null || view.Columns.Count == 0)
                {
                    view.Columns = await _arangoService.GetColumnsForTable(tableId);
                }

                views.Add(view);
            }
            return views;
        }

        private object BuildDiff(
            ProductDB product,
            List<string> repoIds,
            ConnectionDB connection,
            List<List<Relationship>> runResults,
            int union)
        {
            var runs = runResults.Select((rels, idx) =>
            {
                var projected = rels
                    .OrderBy(r => r.JoinExpression ?? "", StringComparer.Ordinal)
                    .Select(r => new
                    {
                        key = r.JoinExpression ?? r.Name ?? "",
                        name = r.Name,
                        targetTableId = r.TargetTableId,
                        confidence = r.Confidence,
                        joinExpression = r.JoinExpression
                    }).ToList();
                return new { run = idx + 1, relationshipCount = projected.Count, relationships = projected };
            }).ToList();

            // Determinism diff keyed on JoinExpression.
            var allKeys = runResults
                .SelectMany(r => r.Select(x => x.JoinExpression ?? x.Name ?? ""))
                .Distinct()
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            var keyToName = new Dictionary<string, string>(StringComparer.Ordinal);
            var keyToConfidenceByRun = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var key in allKeys)
            {
                keyToConfidenceByRun[key] = new List<string>();
            }

            foreach (var rels in runResults)
            {
                var byKey = rels.GroupBy(r => r.JoinExpression ?? r.Name ?? "", StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                foreach (var key in allKeys)
                {
                    if (byKey.TryGetValue(key, out var r))
                    {
                        keyToName[key] = r.Name;
                        keyToConfidenceByRun[key].Add(r.Confidence ?? "");
                    }
                    else
                    {
                        keyToConfidenceByRun[key].Add("__ABSENT__");
                    }
                }
            }

            var consistent = allKeys.Where(k => keyToConfidenceByRun[k].All(c => c != "__ABSENT__")).ToList();
            var flapping = allKeys.Where(k => !keyToConfidenceByRun[k].All(c => c != "__ABSENT__")).ToList();

            var flappingDetails = flapping.Select(k => new
            {
                key = k,
                name = keyToName.GetValueOrDefault(k),
                confidenceByRun = keyToConfidenceByRun[k]
            }).ToList();

            return new
            {
                product = new { id = product.Id, name = product.Name, kit = product.Kit },
                assets = product.Assets,
                repoIds,
                connectionPlatform = connection?.PlatformName,
                runs,
                summary = new
                {
                    totalRuns = runResults.Count,
                    unionOf = union,
                    uniqueRelationshipKeys = allKeys.Count,
                    consistentAcrossAllRuns = consistent.Count,
                    flappingAcrossRuns = flapping.Count,
                    countsByRun = runs.Select(r => r.relationshipCount).ToList(),
                    deterministic = flapping.Count == 0
                },
                flapping = flappingDetails
            };
        }
    }
}
