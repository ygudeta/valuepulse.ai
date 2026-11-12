using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ValuePulse.Backend.Models.API.BI;

namespace ValuePulse.Backend.API.Hubs.Dashboard
{
    /// <summary>
    /// Pages (tabs) of a dashboard. The planner names a page per widget for a multi-area brief ("Flight Operations",
    /// "Crew & Disruptions"); this turns those names into the board's page list and each widget's page id.
    /// Convention shared with the client: a widget without a page belongs to the first page.
    /// </summary>
    public static class DashboardPages
    {
        public const string FirstPageName = "Overview";

        /// <summary>
        /// Puts the new widgets on pages. A new board with one area stays a single page (no tabs). Widgets the
        /// planner didn't name go on the page the user is looking at. When a single-page board gets its first named
        /// page, the widgets already on it keep a first page, "Overview".
        /// </summary>
        public static void Assign(
            BoardFull board,
            IList<WidgetCommon> newWidgets,
            IReadOnlyDictionary<string, string> pageByTitle,
            string? activePage)
        {
            if (newWidgets == null || newWidgets.Count == 0) return;
            board.Pages ??= new List<BoardPage>();
            var named = newWidgets.Select(w => (widget: w, name: Lookup(pageByTitle, w.Name))).ToList();
            var distinct = named.Where(x => x.name != null).Select(x => x.name!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var hasExisting = board.Widgets?.Any(w => !newWidgets.Contains(w)) == true;

            if (board.Pages.Count == 0 && (hasExisting ? distinct.Count == 0 : distinct.Count < 2))
            {
                foreach (var w in newWidgets) w.Page = null;
                return;
            }

            if (board.Pages.Count == 0 && hasExisting)
                board.Pages.Add(new BoardPage { Id = UniqueId(board, "overview"), Name = FirstPageName });

            var fallback = board.Pages.Any(p => p.Id == activePage) ? activePage : board.Pages.FirstOrDefault()?.Id;
            foreach (var (widget, name) in named)
            {
                if (name == null)
                {
                    widget.Page = fallback;
                    continue;
                }
                var page = board.Pages.FirstOrDefault(p => string.Equals(p.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
                if (page == null)
                    board.Pages.Add(page = new BoardPage { Id = UniqueId(board, Slug(name)), Name = name });
                widget.Page = page.Id;
            }
            // unnamed widgets on a brand-new multi-page board: the first page
            foreach (var w in newWidgets.Where(w => w.Page == null)) w.Page = board.Pages[0].Id;
        }

        /// <summary>The page a widget is on (its own, else the first page; null for a single-page board).</summary>
        public static string? PageOf(BoardFull board, WidgetCommon widget) =>
            board.Pages?.Count > 0
                ? (board.Pages.Any(p => p.Id == widget.Page) ? widget.Page : board.Pages[0].Id)
                : null;

        /// <summary>A filter's page (planner name or id) as a page id on this board; null = all pages.</summary>
        public static string? ResolveFilterPage(BoardFull board, string? page)
        {
            if (string.IsNullOrWhiteSpace(page) || !(board.Pages?.Count > 1)) return null;
            var p = page.Trim();
            return board.Pages.FirstOrDefault(x => x.Id == p)?.Id
                   ?? board.Pages.FirstOrDefault(x => string.Equals(x.Name?.Trim(), p, StringComparison.OrdinalIgnoreCase))?.Id;
        }

        /// <summary>
        /// Filter id -> page id for the board's page filters (filters on every page are left out). Reads the stored
        /// UI filter objects, whatever their runtime type.
        /// </summary>
        public static Dictionary<string, string> FilterPages(BoardFull board) =>
            ReadFilters(board).Where(f => !string.IsNullOrWhiteSpace(f.page))
                .GroupBy(f => f.id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().page!, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The client's filter list replaces the session's (scope changed or a filter removed in the builder); the
        /// filter definitions follow it, so removed filters stay removed and keep their page.
        /// </summary>
        public static void ApplyClientFilters(BoardFull board, List<object> filters)
        {
            board.Filters = filters;
            var read = ReadFilters(board).GroupBy(f => f.id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().page, StringComparer.OrdinalIgnoreCase);
            board.GlobalFilterCandidates = board.GlobalFilterCandidates?
                .Where(c => c?.Id != null && read.ContainsKey(c.Id))
                .Select(c => { c.Page = read[c.Id]; return c; })
                .ToList();
        }

        private static List<(string id, string? page)> ReadFilters(BoardFull board)
        {
            var list = new List<(string id, string? page)>();
            foreach (var f in board.Filters ?? new List<object>())
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(f is string s ? s : System.Text.Json.JsonSerializer.Serialize(f));
                    var root = doc.RootElement;
                    if (root.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                    string? Read(string name) =>
                        root.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is var prop
                        && prop.Value.ValueKind == System.Text.Json.JsonValueKind.String ? prop.Value.GetString() : null;
                    var id = Read("id");
                    if (!string.IsNullOrWhiteSpace(id)) list.Add((id, string.IsNullOrWhiteSpace(Read("page")) ? null : Read("page")));
                }
                catch { /* not a filter object */ }
            }
            return list;
        }

        /// <summary>The filter values that apply to a widget: all-pages filters, plus its own page's filters.</summary>
        public static Dictionary<string, List<string>> ScopeFilters(
            BoardFull board, WidgetCommon widget, Dictionary<string, List<string>> active, Dictionary<string, string> filterPages)
        {
            if (active == null || filterPages.Count == 0) return active ?? new();
            var page = PageOf(board, widget);
            return active
                .Where(kv => !filterPages.TryGetValue(kv.Key, out var fp) || fp == page)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        }

        private static string? Lookup(IReadOnlyDictionary<string, string> pageByTitle, string? title)
        {
            if (pageByTitle == null || pageByTitle.Count == 0 || string.IsNullOrWhiteSpace(title)) return null;
            if (pageByTitle.TryGetValue(title, out var page)) return Clean(page);
            var key = Normalize(title);
            var hit = pageByTitle.FirstOrDefault(kv => Normalize(kv.Key) == key);
            return hit.Key == null ? null : Clean(hit.Value);
        }

        private static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

        private static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

        private static string Slug(string name)
        {
            var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return string.IsNullOrEmpty(slug) ? "page" : slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
        }

        private static string UniqueId(BoardFull board, string baseId)
        {
            var id = baseId;
            for (var n = 2; board.Pages!.Any(p => p.Id == id); n++) id = $"{baseId}-{n}";
            return id;
        }
    }
}
