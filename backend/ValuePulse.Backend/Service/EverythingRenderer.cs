using System.Net;
using System.Text;
using ValuePulse.Backend.Connectors.VectorDB;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>Enterprise search results as one grouped HTML block: an overview of what was found, then a section per kind.</summary>
    public static class EverythingRenderer
    {
        private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

        public static string Render(EverythingResults r)
        {
            var terms = string.IsNullOrWhiteSpace(r.Display) ? string.Join(" ", r.Terms) : r.Display;
            var sb = new StringBuilder("<div data-search-results>");
            sb.Append($"<div data-search-overview><span>{r.Total} results for <b>{E(terms)}</b>{(r.CorrectedFrom != null ? $" <small data-search-corrected>(you typed {E(r.CorrectedFrom)})</small>" : "")}</span>");
            foreach (var g in r.Groups)
                sb.Append($"<a href=\"#\" data-jump=\"{g.Key}\">{E(g.Title)} <b>{g.Hits.Count}</b></a>");
            sb.Append("</div>");
            foreach (var g in r.Groups)
            {
                sb.Append($"<section data-search-group=\"{g.Key}\"><h4 data-search-heading>{E(g.Title)} <span>{g.Hits.Count}</span></h4><ul data-result-cards data-group=\"{g.Key}\">");
                foreach (var h in g.Hits)
                {
                    var kind = h.Kind == "product" && h.Badge == "360" ? "product360" : h.Kind;
                    sb.Append($"<li data-kind=\"{E(kind)}\"><a href=\"{E(h.Route ?? "#")}\" data-open=\"{E(h.Open)}\" data-id=\"{E(h.Id)}\" data-name=\"{E(h.Name)}\"{(h.Tab != null ? $" data-tab=\"{E(h.Tab)}\"" : "")}>");
                    sb.Append("<span data-result-icon></span><span data-result-body>");
                    sb.Append($"<span data-result-title><b>{E(h.Name)}</b>{(h.Badge != null ? $"<em data-result-badge=\"{E(h.Badge.ToLowerInvariant())}\">{E(h.Badge)}</em>" : "")}"
                        + (h.Trust?.Certified == true ? "<em data-result-badge=\"certified\">Certified</em>" : "")
                        + (h.Trust?.Deprecated != null ? "<em data-result-badge=\"deprecated\">Deprecated</em>" : "") + "</span>");
                    if (!string.IsNullOrWhiteSpace(h.Subtitle)) sb.Append($"<small data-result-meta>{E(h.Subtitle)}</small>");
                    if (h.Trust is { } t)
                    {
                        sb.Append($"<small data-result-usage title=\"Last {Services.Catalog.CatalogTrustService.Days} days\">{t.Usage.Queries} queries · {t.Usage.Boards} boards · {t.Usage.People} people</small>");
                        if (t.Deprecated is { } d)
                            sb.Append($"<span data-result-deprecation>Deprecated {d.At:d MMM yyyy}: {E(d.Reason)}{(d.RetireOn is { } ro ? $" · retire by {ro:d MMM yyyy}" : "")}</span>");
                    }
                    if (!string.IsNullOrWhiteSpace(h.Snippet)) sb.Append($"<span data-result-snippet>{SearchResultsHydrator.Snippet(h.Snippet, terms, 200)}</span>");
                    if (h.Matches.Count > 0)
                    {
                        var label = h.Kind == "dashboard" ? "Widgets" : "Columns";
                        sb.Append($"<span data-result-matches><small>{label}</small>");
                        foreach (var m in h.Matches) sb.Append($"<code>{SearchResultsHydrator.Snippet(m, terms, 60)}</code>");
                        sb.Append("</span>");
                    }
                    sb.Append("</span></a>");
                    // "Use this instead" sits next to the card, not inside it (a link cannot hold a link)
                    if (h.Trust?.Deprecated is { ReplacementId: { } rid } dep)
                        sb.Append($"<a data-use-instead {UseInsteadLink(rid, dep.ReplacementName)}>Use this instead: {E(dep.ReplacementName ?? "replacement")}</a>");
                    sb.Append("</li>");
                }
                sb.Append("</ul></section>");
            }
            return sb.Append("</div>").ToString();
        }

        /// <summary>
        /// The replacement link's attributes, the way every in-app link of a rendered answer is made: data-open / data-id /
        /// data-name / data-tab, which the answer list's click handler opens inside the app (the product dialog, as a
        /// search hit does); the href is the app route (no prefix) for a new tab.
        /// </summary>
        public static string UseInsteadLink(string id, string? name) =>
            $"href=\"/products/{E(id)}\" data-open=\"product\" data-id=\"{E(id)}\" data-name=\"{E(name ?? "")}\" data-tab=\"details\"";

        /// <summary>The deprecated assets a question names (the whole name, or every word of it, is in the question).</summary>
        public static List<EverythingHit> DeprecatedNamed(EverythingResults r, string query)
        {
            static IEnumerable<string> Bits(string s) => System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), @"[a-z0-9][a-z0-9_\-]*").Select(m => m.Value);
            var asked = Bits(query).ToHashSet();
            return r.Groups.SelectMany(g => g.Hits)
                .Where(h => h.Kind is "product" or "table" && h.Trust?.Deprecated != null && !string.IsNullOrWhiteSpace(h.Name)
                            && (query.Contains(h.Name, StringComparison.OrdinalIgnoreCase)
                                || (Bits(h.Name).Where(w => w.Length >= 3).ToList() is { Count: > 0 } words && words.All(asked.Contains))))
                .DistinctBy(h => (h.Kind, h.Id)).ToList();
        }

        /// <summary>The warning shown at the top of an answer about a deprecated asset: reason, dates and the replacement as a link.</summary>
        public static string DeprecationWarning(IReadOnlyList<EverythingHit> hits)
        {
            var sb = new StringBuilder();
            foreach (var h in hits)
            {
                var d = h.Trust!.Deprecated!;
                sb.Append($"<div data-deprecation-warning role=\"alert\"><b>{E(h.Name)} is deprecated</b> (since {d.At:d MMM yyyy}). Reason: {E(d.Reason)}.");
                if (d.RetireOn is { } ro) sb.Append($" It is meant to be retired by {ro:d MMM yyyy}.");
                if (d.ReplacementId != null) sb.Append($" Use this instead: <a data-use-instead {UseInsteadLink(d.ReplacementId, d.ReplacementName)}>{E(d.ReplacementName ?? "the replacement")}</a>.");
                sb.Append("</div>");
            }
            return sb.ToString();
        }

        /// <summary>The same facts as plain text, for the written answer to carry and to suggest the replacement.</summary>
        public static string DeprecationNote(IReadOnlyList<EverythingHit> hits) =>
            string.Join("\n", hits.Select(h =>
            {
                var d = h.Trust!.Deprecated!;
                return $"{h.Name} is DEPRECATED since {d.At:d MMM yyyy}: {d.Reason}." + (d.RetireOn is { } ro ? $" Retire by {ro:d MMM yyyy}." : "")
                    + (d.ReplacementName != null ? $" Tell the person plainly that it is deprecated, give the reason, and suggest {d.ReplacementName} instead." : " Tell the person plainly that it is deprecated and give the reason.");
            }));

        /// <summary>
        /// The compact sources under an answer written from documents: only the documents the answer used (cited by name,
        /// or all that were read when none is named), as linked cards — not the full "N results for …" block.
        /// Shape: &lt;div data-search-results data-answer-sources&gt;&lt;section data-search-group="sources"&gt;&lt;h4 data-search-heading&gt;Sources
        /// &lt;span&gt;N&lt;/span&gt;&lt;/h4&gt;&lt;ul data-result-cards data-group="sources"&gt;&lt;li data-kind="wiki|document|…"&gt;&lt;a href=route
        /// data-open="route" data-source-ref="1"&gt;… title, kind …&lt;/a&gt;&lt;/li&gt;…
        /// </summary>
        public static string RenderSources(IReadOnlyList<KnowledgeDoc> docs, string? answer)
        {
            var used = Cited(docs, answer);
            if (used.Count == 0) return "";
            var sb = new StringBuilder("<div data-search-results data-answer-sources>");
            sb.Append($"<section data-search-group=\"sources\"><h4 data-search-heading>Sources <span>{used.Count}</span></h4><ul data-result-cards data-group=\"sources\">");
            var n = 0;
            foreach (var d in used)
            {
                sb.Append($"<li data-kind=\"{E(d.HitKind ?? "document")}\"><a href=\"{E(d.Route ?? "#")}\" data-open=\"route\" data-source-ref=\"{++n}\" data-name=\"{E(d.Title)}\">");
                sb.Append("<span data-result-icon></span><span data-result-body>");
                sb.Append($"<span data-result-title><b>{E(d.Title)}</b>{(d.Verified ? "<em data-result-badge=\"verified\">Verified</em>" : "")}</span>");
                sb.Append($"<small data-result-meta>{E(d.Kind)}</small>");
                sb.Append("</span></a></li>");
            }
            return sb.Append("</ul></section></div>").ToString();
        }

        /// <summary>The documents the answer names (by title); all of them when it names none.</summary>
        public static List<KnowledgeDoc> Cited(IReadOnlyList<KnowledgeDoc> docs, string? answer)
        {
            var text = answer ?? "";
            static string Bare(string t) => System.Text.RegularExpressions.Regex.Replace(t, @"\.(docx?|xlsx?|pptx?|pdf|md|txt)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var named = docs.Where(d => !string.IsNullOrWhiteSpace(d.Title)
                                        && (text.Contains(d.Title, StringComparison.OrdinalIgnoreCase) || text.Contains(Bare(d.Title), StringComparison.OrdinalIgnoreCase)
                                            || (!string.IsNullOrEmpty(d.Route) && text.Contains(d.Route!, StringComparison.OrdinalIgnoreCase)))).ToList();
            return (named.Count > 0 ? named : docs.ToList()).DistinctBy(d => d.Route ?? d.Title).ToList();
        }

        /// <summary>the top hits of each kind, as documents the summarizer can read</summary>
        public static List<UniversalSearchDocument> ForSummary(EverythingResults r) =>
            r.Groups.SelectMany(g => g.Hits.Take(5).Select(h => new UniversalSearchDocument
            {
                Type = g.Title,
                Name = h.Name,
                Description = string.Join(" · ", new[] { h.Subtitle, h.Snippet, h.Matches.Count > 0 ? "matching: " + string.Join(", ", h.Matches) : null }.Where(x => !string.IsNullOrWhiteSpace(x))),
                Owner = "",
                Route = h.Route,
                AdditionalPayload = new Dictionary<string, object>(),
            })).ToList();
    }
}
