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
        /// <summary>product | dashboard | kpi | table | concept | query | document | spreadsheet | presentation | pdf | wiki</summary>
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
        internal UniversalSearchDocument Doc { get; set; } = new();
    }

    public sealed class EverythingResults
    {
        public List<string> Terms { get; set; } = new();
        /// <summary>group key → hits, in display order</summary>
        public List<(string Key, string Title, List<EverythingHit> Hits)> Groups { get; set; } = new();
        public int Total => Groups.Sum(g => g.Hits.Count);
    }

    public partial class InternalSearchService
    {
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

        /// <summary>The words to match: no stop words or asset-type words, simple plural → singular, at most six.</summary>
        public static List<string> SearchTerms(string? text)
        {
            var words = Regex.Matches((text ?? "").ToLowerInvariant(), @"[a-z0-9][a-z0-9_\-]*").Select(m => m.Value)
                .Where(w => w.Length >= 3 && !StopWords.Contains(w))
                .Select(w => w.Length > 4 && w.EndsWith("ies") ? w[..^3] + "y" : w.Length > 4 && w.EndsWith("s") && !w.EndsWith("ss") ? w[..^1] : w)
                .Distinct().Take(6).ToList();
            return words;
        }

        /// <summary>
        /// Enterprise search across everything a person can open: data products (360s first), dashboards and their widgets,
        /// KPIs, tables and their columns, ontology concepts, saved queries, and WorkIQ documents and wiki pages. Keyword
        /// matching in every source (names weigh most), vectors for file passages; each source gets its own quota so one
        /// kind can't crowd out the others, then the usual governance filter.
        /// </summary>
        public async Task<EverythingResults> SearchEverythingAsync(string query, IReadOnlyCollection<string>? focus, long companyId, long? userId, CancellationToken ct = default)
        {
            var terms = SearchTerms(query);
            var result = new EverythingResults { Terms = terms };
            if (terms.Count == 0) return result;

            var tasks = new[]
            {
                Safe("products", () => ProductHitsAsync(terms, companyId, ct)),
                Safe("dashboards", () => DashboardHitsAsync(terms, companyId)),
                Safe("kpis", () => KpiHitsAsync(terms)),
                Safe("tables", () => TableHitsAsync(terms)),
                Safe("concepts", () => ConceptHitsAsync(terms)),
                Safe("queries", () => QueryHitsAsync(terms, companyId, ct)),
                Safe("files", () => FileHitsAsync(query, terms, companyId, userId)),
            };
            var all = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

            // governance: only what the asker could open
            var kept = new HashSet<UniversalSearchDocument>(await OnlyPermittedAssetsAsync(all.Select(h => h.Doc).ToList()));
            all = all.Where(h => kept.Contains(h.Doc)).ToList();

            var groups = new List<(string Key, string Title, string[] Kinds, int Max)>
            {
                ("products", "Data products", new[] { "product" }, 8),
                ("dashboards", "Dashboards", new[] { "dashboard" }, 6),
                ("kpis", "KPIs & metrics", new[] { "kpi" }, 8),
                ("tables", "Tables & columns", new[] { "table" }, 8),
                ("concepts", "Business concepts", new[] { "concept" }, 6),
                ("queries", "Saved queries", new[] { "query" }, 6),
                ("files", "Documents & files", new[] { "document", "spreadsheet", "presentation", "pdf", "wiki" }, 8),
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
            foreach (var g in groups.OrderBy(g => focused.Contains(g.Key) ? 0 : 1))
            {
                var hits = all.Where(h => g.Kinds.Contains(h.Kind)).OrderByDescending(h => h.Score).ThenBy(h => h.Name).Take(g.Max).ToList();
                if (hits.Count > 0) result.Groups.Add((g.Key, g.Title, hits));
            }
            return result;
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
                    if (!string.IsNullOrEmpty(text) && text.Contains(t, StringComparison.OrdinalIgnoreCase))
                    {
                        // a whole word counts more than part of a longer one
                        var whole = Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(t)}", RegexOptions.IgnoreCase);
                        best = Math.Max(best, whole ? weight : weight * 0.6);
                    }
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
            var rows = await _graph.QueryAsync<KpiRow>(@"
                FOR k IN TableKpi
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', k.title, k.description))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    LET t = DOCUMENT(CONCAT('Table/', k.tableId))
                    FILTER t != null
                    LIMIT 400
                    RETURN { Key: k._key, Title: k.title, Description: k.description, Expression: k.expression,
                             TableKey: k.tableId, Table: t.friendlyName || t.name, Tested: TO_STRING(k.isTested) }",
                new Dictionary<string, object> { ["terms"] = terms });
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

        private async Task<List<EverythingHit>> TableHitsAsync(List<string> terms)
        {
            var bind = new Dictionary<string, object> { ["terms"] = terms };
            var direct = await _graph.QueryAsync<TableRow>(@"
                FOR t IN Table
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', t.name, t.friendlyName, t.summary))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    RETURN { Key: t._key, Name: t.name, Friendly: t.friendlyName, Summary: t.summary, Full: t.fullName, Seen: TO_STRING(t.lastSeenAt) }", bind);
            var viaColumns = await _graph.QueryAsync<TableRow>(@"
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
            var rows = await _graph.QueryAsync<ConceptRow>(@"
                FOR o IN OntologyConcept
                    LET words = CONCAT_SEPARATOR(' ', o.keywords, o.synonyms)
                    LET txt = LOWER(CONCAT_SEPARATOR(' ', o.label, o.description, words))
                    FILTER LENGTH(FOR x IN @terms FILTER CONTAINS(txt, x) RETURN 1) > 0
                    LIMIT 200
                    RETURN { Key: o._key, Label: o.label, Description: o.description, Words: TO_STRING(words), ProductId: TO_STRING(o.productId) }",
                new Dictionary<string, object> { ["terms"] = terms });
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

        private async Task<List<EverythingHit>> FileHitsAsync(string query, List<string> terms, long companyId, long? userId)
        {
            var decision = new RouterDecision
            {
                Intent = SearchIntent.DirectSearch,
                SearchQuery = string.Join(' ', terms),
                FocusEntities = new List<string> { "Document", "Spreadsheet", "Presentation", "PDF", "Wiki" },
            };
            var docs = await ExecuteInternalSearchAsync(decision, companyId, userId);
            var hits = new List<EverythingHit>();
            foreach (var d in docs)
            {
                var (score, matched) = Score(terms, (d.Name, 7), (d.Description, 2));
                var rel = d.AdditionalPayload != null && d.AdditionalPayload.TryGetValue("relevance_score", out var r) && double.TryParse(r?.ToString(), out var v) ? v : 0;
                // a file that doesn't contain the words at all is kept only when the meaning is very close
                if (matched == 0 && rel < 0.55) continue;
                hits.Add(new EverythingHit
                {
                    Kind = (d.Type ?? "document").ToLowerInvariant(),
                    Id = d.Id,
                    Name = d.Name ?? "File",
                    Subtitle = $"{d.Type} · {d.Owner}",
                    Snippet = d.Description,
                    Route = d.Route,
                    Score = score + rel * 3,
                    Doc = d,
                });
            }
            return hits;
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
