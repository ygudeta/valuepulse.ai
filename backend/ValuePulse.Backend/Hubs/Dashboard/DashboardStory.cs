using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.API.Hubs.Dashboard
{
    /// <summary>
    /// The text around the charts, written into HTML widgets the owner can edit like any other: a header on each
    /// page (what it is for, who it is for, the data period and sources, the key takeaways) and an "About these
    /// numbers" footer (what each metric means). Built only from what the run already knows (the brief, the
    /// analyst's findings, the measures' definitions, the chart data): no extra model call, nothing invented.
    /// Images appear only when the user's request links them. Every value is HTML-encoded.
    /// </summary>
    public static class DashboardStory
    {
        public const string HeaderRole = "StoryHeader";
        public const string FooterRole = "StoryFooter";

        public sealed class Inputs
        {
            public string? Title { get; set; }
            public string? Goal { get; set; }
            public string? Audience { get; set; }
            /// <summary>The user's own words (image links are taken from here).</summary>
            public string? Prompt { get; set; }
            public string? Headline { get; set; }
            public List<string> Findings { get; set; } = new();
            /// <summary>Widget title -> analyst insight.</summary>
            public Dictionary<string, string> Insights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            public List<string> Sources { get; set; } = new();
            /// <summary>Changes the analyst measured without the model ("Delay Rate: 24.1% → 83.8%"), with the widgets they concern.</summary>
            public List<(string text, List<string> widgets)> Warnings { get; set; } = new();
        }

        /// <summary>
        /// Adds a header and a footer to every page that has none yet (an owner's edited text is never replaced).
        /// Existing footers move below newly added widgets.
        /// </summary>
        public static void Apply(BoardFull board, Inputs inputs)
        {
            if (board?.Widgets == null || board.Widgets.Count == 0) return;
            var pages = board.Pages?.Count > 0 ? board.Pages.Select(p => (id: (string?)p.Id, name: p.Name)).ToList()
                                               : new List<(string? id, string name)> { (null, inputs.Title ?? board.Name ?? "") };
            var first = true;
            foreach (var (pageId, pageName) in pages)
            {
                var onPage = board.Widgets.Where(w => DashboardPages.PageOf(board, w) == pageId).ToList();
                var data = onPage.Where(w => !IsStory(w)).ToList();
                if (data.Count == 0) { first = false; continue; }

                if (!onPage.Any(w => w.LayoutRole == HeaderRole))
                {
                    var html = Header(board.Pages?.Count > 0 ? pageName : inputs.Title ?? board.Name, inputs, data, first, board.Pages?.Count > 0 ? inputs.Title ?? board.Name : null);
                    var h = Rows(html, header: true);
                    foreach (var w in onPage) if (w.Grid != null) w.Grid.Y += h;
                    board.Widgets.Add(Widget(HeaderRole, board.Pages?.Count > 0 ? pageName : "Overview", html, pageId, 0, h));
                }

                var footer = onPage.FirstOrDefault(w => w.LayoutRole == FooterRole);
                var bottom = board.Widgets.Where(w => DashboardPages.PageOf(board, w) == pageId && w != footer && w.Grid != null)
                    .Select(w => w.Grid.Y + w.Grid.H).DefaultIfEmpty(0).Max();
                if (footer?.Grid != null) footer.Grid.Y = bottom;
                else if (Footer(data, inputs) is { } about)
                    board.Widgets.Add(Widget(FooterRole, "About these numbers", about, pageId, bottom, Rows(about, header: false)));
                first = false;
            }
        }

        public static bool IsStory(WidgetCommon w) => w?.LayoutRole is HeaderRole or FooterRole;

        // ---------------------------------------------------------------- header

        internal static string Header(string? title, Inputs inputs, List<WidgetCommon> data, bool firstPage, string? boardTitle)
        {
            var sb = new StringBuilder();
            foreach (var src in ImageLinks(inputs.Prompt).Take(1))
                sb.Append($"<p><img src=\"{Attr(src)}\" alt=\"{Attr(title ?? "")}\"></p>");
            sb.Append($"<h2>{E(title)}</h2>");
            var goal = firstPage ? inputs.Goal : null;
            if (!string.IsNullOrWhiteSpace(goal)) sb.Append($"<p>{E(Sentence(goal!))}</p>");
            else if (!string.IsNullOrWhiteSpace(boardTitle)) sb.Append($"<p>Part of <strong>{E(boardTitle)}</strong>.</p>");

            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(inputs.Audience)) meta.Add($"<strong>For:</strong> {E(inputs.Audience!.Trim())}");
            if (Period(data) is { } period) meta.Add($"<strong>Data:</strong> {E(period)}");
            if (inputs.Sources.Count > 0) meta.Add($"<strong>Source:</strong> {E(string.Join(", ", inputs.Sources.Distinct()))}");
            if (meta.Count > 0) sb.Append($"<p><small>{string.Join(" &nbsp;·&nbsp; ", meta)}</small></p>");

            // takeaways: the analyst's notes on this page's charts; the board headline leads on the first page
            var takeaways = new List<string>();
            if (firstPage && !string.IsNullOrWhiteSpace(inputs.Headline)) takeaways.Add(inputs.Headline!);
            // chart notes first (they say what moved); a KPI note is named, so "78.8% vs 78.6%" says of what
            foreach (var w in data.OrderBy(w => w.Type == "kpi" ? 1 : 0))
                if (w.Name != null && inputs.Insights.TryGetValue(w.Name, out var note) && !string.IsNullOrWhiteSpace(note))
                    takeaways.Add(w.Type == "kpi" ? $"{w.Name}: {note.Trim()}" : note);
            if (takeaways.Count < 2 && firstPage) takeaways.AddRange(inputs.Findings);
            // no model notes (or too few): the measured shifts on this page's charts still say what moved
            if (takeaways.Count < 2)
                takeaways.AddRange(inputs.Warnings
                    .Where(w => firstPage || w.widgets.Any(n => data.Any(d => string.Equals(d.Name, n, StringComparison.OrdinalIgnoreCase))))
                    .Select(w => w.text));
            var picked = takeaways.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            if (picked.Count > 0)
                sb.Append("<h3>Key takeaways</h3><ul>").Append(string.Concat(picked.Select(t => $"<li>{E(t)}</li>"))).Append("</ul>");
            return sb.ToString();
        }

        /// <summary>"Jan 2024 – Jul 2026" from the time axes of the page's charts.</summary>
        internal static string? Period(List<WidgetCommon> data)
        {
            var dates = new List<DateTime>();
            foreach (var w in data)
            {
                try
                {
                    var view = JsonNode.Parse(JsonSerializer.Serialize((object)w))?["view"]?["dataset"];
                    if (view?["dimensions"]?.AsArray().FirstOrDefault()?["type"]?.ToString() != "time") continue;
                    foreach (var row in view["source"]?.AsArray() ?? new JsonArray())
                        if (DateTime.TryParse(row?[0]?.ToString(), CultureInfo.InvariantCulture,
                                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)) dates.Add(d);
                }
                catch { /* not a chart */ }
            }
            if (dates.Count == 0) return null;
            string M(DateTime d) => d.ToString("MMM yyyy", CultureInfo.InvariantCulture);
            var (min, max) = (dates.Min(), dates.Max());
            return M(min) == M(max) ? M(min) : $"{M(min)} – {M(max)}";
        }

        // ---------------------------------------------------------------- footer

        private static readonly Regex Placeholder = new(@"^(calculated measure|query column|n/?a|none|measure)\.?$", RegexOptions.IgnoreCase);
        private static readonly Regex LooksLikeSql = new(@"\b(SUM|COUNT|AVG|MIN|MAX|CASE|NULLIF|COALESCE|DISTINCT)\s*\(|\bCASE\b", RegexOptions.IgnoreCase);

        internal static string? Footer(List<WidgetCommon> data, Inputs inputs)
        {
            var rows = new List<(string name, string meaning)>();
            foreach (var m in data.SelectMany(w => w.Measures ?? new()).Where(m => m != null))
            {
                var name = (m.Label ?? m.Name ?? "").Trim();
                if (name.Length == 0 || rows.Any(r => string.Equals(r.name, name, StringComparison.OrdinalIgnoreCase))) continue;
                var desc = (m.Description ?? "").Trim();
                var expr = (m.Expression ?? "").Trim();
                string meaning;
                if (desc.Length > 0 && !Placeholder.IsMatch(desc) && !LooksLikeSql.IsMatch(desc)) meaning = E(desc);
                else if (LooksLikeSql.IsMatch(expr)) meaning = $"Calculated as <code>{E(expr)}</code>";
                // a bare column: name its source only when there is one (with several we can't tell which)
                else if (Regex.IsMatch(expr, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                    meaning = inputs.Sources.Distinct().Count() == 1
                        ? $"From the <code>{E(expr)}</code> column of {E(inputs.Sources[0])}."
                        : $"From the <code>{E(expr)}</code> column.";
                else continue;
                rows.Add((name, meaning));
                if (rows.Count == 8) break;
            }
            if (rows.Count == 0) return null;
            var sb = new StringBuilder("<h3>About these numbers</h3><table><tbody><tr><th>Metric</th><th>What it means</th></tr>");
            foreach (var (name, meaning) in rows) sb.Append($"<tr><td><strong>{E(name)}</strong></td><td>{meaning}</td></tr>");
            sb.Append("</tbody></table>");
            sb.Append("<p><small>Filters at the top narrow every chart on this page. Click a bar or slice to filter by it.</small></p>");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Image links the user gave (http/https, an image file or a known image host's URL).</summary>
        public static IEnumerable<string> ImageLinks(string? prompt) =>
            Regex.Matches(prompt ?? "", @"https?://[^\s""'<>()]+", RegexOptions.IgnoreCase)
                .Select(m => m.Value.TrimEnd('.', ',', ';', ')'))
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http")
                            && Regex.IsMatch(uri.AbsolutePath, @"\.(png|jpe?g|gif|webp|svg)$", RegexOptions.IgnoreCase))
                .Distinct();

        /// <summary>Grid rows (80px each) the text needs at full width.</summary>
        public static int Rows(string html, bool header)
        {
            // lines a block wraps to at full width (~170 characters a line at 14px)
            int Lines(string tag) => Regex.Matches(html, $"<{tag}>(.*?)</{tag}>", RegexOptions.Singleline)
                .Sum(m => Math.Max(1, (int)Math.Ceiling(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "").Length / 170.0)));
            var px = (header ? 88 : 56) + Lines("li") * 28 + Lines("p") * 24 + Regex.Matches(html, "<tr>").Count * 34
                     + Regex.Matches(html, "<img").Count * 130 + Regex.Matches(html, "<h3>").Count * 30;
            return Math.Clamp((int)Math.Ceiling(px / 80.0), 2, 8);
        }

        private static WidgetHtml Widget(string role, string name, string html, string? page, int y, int h) => new()
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            Type = "html",
            LayoutRole = role,
            Page = page,
            Grid = new GridPosition { X = 0, Y = y, W = 12, H = h },
            Option = new WidgetHtml.HtmlOption { Value = html },
        };

        private static string Sentence(string s) { s = s.Trim(); return s.Length > 0 && !".!?".Contains(s[^1]) ? s + "." : s; }

        private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        private static string Attr(string s) => WebUtility.HtmlEncode(s);
    }
}
