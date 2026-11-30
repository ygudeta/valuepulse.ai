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
                    sb.Append($"<span data-result-title><b>{E(h.Name)}</b>{(h.Badge != null ? $"<em data-result-badge=\"{E(h.Badge.ToLowerInvariant())}\">{E(h.Badge)}</em>" : "")}</span>");
                    if (!string.IsNullOrWhiteSpace(h.Subtitle)) sb.Append($"<small data-result-meta>{E(h.Subtitle)}</small>");
                    if (!string.IsNullOrWhiteSpace(h.Snippet)) sb.Append($"<span data-result-snippet>{SearchResultsHydrator.Snippet(h.Snippet, terms, 200)}</span>");
                    if (h.Matches.Count > 0)
                    {
                        var label = h.Kind == "dashboard" ? "Widgets" : "Columns";
                        sb.Append($"<span data-result-matches><small>{label}</small>");
                        foreach (var m in h.Matches) sb.Append($"<code>{SearchResultsHydrator.Snippet(m, terms, 60)}</code>");
                        sb.Append("</span>");
                    }
                    sb.Append("</span></a></li>");
                }
                sb.Append("</ul></section>");
            }
            return sb.Append("</div>").ToString();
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
