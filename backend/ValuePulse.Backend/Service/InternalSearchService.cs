using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    public class InternalSearchService
    {
        private readonly QdrantVectorService _qdrantService;
        private readonly QdrantHybridService _hybridService; // New Service
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly ILogger<InternalSearchService> _logger;
        private readonly ArangoGraphService _graph;
        private const string CollectionName = "metadata_collection";

        public InternalSearchService(
            QdrantVectorService qdrantService,
            QdrantHybridService hybridService,
            AzureOpenAIEmbeddingService embeddingService,
            ILogger<InternalSearchService> logger,
            ArangoGraphService graph)
        {
            _graph = graph;
            _qdrantService = qdrantService;
            _hybridService = hybridService;
            _embeddingService = embeddingService;
            _logger = logger;
        }

        public async Task<List<UniversalSearchDocument>> ExecuteInternalSearchAsync(RouterDecision decision, long companyId)
        {
            try
            {
                _logger.LogInformation("Search Start. Intent: {Intent}, Query: {Query}, Context: {Context}", decision.Intent, decision.SearchQuery, decision.ContextEntityName);

                // 1. Prepare Logic
                string finalSearchQuery = decision.SearchQuery;
                var effectiveFilter = BuildStrictFilter(decision.StrictFilters, companyId);

                // 2. ENTITY RESOLUTION (The "Google" logic)
                if (!string.IsNullOrEmpty(decision.ContextEntityName))
                {
                    string resolvedName = await ResolveEntityNameAsync(decision.ContextEntityName, companyId);

                    if (!string.IsNullOrEmpty(resolvedName))
                    {
                        if (decision.FocusEntities.Contains("Column"))
                        {
                            finalSearchQuery = $"{decision.SearchQuery} parent_table: {resolvedName}";
                        }
                        else if (decision.SearchQuery.Contains("product", StringComparison.OrdinalIgnoreCase))
                        {
                            finalSearchQuery = $"Products containing {resolvedName}";
                        }
                        else
                        {
                            finalSearchQuery = $"{decision.SearchQuery} {resolvedName}";
                        }
                    }
                    else
                    {
                        finalSearchQuery = $"{decision.SearchQuery} {decision.ContextEntityName}";
                    }
                }

                // 3. STRICT FILTERING
                if (decision.FocusEntities != null && decision.FocusEntities.Any())
                {
                    // Constructing an "OR" filter for types (Table OR View)
                    var typeFilter = new Filter();

                    // Note: Ensure your Filter DTO in QdrantVectorService includes 'Should' list
                    // If 'Should' is missing in your local DTO, you must add it or this logic requires modification.
                    if (typeFilter.Should == null) typeFilter.Should = new List<Condition>();

                    foreach (var entityType in decision.FocusEntities)
                    {
                        typeFilter.Should.Add(new Condition
                        {
                            Field = new FieldCondition
                            {
                                Key = "type",
                                Match = new Match { Keyword = entityType }
                            }
                        });
                    }

                    // Nest the "OR" filter inside the main "MUST" filter
                    effectiveFilter.Must.Add(new Condition { Filter = typeFilter });
                }

                // 4. EXECUTE VECTOR SEARCH
                _logger.LogInformation("Executing Vector Search: '{Query}'", finalSearchQuery);
                var embedding = await _embeddingService.GetEmbeddingAsync(finalSearchQuery);

                var points = await _qdrantService.SearchUniversalAsync(
                    CollectionName,
                    embedding.ToArray(),
                    effectiveFilter,
                    limit: 20 // over-fetch: removed tables are dropped below
                );

                var documents = await WithoutRemovedTablesAsync(points.Select(MapPointToDocument).ToList());

                // 5. IN-MEMORY RERANKING
                documents = RerankResults(documents, decision);

                return documents.Take(10).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Search Failed");
                return new List<UniversalSearchDocument>();
            }
        }

        private async Task<string> ResolveEntityNameAsync(string fuzzyName, long companyId)
        {
            try
            {
                string cleanName = fuzzyName.Trim();

                // ---------------------------------------------------------
                // STRATEGY 1: THE GOLDEN PATH (Exact Payload Match)
                // ---------------------------------------------------------
                var exactFilter = new Filter { Must = { VectorTenantFilter.BuildTenantCondition(companyId) } };
                var nameMatch = new Filter();
                if (nameMatch.Should == null) nameMatch.Should = new List<Condition>();

                nameMatch.Should.Add(new Condition { Field = new FieldCondition { Key = "name", Match = new Match { Keyword = cleanName } } });
                nameMatch.Should.Add(new Condition { Field = new FieldCondition { Key = "full_name", Match = new Match { Keyword = cleanName } } });

                exactFilter.Must.Add(new Condition { Filter = nameMatch });

                var exactResults = await _qdrantService.SearchUniversalAsync(
                    CollectionName,
                    new float[1536], // Dummy vector
                    exactFilter,
                    limit: 1
                );

                if (exactResults.Any())
                {
                    // FIX: Sanitize payload to handle JsonElements correctly
                    var p = QdrantVectorService.ConvertMapFieldToDictionary(exactResults.First().Payload);

                    if (p.TryGetValue("name", out var val))
                    {
                        _logger.LogInformation("Strategy 1 (Exact Match): Resolved '{Input}' -> '{Result}'", cleanName, val);
                        return val.ToString();
                    }
                }

                // ---------------------------------------------------------
                // STRATEGY 2: HYBRID SEARCH (Sparse + Dense)
                // ---------------------------------------------------------
                var denseVector = await _embeddingService.GetEmbeddingAsync(cleanName);
                var sparseVector = _qdrantService.GenerateSparseVector(cleanName);

                var candidates = await _hybridService.ExecuteHybridSearchAsync(
                    denseVector.ToArray(),
                    sparseVector,
                    companyId,
                    limit: 5
                );

                if (!candidates.Any()) return null;

                // ---------------------------------------------------------
                // STRATEGY 3: LEVENSHTEIN RE-RANKING
                // ---------------------------------------------------------
                var bestCandidate = candidates
                    .Select(c =>
                    {
                        // FIX: Sanitize payload here as well
                        var cleanPayload = QdrantVectorService.ConvertMapFieldToDictionary(c.Payload);

                        return new
                        {
                            Point = c,
                            Name = cleanPayload.GetValueOrDefault("name")?.ToString(),
                            FullName = cleanPayload.GetValueOrDefault("full_name")?.ToString()
                        };
                    })
                    .OrderBy(x => Math.Min(
                        ComputeLevenshteinDistance(cleanName.ToLower(), (x.Name ?? "").ToLower()),
                        ComputeLevenshteinDistance(cleanName.ToLower(), (x.FullName ?? "").ToLower())
                    ))
                    .First();

                _logger.LogInformation("Strategy 3 (Levenshtein): Resolved '{Input}' -> '{Result}'", cleanName, bestCandidate.Name);
                return bestCandidate.Name;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Resolution failed: {Msg}", ex.Message);
                return null;
            }
        }
        // Helper: Levenshtein Distance (Unchanged)
        private int ComputeLevenshteinDistance(string s, string t)
        {
            if (string.IsNullOrEmpty(s)) return string.IsNullOrEmpty(t) ? 0 : t.Length;
            if (string.IsNullOrEmpty(t)) return s.Length;

            var d = new int[s.Length + 1, t.Length + 1];

            for (int i = 0; i <= s.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= t.Length; j++) d[0, j] = j;

            for (int j = 1; j <= t.Length; j++)
            {
                for (int i = 1; i <= s.Length; i++)
                {
                    int cost = (s[i - 1] == t[j - 1]) ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                }
            }
            return d[s.Length, t.Length];
        }

        private List<UniversalSearchDocument> RerankResults(List<UniversalSearchDocument> docs, RouterDecision decision)
        {
            foreach (var doc in docs)
            {
                double scoreBoost = 0;

                if (string.Equals(doc.Name, decision.SearchQuery, StringComparison.OrdinalIgnoreCase)) scoreBoost += 2.0;
                if (decision.FocusEntities.Contains(doc.Type)) scoreBoost += 1.0;

                if (!string.IsNullOrEmpty(decision.ContextEntityName))
                {
                    if (doc.AdditionalPayload.TryGetValue("parent_table", out var pt) &&
                        pt.ToString().Contains(decision.ContextEntityName, StringComparison.OrdinalIgnoreCase))
                    {
                        scoreBoost += 1.5;
                    }
                }

                if (doc.AdditionalPayload.ContainsKey("relevance_score"))
                {
                    double baseScore = Convert.ToDouble(doc.AdditionalPayload["relevance_score"]);
                    doc.AdditionalPayload["relevance_score"] = baseScore + scoreBoost;
                }
            }

            return docs.OrderByDescending(d => Convert.ToDouble(d.AdditionalPayload["relevance_score"])).ToList();
        }

        private Filter BuildStrictFilter(Dictionary<string, string> filters, long companyId)
        {
            var mustConditions = new List<Condition> { VectorTenantFilter.BuildTenantCondition(companyId) };

            if (filters != null)
            {
                foreach (var kvp in filters)
                {
                    mustConditions.Add(new Condition { Field = new FieldCondition { Key = kvp.Key.ToLower(), Match = new Match { Keyword = kvp.Value } } });
                }
            }
            return new Filter { Must = mustConditions };
        }

        // ---- tables the nightly refresh no longer finds in the source stay out of search
        private static (DateTime At, HashSet<string> Keys, HashSet<string> Names) _removed = (DateTime.MinValue, new(), new());
        private static readonly SemaphoreSlim _removedGate = new(1, 1);

        private async Task<(HashSet<string> Keys, HashSet<string> Names)> RemovedTablesAsync()
        {
            if (DateTime.UtcNow - _removed.At < TimeSpan.FromMinutes(5)) return (_removed.Keys, _removed.Names);
            await _removedGate.WaitAsync();
            try
            {
                if (DateTime.UtcNow - _removed.At < TimeSpan.FromMinutes(5)) return (_removed.Keys, _removed.Names);
                var rows = await _graph.QueryAsync<RemovedTableRow>(
                    "FOR t IN Table FILTER t.removedAt != null RETURN { key: t._key, fullName: t.fullName }", new Dictionary<string, object>());
                _removed = (DateTime.UtcNow,
                    new HashSet<string>(rows.Select(r => r.Key).Where(k => !string.IsNullOrEmpty(k))!, StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(rows.Select(r => r.FullName).Where(n => !string.IsNullOrEmpty(n))!, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not load removed tables; search is unfiltered."); }
            finally { _removedGate.Release(); }
            return (_removed.Keys, _removed.Names);
        }

        private sealed class RemovedTableRow
        {
            public string? Key { get; set; }
            public string? FullName { get; set; }
        }

        /// <summary>Drops removed tables and the columns / metrics that belong to them.</summary>
        private async Task<List<UniversalSearchDocument>> WithoutRemovedTablesAsync(List<UniversalSearchDocument> docs)
        {
            var (keys, names) = await RemovedTablesAsync();
            if (keys.Count == 0 && names.Count == 0) return docs;
            string? P(UniversalSearchDocument d, string k) => d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue(k, out var v) ? v?.ToString() : null;
            return docs.Where(d =>
            {
                var id = d.Id ?? "";
                var key = id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..] : id;
                if (string.Equals(d.Type, "Table", StringComparison.OrdinalIgnoreCase) && keys.Contains(key)) return false;
                var full = P(d, "full_name") ?? P(d, "parent_full_name");
                return full == null || !names.Contains(full);
            }).ToList();
        }

        private UniversalSearchDocument MapPointToDocument(ScoredPoint point)
        {
            // Direct access to Dictionary<string, object>
            var payload = point.Payload ?? new Dictionary<string, object>();

            string GetStr(string k) => payload.ContainsKey(k) && payload[k] != null ? payload[k].ToString() : null;

            var doc = new UniversalSearchDocument
            {
                Id = GetStr("id_original") ?? point.Id, // point.Id is already string/object in REST DTO
                Type = GetStr("type"),
                SubType = GetStr("subtype"),
                Name = GetStr("name"),
                Description = GetStr("description"),
                Route = GetStr("route"),
                Owner = GetStr("owner"),
                CertificationLevel = GetStr("certification"),
                AdditionalPayload = payload
            };

            doc.AdditionalPayload["relevance_score"] = point.Score;
            return doc;
        }
    }
}