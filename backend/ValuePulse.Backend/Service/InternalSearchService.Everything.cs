using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>One result of the enterprise search, in any kind of source.</summary>
    public sealed class EverythingHit
    {
        /// <summary>product | dashboard | kpi | table | concept | query | document | spreadsheet | presentation | pdf | wiki | connection | person | scenario | meeting | recording | channel</summary>
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Subtitle { get; set; }
        public string? Snippet { get; set; }
        /// <summary>a small label: 360, Certified, Tested ...</summary>
        public string? Badge { get; set; }
        /// <summary>matching parts inside it: columns of a table, widgets of a dashboard</summary>
        public List<string> Matches { get; set; } = new();
        /// <summary>how the client opens it: a drawer (product, repository) or a page route</summary>
        public string Open { get; set; } = "route";
        public string? Route { get; set; }
        public string? Tab { get; set; }
        public double Score { get; set; }
        /// <summary>products and tables that are assets: certified, deprecated (with the replacement) and 30-day use as counts</summary>
        public ValuePulse.Backend.API.Services.Catalog.TrustSignals? Trust { get; set; }
        internal UniversalSearchDocument Doc { get; set; } = new();
    }

    /// <summary>How enterprise search ranks (defaults from configuration Search:*; the evaluation compares variants).</summary>
    public sealed class SearchOptions
    {
        /// <summary>"arangosearch" (indexed BM25 with stemming) or "scan" (substring scan, the original)</summary>
        public string Engine { get; set; } = "arangosearch";
        /// <summary>lift items many things depend on (dashboards on a product, KPIs on a table, views, certification)</summary>
        public bool Authority { get; set; } = true;
        /// <summary>let the AI model reorder the top candidates: "off", "always", or "auto" — only when no result contains every
        /// word of the question (paraphrases, synonyms), where word matching is weakest</summary>
        public string Rerank { get; set; } = "auto";
    }

    public sealed class EverythingResults
    {
        public List<string> Terms { get; set; } = new();
        /// <summary>document-type words of the question ("note", "deck"): they steer which files rank first, without being required</summary>
        public List<string> Hints { get; set; } = new();
        /// <summary>what the person asked for, as shown ("revenue note")</summary>
        public string Display { get; set; } = "";
        /// <summary>the words as typed, when a mistyped word was corrected ("formla" → "formula")</summary>
        public string? CorrectedFrom { get; set; }
        /// <summary>terms found in at least one result</summary>
        public HashSet<string> Matched { get; set; } = new();
        /// <summary>group key → hits, in display order</summary>
        public List<(string Key, string Title, List<EverythingHit> Hits)> Groups { get; set; } = new();
        public int Total => Groups.Sum(g => g.Hits.Count);
    }

    public partial class InternalSearchService
    {
        private SearchOptions _options = new();

        private SearchOptions DefaultSearchOptions()
        {
            var cfg = _http.HttpContext?.RequestServices.GetService<IConfiguration>();
            return new SearchOptions
            {
                Engine = cfg?["Search:Engine"] ?? "arangosearch",
                Authority = cfg?.GetValue("Search:Authority", true) ?? true,
                Rerank = cfg?["Search:Rerank"] ?? "auto",
            };
        }

        private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "are", "any", "all", "our", "with", "about", "related", "relating", "information", "info",
            "data", "is", "there", "do", "have", "has", "what", "which", "where", "who", "how", "show", "find", "list", "give",
            "me", "us", "can", "you", "get", "some", "anything", "everything", "stuff", "things", "thing", "that", "this",
            "these", "those", "from", "into", "of", "on", "in", "to", "a", "an", "we", "my", "your", "available", "exist",
            "exists", "document", "documents", "doc", "docs", "file", "files", "report", "reports", "dashboard", "dashboards",
            "table", "tables", "asset", "assets", "product", "products", "dataset", "datasets", "source", "sources", "search",
            "look", "looking", "regarding", "around", "kind", "type", "types", "please", "know", "tell",
        };

        /// <summary>Words that say what kind of file is wanted, and the kinds they mean.</summary>
        private static readonly Dictionary<string, string[]> TypeWords = new(StringComparer.OrdinalIgnoreCase)
        {
            ["note"] = new[] { "document", "wiki" }, ["notes"] = new[] { "document", "wiki" }, ["memo"] = new[] { "document" }, ["memos"] = new[] { "document" },
            ["deck"] = new[] { "presentation" }, ["decks"] = new[] { "presentation" }, ["slides"] = new[] { "presentation" }, ["slide"] = new[] { "presentation" },
            ["presentation"] = new[] { "presentation" }, ["presentations"] = new[] { "presentation" },
            ["spreadsheet"] = new[] { "spreadsheet" }, ["spreadsheets"] = new[] { "spreadsheet" }, ["sheet"] = new[] { "spreadsheet" },
            ["sheets"] = new[] { "spreadsheet" }, ["workbook"] = new[] { "spreadsheet" }, ["workbooks"] = new[] { "spreadsheet" },
            ["pdf"] = new[] { "pdf" }, ["pdfs"] = new[] { "pdf" },
        };

        private static IEnumerable<string> Words(string? text) =>
            Regex.Matches((text ?? "").ToLowerInvariant(), @"[a-z0-9][a-z0-9_\-]*").Select(m => m.Value);

        /// <summary>
        /// Simple plural → singular: "revenues" → "revenue", "categories" → "category". Words ending in -is, -us, -ss or -os
        /// are left as they are (thrombosis, analysis, status, class, cosmos).
        /// </summary>
        public static string Singular(string w) =>
            w.Length > 4 && w.EndsWith("ies") ? w[..^3] + "y"
            : w.Length > 4 && w.EndsWith("s") && !w.EndsWith("ss") && !w.EndsWith("is") && !w.EndsWith("us") && !w.EndsWith("os") ? w[..^1]
            : w;

        /// <summary>The words to match: no stop words, no asset-type or file-type words, simple plural → singular, at most six.</summary>
        public static List<string> SearchTerms(string? text) =>
            Words(text).Where(w => (w.Length >= 3 || (w.Length == 2 && w.Any(char.IsDigit))) && !StopWords.Contains(w) && !TypeWords.ContainsKey(w))
                .Select(Singular).Distinct().Take(6).ToList();

        /// <summary>The file-type words of the question (note, deck, spreadsheet…).</summary>
        public static List<string> TypeHints(string? text) => Words(text).Where(TypeWords.ContainsKey).Distinct().ToList();

        /// <summary>
        /// Enterprise search across everything a person can open: data products (360s first), dashboards and their widgets,
        /// KPIs, tables and their columns, ontology concepts, saved queries, and WorkIQ documents and wiki pages. Keyword
        /// matching in every source (names weigh most), vectors for file passages; each source gets its own quota so one
        /// kind can't crowd out the others, then the usual governance filter.
        /// </summary>
        public async Task<EverythingResults> SearchEverythingAsync(string query, IReadOnlyCollection<string>? focus, long companyId, long? userId, CancellationToken ct = default, SearchOptions? options = null)
        {
            _options = options ?? DefaultSearchOptions();
            var terms = SearchTerms(query);
            var hints = TypeHints(query);
            // a question that is only a file type ("notes", "decks"): look for those words
            if (terms.Count == 0 && hints.Count > 0) { terms = hints.Select(Singular).Distinct().ToList(); hints = new(); }
            var result = new EverythingResults { Terms = terms, Hints = hints, Display = string.Join(" ", terms.Concat(hints)) };
            if (terms.Count == 0) return result;
            result = await SearchTermsAsync(result, query, focus, companyId, userId, ct);
            if (result.Total > 0 && terms.All(t => result.Matched.Contains(t))) return result;

            // a word found nowhere is probably mistyped: try the nearest word of the catalog's names (shown only when the
            // corrected search finds something this person can see, so a correction never reveals a hidden item)
            var vocabulary = await VocabularyAsync(companyId, ct);
            var corrected = terms.Select(t => result.Matched.Contains(t) || vocabulary.Contains(t) ? t : Nearest(t, vocabulary) ?? t).ToList();
            if (corrected.SequenceEqual(terms)) return result;
            var retry = new EverythingResults { Terms = corrected, Hints = hints, Display = string.Join(" ", corrected.Concat(hints)) };
            retry = await SearchTermsAsync(retry, query, focus, companyId, userId, ct);
            if (retry.Total == 0) return result;
            retry.CorrectedFrom = string.Join(" ", Words(query).Where(w => !StopWords.Contains(w)));
            return retry;
        }

        private async Task<EverythingResults> SearchTermsAsync(EverythingResults result, string query, IReadOnlyCollection<string>? focus, long companyId, long? userId, CancellationToken ct)
        {
            var terms = result.Terms;
            var hints = result.Hints;

            var tasks = new[]
            {
                Safe("products", () => ProductHitsAsync(terms, companyId, ct)),
                Safe("dashboards", () => DashboardHitsAsync(terms, companyId)),
                Safe("kpis", () => KpiHitsAsync(terms)),
                Safe("tables", () => TableHitsAsync(terms)),
                Safe("concepts", () => ConceptHitsAsync(terms)),
                Safe("queries", () => QueryHitsAsync(terms, companyId, ct)),
                Safe("files", () => FileHitsAsync(query, terms, hints, companyId, userId)),
                Safe("connections", () => ConnectionHitsAsync(terms, companyId, ct)),
                Safe("people", () => PeopleHitsAsync(terms, companyId, ct)),
                Safe("scenarios", () => ScenarioHitsAsync(terms, companyId, ct)),
                Safe("collab", () => CollabHitsAsync(terms, companyId, userId, ct)),
                Safe("wiki spaces", () => WikiSpaceHitsAsync(terms, companyId, userId, ct)),
                Safe("folders", () => FolderHitsAsync(terms, companyId, userId, ct)),
                Safe("chat messages", () => ChatMessageHitsAsync(terms, companyId, userId, ct)),
                Safe("mail", () => MailHitsAsync(terms, companyId, userId, ct)),
            };
            var all = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

            // governance: only what the asker could open
            var kept = new HashSet<UniversalSearchDocument>(await OnlyPermittedAssetsAsync(all.Select(h => h.Doc).ToList()));
            all = all.Where(h => kept.Contains(h.Doc)).ToList();

            // name coverage: the more of a name the question covers, the closer it is to what was asked for
            // ("retail workforce" → "Retail Workforce 360" before "Retail Workforce · BigQuery Iceberg 360")
            foreach (var h in all)
            {
                var nameWords = Words(h.Name).Where(w => w.Length >= 3 && !StopWords.Contains(w) && !w.All(char.IsDigit)).Select(Singular).Distinct().ToList();
                if (nameWords.Count == 0) continue;
                var covered = nameWords.Count(w => terms.Any(t => w.StartsWith(t, StringComparison.OrdinalIgnoreCase)));
                h.Score *= 1 + 0.25 * covered / nameWords.Count;
            }

            // authority: among matches, what more things depend on comes first (at most ×1.3; it never decides relevance)
            if (_options.Authority)
            {
                var authority = await AuthorityAsync(companyId, ct);
                foreach (var h in all)
                    if (authority.TryGetValue((h.Kind, h.Id ?? ""), out var boost)) h.Score *= boost;
            }

            // trust: certified and much-used assets rank first; deprecated ones go last (PlaceDeprecatedLast, after any rerank)
            await ApplyTrustAsync(all, companyId, ct);

            var groups = new List<(string Key, string Title, string[] Kinds, int Max)>
            {
                ("products", "Data products", new[] { "product" }, 8),
                ("dashboards", "Dashboards", new[] { "dashboard" }, 6),
                ("kpis", "KPIs & metrics", new[] { "kpi" }, 8),
                ("tables", "Tables & columns", new[] { "table" }, 8),
                ("concepts", "Business concepts", new[] { "concept" }, 6),
                ("queries", "Saved queries", new[] { "query" }, 6),
                ("files", "Documents & files", new[] { "document", "spreadsheet", "presentation", "pdf", "wiki" }, 8),
                ("places", "Folders & wiki spaces", new[] { "folder", "wikispace" }, 5),
                ("scenarios", "DecisionIQ scenarios", new[] { "scenario" }, 5),
                ("connections", "Connections", new[] { "connection" }, 5),
                ("collab", "Meetings, recordings & channels", new[] { "meeting", "recording", "channel" }, 6),
                ("messages", "Chat messages", new[] { "message" }, 5),
                ("mail", "Email", new[] { "email" }, 5),
                ("people", "People", new[] { "person" }, 5),
            };
            // a question about one kind ("which dashboards ...") shows that kind first, but never hides the rest
            var focused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in focus ?? Array.Empty<string>())
                switch (f.ToLowerInvariant())
                {
                    case "product": focused.Add("products"); break;
                    case "dashboard": case "widget": focused.Add("dashboards"); break;
                    case "metric": focused.Add("kpis"); break;
                    case "table": case "column": focused.Add("tables"); break;
                    case "query": focused.Add("queries"); break;
                    default: focused.Add("files"); break;
                }
            var doRerank = _options.Rerank switch
            {
                "always" or "true" => true,
                "auto" => terms.Count > 1 && !all.Any(h => Score(terms, (h.Name, 1), (h.Snippet, 1), (h.Subtitle, 1), (string.Join(" ", h.Matches), 1)).Matched == terms.Count),
                _ => false,
            };
            var reranked = doRerank ? await RerankAsync(query, groups.Select(g => (g.Key, all.Where(h => g.Kinds.Contains(h.Kind)).OrderByDescending(h => h.Score).Take(15).ToList())).ToList(), companyId, userId, ct) : null;
            foreach (var g in groups.OrderBy(g => focused.Contains(g.Key) ? 0 : 1))
            {
                // the model's choice and order replace the score cut-offs; a group it left out keeps the usual cut-offs
                if (reranked != null && reranked.TryGetValue(g.Key, out var chosen))
                {
                    if (chosen.Count > 0) result.Groups.Add((g.Key, g.Title, chosen.Take(g.Max).ToList()));
                    continue;
                }
                var hits = all.Where(h => g.Kinds.Contains(h.Kind)).OrderByDescending(h => h.Score).ThenBy(h => h.Name).ToList();
                // weak matches don't pad a group: under a third of its best hit is noise ("performance" alone for "constructor performance")
                if (hits.Count > 0) hits = hits.Where(h => h.Score >= hits[0].Score * 0.35).Take(g.Max).ToList();
                // three or more words: a hit with only one of them is about something else ("results" for "laboratory test results")
                if (terms.Count >= 3)
                    hits = hits.Where(h => Score(terms, (h.Name, 1), (h.Snippet, 1), (h.Subtitle, 1), (string.Join(" ", h.Matches), 1)).Matched >= 2).ToList();
                if (hits.Count > 0) result.Groups.Add((g.Key, g.Title, hits));
            }
            // last of all, after the model's rerank and the cut-offs: deprecated assets go below every other hit
            PlaceDeprecatedLast(result);
            // which words were found at all (in a name or text of any kept hit)
            foreach (var t in terms)
                if (result.Groups.SelectMany(x => x.Hits).Any(h => Score(new List<string> { t }, (h.Name, 1), (h.Snippet, 1), (h.Subtitle, 1)).Matched > 0 || h.Matches.Any(m => m.Contains(t, StringComparison.OrdinalIgnoreCase))))
                    result.Matched.Add(t);
            return result;
        }

        /// <summary>
        /// Reranking: the AI model reads the question with the top candidates of every group (name, kind, a short passage)
        /// and returns, per group, the ones that answer or clearly relate to it, best first — paraphrases and synonyms
        /// ("late flights" ↔ on-time performance) that word matching can't judge. Null when it fails: then the usual
        /// score cut-offs apply, so search never depends on it.
        /// </summary>
        private async Task<Dictionary<string, List<EverythingHit>>?> RerankAsync(string question, List<(string Key, List<EverythingHit> Hits)> groups, long companyId, long? userId, CancellationToken ct)
        {
            var ids = new Dictionary<string, (string Group, EverythingHit Hit)>();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("You rank enterprise search results. Question: \"" + question.Replace("\"", "'") + "\"");
            sb.AppendLine("For each group, return the ids of results that answer or clearly relate to the question, most useful first.");
            sb.AppendLine("Leave out results that only share a word but are about something else. Think of synonyms and everyday wording.");
            sb.AppendLine("Include every group key below, with [] when none of its results relate.");
            sb.AppendLine("Answer only JSON: {\"groups\": {\"<group>\": [\"<id>\", ...]}}");
            var n = 0;
            foreach (var (key, hits) in groups.Where(g => g.Hits.Count > 0))
            {
                sb.AppendLine($"\n[{key}]");
                foreach (var h in hits)
                {
                    var id = $"r{++n}";
                    ids[id] = (key, h);
                    var text = Regex.Replace(h.Snippet ?? "", @"<[^>]+>|\s+", " ").Trim();
                    sb.AppendLine($"{id}: {h.Name} — {h.Subtitle}{(text.Length > 0 ? " — " + (text.Length > 160 ? text[..160] : text) : "")}");
                }
            }
            if (n == 0) return new();
            try
            {
                using var scope = _scopes.CreateScope();
                var ai = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Connectors.AI.OpenAIService>();
                // search never waits on the model: past the limit the usual ranking is used
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(8));
                var call = ai.GetChatCompletionAsync(sb.ToString(), new ValuePulse.Backend.Connectors.AI.AiModelRequestContext
                {
                    CompanyId = companyId, UserId = userId, SessionId = "rerank-" + Guid.NewGuid().ToString("N")[..10],
                    ComponentId = "search-reranker", ComponentName = "Search Reranker", TierKey = "tier2",
                }, limit.Token);
                if (await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(8), ct)) != call)
                {
                    limit.Cancel();
                    _logger.LogInformation("Search reranking took over 8 s; using the usual ranking");
                    return null;
                }
                var raw = await call;
                var json = Regex.Match(raw ?? "", @"\{[\s\S]*\}").Value;
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var result = new Dictionary<string, List<EverythingHit>>();
                foreach (var g in doc.RootElement.GetProperty("groups").EnumerateObject())
                {
                    var list = new List<EverythingHit>();
                    foreach (var idEl in g.Value.EnumerateArray())
                        if (idEl.GetString() is { } id && ids.TryGetValue(id, out var x) && x.Group == g.Name && !list.Contains(x.Hit)) list.Add(x.Hit);
                    // keep the model's order visible in the scores (the JSON API sorts by score)
                    for (var i = 0; i < list.Count; i++) list[i].Score = 100 - i + list[i].Score / 1000;
                    result[g.Name] = list;
                }
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Search reranking failed; using score cut-offs");
                return null;
            }
        }

        /// <summary>
        /// Deprecated assets rank below every non-deprecated hit of the whole result: last within their group, and with a
        /// score under the lowest other score, so a list flattened across groups by score (the JSON API, the Work picker)
        /// puts them last too. Their order among themselves is kept. Runs after the rerank, whose scores (100 - rank) would
        /// otherwise lift a deprecated pick to the top.
        /// </summary>
        public static void PlaceDeprecatedLast(EverythingResults result)
        {
            static bool Dep(EverythingHit h) => h.Trust?.Deprecated != null;
            for (var i = 0; i < result.Groups.Count; i++)
            {
                var (key, title, hits) = result.Groups[i];
                if (hits.Any(Dep)) result.Groups[i] = (key, title, hits.Where(h => !Dep(h)).Concat(hits.Where(Dep)).ToList());
            }
            var all = result.Groups.SelectMany(g => g.Hits).ToList();
            var deprecated = all.Where(Dep).ToList();
            var live = all.Where(h => !Dep(h)).ToList();
            if (deprecated.Count == 0 || live.Count == 0) return;
            var floor = live.Min(h => h.Score);
            var top = deprecated.Max(h => h.Score);
            // strictly under the lowest other score, keeping their order among themselves (ratio 0..1)
            foreach (var h in deprecated)
            {
                var ratio = top > 0 && h.Score > 0 ? h.Score / top : 0;
                h.Score = floor > 0 ? floor * (0.5 + 0.4 * ratio) : floor - 1 + 0.5 * ratio;
            }
        }

        /// <summary>
        /// Trust signals for the product and table hits (after the governance filter, so only assets the asker may see):
        /// certified and much-used assets score up to ×1.5; deprecated ones are placed last by the caller. Never fails a search.
        /// </summary>
        private async Task ApplyTrustAsync(List<EverythingHit> all, long companyId, CancellationToken ct)
        {
            var candidates = all.Where(h => h.Kind is "product" or "table").ToList();
            if (candidates.Count == 0) return;
            try
            {
                using var scope = _scopes.CreateScope();
                var trust = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Catalog.CatalogTrustService>();
                var user = _http.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
                var tableAsset = await trust.AssetsOfTablesAsync(companyId, candidates.Where(h => h.Kind == "table").Select(h => h.Id).ToList(), ct);
                long? ProductOf(EverythingHit h) => h.Kind == "product" ? (long.TryParse(h.Id, out var n) ? n : null) : tableAsset.TryGetValue(h.Id, out var a) ? a : null;
                var ids = candidates.Select(ProductOf).Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
                var signals = await trust.SignalsAsync(companyId, user, ids, ct);
                var most = signals.Values.Select(s => s.Usage.Queries).DefaultIfEmpty(0).Max();
                foreach (var h in candidates)
                    if (ProductOf(h) is { } pid && signals.TryGetValue(pid, out var s))
                    {
                        h.Trust = s;
                        h.Score *= ValuePulse.Backend.API.Services.Catalog.CatalogTrustService.Boost(s, most);
                    }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "search: trust signals"); }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (Dictionary<(string, string), double> Boost, DateTime At)> Authorities = new();

        /// <summary>
        /// How much depends on each product, dashboard and table — a PageRank-like prior from the catalog graph:
        /// products: dashboards built on them, 360s that include them, saved queries, certification, being a 360;
        /// dashboards: views, favourites, certification; tables: products and saved queries on them.
        /// Boost = 1 + 0.3 × log(1 + dependants) / log(1 + most dependants of that kind). Cached 10 minutes.
        /// </summary>
        private async Task<Dictionary<(string, string), double>> AuthorityAsync(long companyId, CancellationToken ct)
        {
            if (Authorities.TryGetValue(companyId, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10)) return hit.Boost;
            var raw = new Dictionary<(string, string), double>();
            void Add(string kind, string? id, double v) { if (!string.IsNullOrEmpty(id) && v > 0) raw[(kind, id)] = raw.GetValueOrDefault((kind, id)) + v; }
            try
            {
                var boards = await _graph.QueryAsync<BoardAuthority>(@"
                    FOR b IN Board FILTER b.companyId == @co
                        RETURN { Key: b._key, Views: LENGTH(ATTRIBUTES(b.viewedBy || {})), Favs: LENGTH(b.favoritedBy || []),
                                 Certified: b.certified != null AND b.certified.stale != true,
                                 Products: (FOR s IN (b.sources || []) FILTER s.from == 'product' RETURN TO_STRING(s.entity)) }",
                    new Dictionary<string, object> { ["co"] = companyId });
                foreach (var b in boards)
                {
                    Add("dashboard", b.Key, b.Views + 2 * b.Favs + (b.Certified ? 5 : 0));
                    foreach (var p in b.Products ?? new()) Add("product", p, 3);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "authority: boards"); }
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var products = await db.Products.AsNoTracking().Where(p => p.CompanyId == companyId)
                    .Select(p => new { p.Id, p.Kit, p.Assets, p.RepositoryId, p.CertificationJson }).ToListAsync(ct);
                foreach (var p in products)
                {
                    if (p.Kit == "360") Add("product", p.Id.ToString(), 3);
                    if (ValuePulse.Backend.Models.API.Products.Certification.IsCertifiedJson(p.CertificationJson)) Add("product", p.Id.ToString(), 5);
                    foreach (var a in p.Assets ?? new()) Add("product", a.ToString(), 2);
                    Add("table", p.RepositoryId, 3);
                }
                foreach (var q in await db.Explorers.AsNoTracking().Where(q => q.CompanyId == companyId).Select(q => new { q.SourceFrom, q.SourceEntity }).ToListAsync(ct))
                    Add(q.SourceFrom == "product" ? "product" : "table", q.SourceEntity?.Replace("Table/", ""), 1);
            }
            var boost = new Dictionary<(string, string), double>();
            foreach (var kind in raw.Keys.Select(k => k.Item1).Distinct())
            {
                var max = Math.Log(1 + raw.Where(kv => kv.Key.Item1 == kind).Max(kv => kv.Value));
                foreach (var kv in raw.Where(kv => kv.Key.Item1 == kind))
                    boost[kv.Key] = 1 + 0.3 * (max > 0 ? Math.Log(1 + kv.Value) / max : 0);
            }
            Authorities[companyId] = (boost, DateTime.UtcNow);
            return boost;
        }

        private sealed class BoardAuthority
        {
            public string Key { get; set; } = "";
            public int Views { get; set; }
            public int Favs { get; set; }
            public bool Certified { get; set; }
            public List<string>? Products { get; set; }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (HashSet<string> Words, DateTime At)> Vocabularies = new();

        /// <summary>Words of the company's product, dashboard, concept, saved-query and file names (cached 5 minutes).</summary>
        private async Task<HashSet<string>> VocabularyAsync(long companyId, CancellationToken ct)
        {
            if (Vocabularies.TryGetValue(companyId, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(5)) return hit.Words;
            var names = new List<string?>();
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                names.AddRange(await db.Products.AsNoTracking().Where(p => p.CompanyId == companyId).Select(p => p.Name).ToListAsync(ct));
                names.AddRange(await db.Explorers.AsNoTracking().Where(q => q.CompanyId == companyId).Select(q => q.Name).ToListAsync(ct));
                names.AddRange(await db.WorkIqFiles.AsNoTracking().Where(f => f.CompanyId == companyId).Select(f => f.Name).ToListAsync(ct));
            }
            try
            {
                names.AddRange(await _graph.QueryAsync<string?>("FOR b IN Board FILTER b.companyId == @co RETURN b.name", new Dictionary<string, object> { ["co"] = companyId }));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "vocabulary: boards"); }
            var words = names.SelectMany(n => Words(n)).Where(w => w.Length >= 3).Select(Singular).ToHashSet();
            Vocabularies[companyId] = (words, DateTime.UtcNow);
            return words;
        }

        /// <summary>The closest vocabulary word: one edit for short words, two for longer ones; same first letter.</summary>
        private static string? Nearest(string word, HashSet<string> vocabulary)
        {
            if (word.Length < 4 || word.Any(char.IsDigit)) return null;
            var max = word.Length <= 5 ? 1 : 2;
            return vocabulary.Where(v => v[0] == word[0] && Math.Abs(v.Length - word.Length) <= max)
                .Select(v => (v, d: Distance(word, v))).Where(x => x.d <= max).OrderBy(x => x.d).ThenBy(x => x.v.Length).Select(x => x.v).FirstOrDefault();
        }

        /// <summary>Edit distance with transpositions (optimal string alignment).</summary>
        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) d[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            return d[a.Length, b.Length];
        }

        private async Task<List<EverythingHit>> Safe(string what, Func<Task<List<EverythingHit>>> run)
        {
            try { return await run(); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Enterprise search: {What} failed", what);
                return new List<EverythingHit>();
            }
        }

        /// <summary>weighted keyword score: every term found in a field adds that field's weight; names weigh most</summary>
        private static (double Score, int Matched) Score(List<string> terms, params (string? Text, double Weight)[] fields)
        {
            double score = 0;
            var matched = 0;
            foreach (var t in terms)
            {
                var best = 0.0;
                foreach (var (text, weight) in fields)
                    // a word counts where a word starts ("event" in "events", not "action" in "transaction")
                    if (!string.IsNullOrEmpty(text) && text.Contains(t, StringComparison.OrdinalIgnoreCase)
                        && Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(t)}", RegexOptions.IgnoreCase))
                        best = Math.Max(best, weight);
                if (best > 0) { matched++; score += best; }
            }
            // every term matched beats a partial match
            if (terms.Count > 1 && matched == terms.Count) score *= 1.5;
            return (score, matched);
        }

        /// <summary>the passage of a long text around the first matching term (glossaries, notes)</summary>
        private static string? Passage(string? text, List<string> terms, int max = 200)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = Regex.Replace(text, @"[#*_`>|]+", " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            var at = terms.Select(x => t.IndexOf(x, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
            var start = at > 80 ? t.LastIndexOf(' ', at - 60) + 1 : 0;
            var s = (start > 0 ? "…" : "") + t[start..];
            return s.Length > max ? s[..(s.LastIndexOf(' ', max) is var c && c > max / 2 ? c : max)] + "…" : s;
        }

        private async Task<List<EverythingHit>> ProductHitsAsync(List<string> terms, long companyId, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var products = await db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && (p.Status == null || p.Status.ToLower() != "archived"))
                .Select(p => new { p.Id, p.Name, p.Kit, p.Note, p.ChatContext, p.Glossary, p.Department, p.Assets }).ToListAsync(ct);
            var hits = new List<EverythingHit>();
            foreach (var p in products)
            {
                var (score, matched) = Score(terms, (p.Name, 8), (p.ChatContext, 3), (p.Note, 3), (p.Glossary, 1.5));
                if (matched == 0) continue;
                var is360 = string.Equals(p.Kit, "360", StringComparison.OrdinalIgnoreCase);
                var inName = Score(terms, (p.Name, 1)).Matched > 0;
                hits.Add(new EverythingHit
                {
                    Kind = "product",
                    Id = p.Id.ToString(),
                    Name = p.Name,
                    Subtitle = is360 ? $"360 data product · {p.Assets?.Count ?? 0} datasets" : "Data product",
                    Badge = is360 ? "360" : null,
                    Snippet = Passage(inName ? (p.ChatContext ?? p.Note) : (Score(terms, (p.ChatContext, 1), (p.Note, 1)).Matched > 0 ? (p.ChatContext + " " + p.Note) : p.Glossary), terms),
                    Open = "product",
                    Tab = inName || Score(terms, (p.Note, 1), (p.ChatContext, 1)).Matched > 0 ? "details" : "glossary",
                    // 360s first: they answer across datasets
                    Score = score * (is360 ? 1.3 : 1),
                    Doc = new UniversalSearchDocument { Type = "Product", Id = $"Product/{p.Id}", Name = p.Name, Description = p.Note },
                });
            }
            return hits;
        }

        private sealed class BoardRow
        {
            public string Key { get; set; } = "";
            public string? Name { get; set; }
            public string? Note { get; set; }
            public List<WidgetRow>? Widgets { get; set; }
        }
        private sealed class WidgetRow
        {
            public string? Name { get; set; }
            public string? Insight { get; set; }
        }

        private async Task<List<EverythingHit>> DashboardHitsAsync(List<string> terms, long companyId)
        {
            var rows = await _graph.QueryAsync<BoardRow>(@"
                FOR b IN Board
                    FILTER TO_STRING(b.companyId) == @cid
                    RETURN { Key: b._key, Name: b.name, Note: b.note || b.description,
                             Widgets: (FOR w IN (IS_ARRAY(b.widgets) ? b.widgets : []) RETURN { Name: w.name, Insight: w.insight }) }",
                new Dictionary<string, object> { ["cid"] = companyId.ToString() });
            var hits = new List<EverythingHit>();
            foreach (var b in rows)
            {
                var widgets = (b.Widgets ?? new()).Where(w => Score(terms, (w.Name, 1), (w.Insight, 1)).Matched > 0).Select(w => w.Name ?? "").Where(n => n != "").Distinct().ToList();
                var (score, matched) = Score(terms, (b.Name, 8), (b.Note, 2));
                if (matched == 0 && widgets.Count == 0) continue;
                hits.Add(new EverythingHit
                {
                    Kind = "dashboard",
                    Id = b.Key,
                    Name = b.Name ?? "Dashboard",
                    Subtitle = $"Dashboard · {b.Widgets?.Count ?? 0} widgets",
                    Snippet = Passage(b.Note, terms),
                    Matches = widgets.Take(4).ToList(),
                    Route = $"/bi/{b.Key}",
                    Score = score + Math.Min(widgets.Count, 3) * 2.5,
                    Doc = new UniversalSearchDocument { Type = "Dashboard", Id = $"Dashboard/{b.Key}", Name = b.Name, Description = b.Note },
                });
            }
            return hits;
        }

        private sealed class KpiRow
        {
            public string Key { get; set; } = "";
            public string? Title { get; set; }
            public string? Description { get; set; }
            public string? Expression { get; set; }
            public string? TableKey { get; set; }
            public string? Table { get; set; }
            public string? Tested { get; set; }
        }

        private async Task<List<EverythingHit>> KpiHitsAsync(List<string> terms)
        {
            var indexed = await IndexedAsync();
            var rows = await _graph.QueryAsync<KpiRow>(indexed ? @"
                LET q = TOKENS(@text, 'vp_text_en')
                FOR k IN vp_catalog_search SEARCH ANALYZER(k.title IN q OR k.description IN q, 'vp_text_en')
                    OPTIONS { collections: ['TableKpi'] }
                    SORT BM25(k) DESC
                    LET t = DOCUMENT(CONCAT('Table/', k.tableId))
                    FILTER t != null
                    LIMIT 400
                    RETURN { Key: k._key, Title: k.title, Description: k.description, Expression: k.expression,
                             TableKey: k.tableId, Table: t.friendlyName || t.name, Tested: TO_STRING(k.isTested) }" : @"
                FOR k IN TableKpi
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', k.title, k.description))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    LET t = DOCUMENT(CONCAT('Table/', k.tableId))
                    FILTER t != null
                    LIMIT 400
                    RETURN { Key: k._key, Title: k.title, Description: k.description, Expression: k.expression,
                             TableKey: k.tableId, Table: t.friendlyName || t.name, Tested: TO_STRING(k.isTested) }",
                indexed ? new Dictionary<string, object> { ["text"] = string.Join(' ', terms) } : new Dictionary<string, object> { ["terms"] = terms });
            var hits = new List<EverythingHit>();
            // one card per KPI name (the same KPI on bronze / silver / gold copies), tested ones first
            foreach (var group in rows.GroupBy(r => (r.Title ?? "").Trim().ToLowerInvariant()))
            {
                var k = group.OrderByDescending(r => string.Equals(r.Tested, "true", StringComparison.OrdinalIgnoreCase)).First();
                var others = group.Select(r => r.Table).Where(t => t != k.Table).Distinct().Count();
                var (score, matched) = Score(terms, (k.Title, 7), (k.Description, 2));
                if (matched == 0) continue;
                var tested = string.Equals(k.Tested, "true", StringComparison.OrdinalIgnoreCase);
                hits.Add(new EverythingHit
                {
                    Kind = "kpi",
                    Id = k.Key,
                    Name = k.Title ?? "KPI",
                    Subtitle = $"KPI · {k.Table}",
                    Snippet = k.Description,
                    Badge = tested ? "Tested" : null,
                    Open = "repository",
                    Tab = "semantics",
                    Score = score * (tested ? 1.1 : 1),
                    Doc = new UniversalSearchDocument { Type = "Table", Id = $"Table/{k.TableKey}", Route = $"/repository/{k.TableKey}", Name = k.Title, Description = k.Description },
                }.WithOpenId(k.TableKey!, others > 0 ? $"{k.Table} (+{others} more table{(others > 1 ? "s" : "")})" : k.Table));
            }
            return hits;
        }

        private sealed class TableRow
        {
            public string Key { get; set; } = "";
            public string? Name { get; set; }
            public string? Friendly { get; set; }
            public string? Summary { get; set; }
            public string? Full { get; set; }
            public string? Seen { get; set; }
            public string? Column { get; set; }
        }

        /// <summary>Whether to use the catalog's keyword index (ArangoSearch, BM25 + stemming) instead of scanning every document.</summary>
        private async Task<bool> IndexedAsync() =>
            string.Equals(_options.Engine, "arangosearch", StringComparison.OrdinalIgnoreCase) && await _graph.EnsureCatalogSearchAsync();

        private async Task<List<EverythingHit>> TableHitsAsync(List<string> terms)
        {
            var bind = new Dictionary<string, object> { ["terms"] = terms };
            var indexed = await IndexedAsync();
            if (indexed) bind = new Dictionary<string, object> { ["text"] = string.Join(' ', terms) };
            var direct = await _graph.QueryAsync<TableRow>(indexed
                ? @"LET q = TOKENS(@text, 'vp_text_en')
                    FOR t IN vp_catalog_search SEARCH ANALYZER(t.name IN q OR t.friendlyName IN q OR t.summary IN q OR t.fullName IN q, 'vp_text_en')
                        OPTIONS { collections: ['Table'] }
                        SORT BM25(t) DESC LIMIT 300
                        RETURN { Key: t._key, Name: t.name, Friendly: t.friendlyName, Summary: t.summary, Full: t.fullName, Seen: TO_STRING(t.lastSeenAt) }"
                : @"
                FOR t IN Table
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', t.name, t.friendlyName, t.summary))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    RETURN { Key: t._key, Name: t.name, Friendly: t.friendlyName, Summary: t.summary, Full: t.fullName, Seen: TO_STRING(t.lastSeenAt) }", bind);
            var viaColumns = await _graph.QueryAsync<TableRow>(indexed
                ? @"LET q = TOKENS(@text, 'vp_text_en')
                    FOR c IN vp_catalog_search SEARCH ANALYZER(c.name IN q OR c.businessMeaning IN q, 'vp_text_en')
                        OPTIONS { collections: ['Column'] }
                        SORT BM25(c) DESC LIMIT 600
                        FOR t IN 1..1 INBOUND c HasColumn
                        RETURN { Key: t._key, Name: t.name, Friendly: t.friendlyName, Summary: t.summary, Full: t.fullName, Seen: TO_STRING(t.lastSeenAt), Column: c.name }"
                : @"
                FOR c IN Column
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', c.name, c.businessMeaning))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    FOR t IN 1..1 INBOUND c HasColumn
                        LIMIT 600
                        RETURN { Key: t._key, Name: t.name, Friendly: t.friendlyName, Summary: t.summary, Full: t.fullName, Seen: TO_STRING(t.lastSeenAt), Column: c.name }", bind);
            var (removedKeys, removedNames) = await RemovedTablesAsync();
            var hits = new List<EverythingHit>();
            // one table per full name (the most recently seen copy)
            foreach (var g in direct.Concat(viaColumns).Where(r => !removedKeys.Contains(r.Key) && (r.Full == null || !removedNames.Contains(r.Full)))
                         .GroupBy(r => (r.Full ?? r.Key).ToLowerInvariant()))
            {
                var t = g.OrderByDescending(r => r.Seen).First();
                var columns = g.Where(r => r.Column != null).Select(r => r.Column!).Distinct().ToList();
                var (score, matched) = Score(terms, (t.Friendly, 7), (t.Name, 6), (t.Summary, 1.5));
                if (matched == 0 && columns.Count == 0) continue;
                hits.Add(new EverythingHit
                {
                    Kind = "table",
                    Id = t.Key,
                    Name = t.Friendly ?? t.Name ?? "Table",
                    Subtitle = t.Full,
                    Snippet = Passage(t.Summary, terms, 160),
                    Matches = columns.Take(5).ToList(),
                    Open = "repository",
                    Tab = "details",
                    Score = score + Math.Min(columns.Count, 4) * 2,
                    Doc = new UniversalSearchDocument { Type = "Table", Id = $"Table/{t.Key}", Route = $"/repository/{t.Key}", Name = t.Name, Description = t.Summary },
                });
            }
            return hits;
        }

        private sealed class ConceptRow
        {
            public string Key { get; set; } = "";
            public string? Label { get; set; }
            public string? Description { get; set; }
            public string? Words { get; set; }
            public string? ProductId { get; set; }
            public string? Product { get; set; }
        }

        private async Task<List<EverythingHit>> ConceptHitsAsync(List<string> terms)
        {
            var indexed = await IndexedAsync();
            var rows = await _graph.QueryAsync<ConceptRow>(indexed
                ? @"LET q = TOKENS(@text, 'vp_text_en')
                    FOR o IN vp_catalog_search SEARCH ANALYZER(o.label IN q OR o.description IN q OR o.keywords IN q OR o.synonyms IN q, 'vp_text_en')
                        OPTIONS { collections: ['OntologyConcept'] }
                        SORT BM25(o) DESC LIMIT 200
                        LET words = CONCAT_SEPARATOR(' ', o.keywords, o.synonyms)
                        RETURN { Key: o._key, Label: o.label, Description: o.description, Words: TO_STRING(words), ProductId: TO_STRING(o.productId) }"
                : @"
                FOR o IN OntologyConcept
                    LET words = CONCAT_SEPARATOR(' ', o.keywords, o.synonyms)
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', o.label, o.description, words))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    LIMIT 200
                    RETURN { Key: o._key, Label: o.label, Description: o.description, Words: TO_STRING(words), ProductId: TO_STRING(o.productId) }",
                indexed ? new Dictionary<string, object> { ["text"] = string.Join(' ', terms) } : new Dictionary<string, object> { ["terms"] = terms });
            if (rows.Count == 0) return new();
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ids = rows.Select(r => long.TryParse(r.ProductId, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
            var names = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id.ToString(), p => p.Name);
            var hits = new List<EverythingHit>();
            foreach (var o in rows)
            {
                if (o.ProductId == null || !names.TryGetValue(o.ProductId, out var product)) continue;
                var (score, matched) = Score(terms, (o.Label, 7), (o.Words, 3), (o.Description, 1.5));
                if (matched == 0) continue;
                hits.Add(new EverythingHit
                {
                    Kind = "concept",
                    Id = o.ProductId,
                    Name = o.Label ?? "Concept",
                    Subtitle = $"Business concept · {product}",
                    Snippet = o.Description,
                    Open = "product",
                    Tab = "semantics",
                    Score = score,
                    Doc = new UniversalSearchDocument { Type = "Product", Id = $"Product/{o.ProductId}", Name = o.Label, Description = o.Description },
                });
            }
            return hits;
        }

        private async Task<List<EverythingHit>> QueryHitsAsync(List<string> terms, long companyId, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var queries = await db.Explorers.AsNoTracking().Where(q => q.CompanyId == companyId)
                .Select(q => new { q.Id, q.Name, q.Note, q.Input }).ToListAsync(ct);
            var hits = new List<EverythingHit>();
            foreach (var q in queries)
            {
                var (score, matched) = Score(terms, (q.Name, 7), (q.Note, 3), (q.Input, 1));
                if (matched == 0) continue;
                hits.Add(new EverythingHit
                {
                    Kind = "query",
                    Id = q.Id.ToString(),
                    Name = q.Name,
                    Subtitle = "Saved query · Explorer",
                    Snippet = Passage(q.Note, terms) ?? Passage(q.Input, terms, 140),
                    Route = $"/explorer?from=query&entity={q.Id}",
                    Score = score,
                    Doc = new UniversalSearchDocument { Type = "Query", Id = $"Query/{q.Id}", Name = q.Name, Description = q.Note },
                });
            }
            return hits;
        }

        /// <summary>
        /// Documents, spreadsheets, presentations, PDFs and wiki pages. Candidates come from two retrievals — meaning
        /// (dense vectors) and keywords (sparse vectors, fused by rank) — so a passage that uses the exact words is found
        /// even when another file is closer in meaning. Each passage is scored on its full text and the file name; a file
        /// that contains every word ranks above one that has only some; type words of the question ("note", "deck") lift
        /// files of that kind or with that word in the name.
        /// </summary>
        private async Task<List<EverythingHit>> FileHitsAsync(string query, List<string> terms, List<string> hints, long companyId, long? userId)
        {
            var types = new[] { "Document", "Spreadsheet", "Presentation", "PDF", "Wiki" };
            var decision = new RouterDecision { Intent = SearchIntent.DirectSearch, SearchQuery = string.Join(' ', terms.Concat(hints)), FocusEntities = types.ToList() };
            var dense = await ExecuteInternalSearchAsync(decision, companyId, userId, passagesPerFile: 3);
            var keyword = new List<UniversalSearchDocument>();
            try
            {
                var text = string.Join(' ', terms.Concat(hints));
                var points = await _hybridService.ExecuteHybridSearchAsync((await _embeddingService.GetEmbeddingAsync(text)).ToArray(),
                    _qdrantService.GenerateSparseVector(text), companyId, limit: 50, types: types);
                keyword = await OnlyOpenableWorkIqFilesAsync(points.Select(MapPointToDocument).ToList(), companyId, userId, 3);
                keyword = await OnlyPermittedAssetsAsync(keyword);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Enterprise search: keyword retrieval for files failed"); }

            // the question's words in their order ("revenue note"): a passage with the exact phrase is what was asked for
            var phrase = string.Join(' ', Words(query).Where(w => w.Length >= 3 && !StopWords.Contains(w)));
            if (phrase.Split(' ').Length < 2) phrase = "";
            var kinds = new HashSet<string>(hints.SelectMany(h => TypeWords.TryGetValue(h, out var k) ? k : Array.Empty<string>()), StringComparer.OrdinalIgnoreCase);
            var best = new Dictionary<string, EverythingHit>(StringComparer.Ordinal);
            var fromKeyword = new HashSet<UniversalSearchDocument>(keyword);
            foreach (var d in dense.Concat(keyword))
            {
                var fullText = d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("text", out var tx) ? tx?.ToString() : null;
                var body = string.IsNullOrWhiteSpace(fullText) ? d.Description : fullText;
                var (score, matched) = Score(terms, (d.Name, 7), (body, 2));
                // meaning: the raw vector similarity of the dense retrieval (the reranked relevance_score has boosts added;
                // keyword retrieval's fused rank isn't a similarity at all)
                var rel = !fromKeyword.Contains(d) && d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("similarity", out var r) && double.TryParse(r?.ToString(), out var v) ? v : 0;
                // a passage without any of the words is kept only when the meaning is very close — measured by vector
                // similarity; keyword retrieval's fused rank scores aren't similarities, so those need a word
                if (matched == 0 && rel < 0.55) continue;
                // some of the words, not all: below every file that has them all
                if (terms.Count > 1 && matched < terms.Count) score *= 0.5;
                var kind = (d.Type ?? "document").ToLowerInvariant();
                if (kinds.Contains(kind)) score *= 1.3;
                if (hints.Any(h => (d.Name ?? "").Contains(Singular(h), StringComparison.OrdinalIgnoreCase))) score += 2;
                if (phrase.Length > 0 && ((d.Name ?? "").Contains(phrase, StringComparison.OrdinalIgnoreCase) || (body ?? "").Contains(phrase, StringComparison.OrdinalIgnoreCase))) score += 8; // worth more than one word in the name
                var total = score + rel * 3;
                var fileKey = d.Route ?? d.Id;
                if (best.TryGetValue(fileKey, out var have) && have.Score >= total) continue;
                best[fileKey] = new EverythingHit
                {
                    Kind = kind,
                    Id = d.Id,
                    Name = d.Name ?? "File",
                    Subtitle = $"{d.Type} · {d.Owner}",
                    Snippet = Passage(body, terms, 220) ?? d.Description,
                    Route = d.Route,
                    Score = total,
                    Doc = d,
                };
            }
            return best.Values.ToList();
        }
    }

    internal static class EverythingHitExtensions
    {
        /// <summary>the drawer a KPI opens: its table</summary>
        public static EverythingHit WithOpenId(this EverythingHit h, string tableKey, string? table)
        {
            h.Id = tableKey;
            h.Subtitle = $"KPI · {table}";
            return h;
        }
    }
}
