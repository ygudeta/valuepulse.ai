using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.API.BI;
namespace GroundTests;
/// Deterministic polish of a saved board (no model): page headers get the analyst's measured shifts as takeaways,
/// story widgets fit their content, money KPIs read as currency, captions stop naming the old chart type.
public class BoardPolishLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("BP_BOARD"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync($"Board/{id}");
        var log = new List<string>();
        var analysis = JsonNode.Parse(JsonSerializer.Serialize(board.Analysis ?? new object()));
        var warnings = (analysis?["Warnings"] ?? analysis?["warnings"])?.AsArray()
            .Select(w => (title: (w?["Title"] ?? w?["title"])?.ToString() ?? "", detail: (w?["Detail"] ?? w?["detail"])?.ToString() ?? "",
                          widgets: ((w?["Widgets"] ?? w?["widgets"])?.AsArray().Select(x => x!.ToString()).ToList()) ?? new List<string>()))
            .ToList() ?? new();

        foreach (var header in board.Widgets!.OfType<WidgetHtml>().Where(w => w.LayoutRole == DashboardStory.HeaderRole))
        {
            var html = header.Option?.Value ?? "";
            if (html.Contains("<h3>Key takeaways</h3>")) continue;
            var page = DashboardPages.PageOf(board, header);
            var onPage = board.Widgets!.Where(w => DashboardPages.PageOf(board, w) == page && !DashboardStory.IsStory(w)).Select(w => w.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var first = page == board.Pages?.FirstOrDefault()?.Id;
            var picked = warnings.Where(w => first || w.widgets.Any(onPage.Contains)).Select(w => $"{w.title}: {w.detail}").Distinct().Take(3).ToList();
            if (picked.Count == 0) continue;
            header.Option!.Value = html + "<h3>Key takeaways</h3><ul>" + string.Concat(picked.Select(t => $"<li>{WebUtility.HtmlEncode(t)}</li>")) + "</ul>";
            log.Add($"{page}: +{picked.Count} takeaways");
        }
        foreach (var story in board.Widgets!.OfType<WidgetHtml>().Where(DashboardStory.IsStory).ToList())
        {
            var h = DashboardStory.Rows(story.Option?.Value ?? "", story.LayoutRole == DashboardStory.HeaderRole);
            var delta = h - story.Grid.H; if (delta == 0) continue;
            var page = DashboardPages.PageOf(board, story);
            foreach (var w in board.Widgets!.Where(w => w != story && DashboardPages.PageOf(board, w) == page && w.Grid != null && w.Grid.Y >= story.Grid.Y + story.Grid.H)) w.Grid.Y += delta;
            log.Add($"{page} {story.LayoutRole}: h {story.Grid.H} -> {h}"); story.Grid.H = h;
        }
        foreach (var k in board.Widgets!.OfType<WidgetKpi>())
            if (k.Option != null && Regex.IsMatch(k.Name ?? "", "spend|cost|revenue", RegexOptions.IgnoreCase) && k.Option.Format != "currency")
            { log.Add($"{k.Name}: format {k.Option.Format} -> currency"); k.Option.Format = "currency"; }
        foreach (var w in board.Widgets!.Where(w => w.Type is "bar" && !string.IsNullOrWhiteSpace(w.Insight)))
        {
            var cleaned = string.Join(" ", Regex.Split(w.Insight!, @"(?<=[.!?])\s+").Where(sn => !Regex.IsMatch(sn, @"\b(treemap|pie|scatter|tile|slice|bubble)s?\b", RegexOptions.IgnoreCase)));
            if (cleaned != w.Insight) { log.Add($"{w.Name}: caption '{w.Insight}' -> '{cleaned}'"); w.Insight = cleaned; }
        }
        await graph.UpdateVertexAsync("Board", board.Key ?? id, board);
        File.WriteAllLines(Environment.GetEnvironmentVariable("BP_OUT")!, log);
    }
}
