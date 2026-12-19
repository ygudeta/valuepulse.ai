using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    public partial class InternalSearchService
    {
        private readonly QdrantVectorService _qdrantService;
        private readonly QdrantHybridService _hybridService; // New Service
        private readonly AzureOpenAIEmbeddingService _embeddingService;
        private readonly ILogger<InternalSearchService> _logger;
        private readonly ArangoGraphService _graph;
        private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;
        private readonly Microsoft.AspNetCore.Http.IHttpContextAccessor _http;
        private const string CollectionName = "metadata_collection";

        public InternalSearchService(
            QdrantVectorService qdrantService,
            QdrantHybridService hybridService,
            AzureOpenAIEmbeddingService embeddingService,
            ILogger<InternalSearchService> logger,
            ArangoGraphService graph,
            Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes,
            Microsoft.AspNetCore.Http.IHttpContextAccessor http)
        {
            _scopes = scopes;
            _http = http;
            _graph = graph;
            _qdrantService = qdrantService;
            _hybridService = hybridService;
            _embeddingService = embeddingService;
            _logger = logger;
        }

        /// <summary>WorkIQ files appear only for people who can open them (userId null: none appear).</summary>
        /// <param name="maxResults">how many hits to return (default 10); a larger number also widens the vector over-fetch</param>
        public async Task<List<UniversalSearchDocument>> ExecuteInternalSearchAsync(RouterDecision decision, long companyId, long? userId = null, int passagesPerFile = 1, int maxResults = 10)
        {
            try
            {
                _logger.LogInformation("Search Start. Intent: {Intent}, Query: {Query}, Context: {Context}", decision.Intent, LogSafe.Clean(decision.SearchQuery), decision.ContextEntityName);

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
                _logger.LogInformation("Executing Vector Search: '{Query}'", LogSafe.Clean(finalSearchQuery));
                var embedding = await _embeddingService.GetEmbeddingAsync(finalSearchQuery);

                var points = await _qdrantService.SearchUniversalAsync(
                    CollectionName,
                    embedding.ToArray(),
                    effectiveFilter,
                    limit: (ulong)Math.Max(passagesPerFile > 1 ? 30 : 20, maxResults + 20) // over-fetch: removed tables are dropped below
                );

                var documents = await WithoutRemovedTablesAsync(points.Select(MapPointToDocument).ToList());
                documents = await OnlyOpenableWorkIqFilesAsync(documents, companyId, userId, passagesPerFile);
                documents = await OnlyPermittedAssetsAsync(documents);

                // 5. IN-MEMORY RERANKING
                documents = RerankResults(documents, decision);

                return documents.Take(Math.Max(1, maxResults)).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Search Failed");
                return new List<UniversalSearchDocument>();
            }
        }

        /// <summary>
        /// WorkIQ documents, spreadsheets, presentations and PDFs: keep the best chunk per file, and only files the asker can
        /// open (owner, shared with them directly or through a folder; not in trash).
        /// </summary>
        private async Task<List<UniversalSearchDocument>> OnlyOpenableWorkIqFilesAsync(List<UniversalSearchDocument> docs, long companyId, long? userId, int passagesPerFile = 1)
        {
            static string? FileId(UniversalSearchDocument d) =>
                d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("workiq_file_id", out var v) ? v?.ToString() : null;
            // a role without WorkIQ access sees no WorkIQ files or wiki pages, even through PulseIQ
            var principal = _http.HttpContext?.User;
            if (principal != null && !JwtScopeClaims.HasScope(principal, "workiq", "workiqAccess"))
                userId = null;
            static long? PageId(UniversalSearchDocument d) =>
                d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("wiki_page_id", out var v) && long.TryParse(v?.ToString(), out var id) ? id : null;
            // wiki pages: only pages the asker can read; verified pages first; one passage per page unless asked for more
            var pageIds = docs.Select(PageId).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            if (pageIds.Count > 0)
            {
                HashSet<long> readable = new();
                if (userId != null)
                {
                    using var ws = _scopes.CreateScope();
                    readable = await ws.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Wiki.WikiService>()
                        .VisiblePagesAsync(companyId, userId.Value, pageIds, CancellationToken.None);
                }
                var perPage = new Dictionary<long, int>();
                docs = docs.Where(d =>
                {
                    var pid = PageId(d);
                    if (pid == null) return true;
                    if (!readable.Contains(pid.Value)) return false;
                    perPage[pid.Value] = perPage.GetValueOrDefault(pid.Value) + 1;
                    return perPage[pid.Value] <= passagesPerFile;
                }).OrderByDescending(d => PageId(d) != null && d.CertificationLevel == "Verified").ToList();
            }
            // CollabIQ chat messages: only from conversations the asker can read (member, or a public channel)
            static Guid? ChatChannel(UniversalSearchDocument d) =>
                d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("collab_channel_id", out var v) && Guid.TryParse(v?.ToString(), out var g) ? g : null;
            if (docs.Any(d => ChatChannel(d) != null))
            {
                HashSet<Guid> channels = new();
                if (userId != null)
                {
                    using var cs = _scopes.CreateScope();
                    channels = await cs.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabChatService>()
                        .VisibleChannelIdsAsync(companyId, userId.Value, CancellationToken.None);
                }
                docs = docs.Where(d => ChatChannel(d) is not Guid ch || channels.Contains(ch)).ToList();
            }
            var ids = docs.Select(FileId).Where(x => x != null).Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
            if (ids.Count == 0) return docs;
            HashSet<Guid> visible = new();
            if (userId != null)
            {
                using var scope = _scopes.CreateScope();
                visible = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>()
                    .VisibleAsync(companyId, userId.Value, ids, CancellationToken.None);
            }
            return KeepOpenableFiles(docs, visible, passagesPerFile);
        }

        /// <summary>
        /// WorkIQ file passages the asker can open (<paramref name="visible"/>: owner, shared directly or through a
        /// folder), at most <paramref name="passagesPerFile"/> each; results that aren't WorkIQ files pass through.
        /// </summary>
        public static List<UniversalSearchDocument> KeepOpenableFiles(List<UniversalSearchDocument> docs, ISet<Guid> visible, int passagesPerFile)
        {
            static string? FileId(UniversalSearchDocument d) =>
                d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("workiq_file_id", out var v) ? v?.ToString() : null;
            var seen = new Dictionary<string, int>();
            return docs.Where(d =>
            {
                var id = FileId(d);
                if (id == null) return true;
                if (!Guid.TryParse(id, out var g) || !visible.Contains(g)) return false;
                seen[id] = seen.GetValueOrDefault(id) + 1;
                return seen[id] <= passagesPerFile;
            }).ToList();
        }

        /// <summary>
        /// Governance for the rest of the index: a product, glossary, saved query, dashboard / widget, table or column is
        /// returned only if the asker could open it — the same rule as everywhere else (role permission, then the resource's
        /// grants; owners always). Without a signed-in user, none of these are returned.
        /// </summary>
        private async Task<List<UniversalSearchDocument>> OnlyPermittedAssetsAsync(List<UniversalSearchDocument> docs)
        {
            using var quiet = ValuePulse.Backend.API.Services.ResourceGrants.AccessEventLog.Quiet(); // filtering results isn't an access
            var user = _http.HttpContext?.User;
            using var scope = _scopes.CreateScope();
            var evaluator = scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>();
            var guard = scope.ServiceProvider.GetRequiredService<ITableAccessGuard>();
            var kept = await FilterGovernedAsync(docs, user?.Identity?.IsAuthenticated == true,
                async (kind, ids, key) =>
                {
                    var r = await evaluator.EvaluatePermissionsForManyAsync(kind, ids, new[] { key }, user!, CancellationToken.None);
                    return ids.Where(id => r.TryGetValue(id, out var flags) && flags.TryGetValue(key, out var ok) && ok).ToHashSet();
                },
                async t => await guard.DenyReasonAsync(t, "repositoryDetailsRead", user!, CancellationToken.None) == null);
            if (kept.Count < docs.Count) _logger.LogInformation("Search governance: {Dropped} result(s) the user cannot open were removed", docs.Count - kept.Count);
            return kept;
        }

        /// <summary>Which grant decides whether a search result may be shown: (resource kind, id, permission key); null = not governed here.</summary>
        public static (string Kind, string Id, string Key)? GovernedKey(UniversalSearchDocument d)
        {
            static string? Part(string? id, string prefix) =>
                id != null && id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..].Split('/')[0] : null;
            string? x;
            switch (d.Type)
            {
                // products stay findable (name, description, owner) when Restricted: the same rule as the Products list
                case "Product": x = Part(d.Id, "Product/"); return x == null ? ("?", "", "") : (ResourceGrantKinds.Product, x, "productsList");
                case "Glossary": x = Part(d.Id, "Glossary/"); return x == null ? ("?", "", "") : (ResourceGrantKinds.Product, x, "productGlossaryRead");
                case "Query": x = Part(d.Id, "Query/"); return x == null ? ("?", "", "") : (ResourceGrantKinds.Explorer, x, "queriesList");
                case "Dashboard": x = Part(d.Id, "Dashboard/"); return x == null ? ("?", "", "") : (ResourceGrantKinds.BiBoard, x, "biBoardDetailsRead");
                case "Widget": x = Part(d.Id, "Widget/"); return x == null ? ("?", "", "") : (ResourceGrantKinds.BiBoard, x, "biBoardDetailsRead");
                case "Table":
                case "Column":
                    x = d.Route != null && d.Route.StartsWith("/repository/") ? d.Route["/repository/".Length..].Split('?')[0] : null;
                    return x == null ? ("?", "", "") : ("table", Uri.UnescapeDataString(x), "repositoryDetailsRead");
                default: return null; // WorkIQ files and wiki pages are filtered above; metrics follow their table
            }
        }

        /// <summary>
        /// Keeps the governed results the asker may open (one batch check per kind and permission; tables through the
        /// table guard) and every result not governed here. Signed out: none of the governed ones.
        /// </summary>
        public static async Task<List<UniversalSearchDocument>> FilterGovernedAsync(List<UniversalSearchDocument> docs, bool signedIn,
            Func<string, List<string>, string, Task<HashSet<string>>> allowedIds, Func<string, Task<bool>> tableAllowed)
        {
            var governed = docs.Select(d => (Doc: d, G: GovernedKey(d))).ToList();
            if (!governed.Any(x => x.G != null)) return docs;
            if (!signedIn) return governed.Where(x => x.G == null).Select(x => x.Doc).ToList();
            var allowed = new HashSet<(string, string)>();
            foreach (var group in governed.Where(x => x.G != null && x.G.Value.Kind is not ("?" or "table")).GroupBy(x => (x.G!.Value.Kind, x.G.Value.Key)))
            {
                var ids = group.Select(x => x.G!.Value.Id).Distinct().ToList();
                foreach (var id in await allowedIds(group.Key.Kind, ids, group.Key.Key)) allowed.Add((group.Key.Kind, id));
            }
            foreach (var t in governed.Where(x => x.G?.Kind == "table").Select(x => x.G!.Value.Id).Distinct())
                if (await tableAllowed(t)) allowed.Add(("table", t));
            return governed.Where(x => x.G == null || allowed.Contains((x.G.Value.Kind, x.G.Value.Id))).Select(x => x.Doc).ToList();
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
            doc.AdditionalPayload["similarity"] = point.Score; // the raw score, never boosted by reranking
            return doc;
        }
    }
}