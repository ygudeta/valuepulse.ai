using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;
/// Builds a map widget the way the editor does (dataset + Size only; no coordinates picked) and adds it to a saved board.
public class MapWidgetLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("MW_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var boardId = Environment.GetEnvironmentVariable("MW_BOARD")!;
        var semantic = Environment.GetEnvironmentVariable("MW_SEMANTIC")!;
        var size = Environment.GetEnvironmentVariable("MW_SIZE")!;
        var page = Environment.GetEnvironmentVariable("MW_PAGE");
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync($"Board/{boardId}");
        var sources = board.Sources!.Select(s => new SourceRequest { From = s["from"]?.ToString(), Entity = JsonNode.Parse(JsonSerializer.Serialize(s["entity"])) is JsonObject o ? o["id"]?.ToString() : s["entity"]?.ToString() }).ToList();
        lines.Add("sources: " + string.Join(", ", sources.Select(s => $"{s.From}:{s.Entity}")));
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "map-" + Guid.NewGuid().ToString("N")[..6];
        var defs = await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = sources });
        if (Environment.GetEnvironmentVariable("MW_LIST") == "all")
        {
            foreach (var d in defs) lines.Add($"{d.Id} | {d.Type} | {d.Name} | " + string.Join(", ", d.Dimensions.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name ?? "", "(?i)aircraft|fare|cabin")).Select(x => x.Name)));
            System.IO.File.WriteAllLines(outPath, lines); return;
        }
        if (Environment.GetEnvironmentVariable("MW_LIST") == "1")
        {
            var d0 = defs.FirstOrDefault(d => d.Id == semantic);
            lines.Add("dims: " + string.Join("; ", d0?.Dimensions.Select(x => x.Name + " = " + x.Id) ?? new List<string>())); lines.Add("measures: " + string.Join("; ", d0?.Measures.Select(x => x.Name + " = " + x.Id) ?? new List<string>()));
            System.IO.File.WriteAllLines(outPath, lines); return;
        }
        SemanticView? Sv(string? id) => string.IsNullOrEmpty(id) ? null : new SemanticView { Id = id };
        var w = await hub.CreateWidget(new WidgetGenDto
        {
            Name = Environment.GetEnvironmentVariable("MW_NAME") ?? "Map", Type = Environment.GetEnvironmentVariable("MW_TYPE") ?? "map", Semantic = semantic,
            Metrics = new Metrics { X = new[] { Sv(Environment.GetEnvironmentVariable("MW_X")) }.Where(x => x != null).ToList()!, Y = new[] { Sv(Environment.GetEnvironmentVariable("MW_Y")) }.Where(x => x != null).ToList()!, Single = new() { new SemanticView { Id = size } } },
            Instruction = Environment.GetEnvironmentVariable("MW_INSTR"),
            Display = Environment.GetEnvironmentVariable("MW_LAYER") is { } layer ? new WidgetDisplay { Map = new MapDisplay { Layer = layer } } : null,
        }, session);
        var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!;
        lines.Add($"widget: {w.Name} type={w.Type}"); lines.Add("description: " + w.Description); lines.Add("measures: " + (n["option"]?["measures"]?.ToJsonString() ?? "-"));
        lines.Add("sql: " + (n["query"]?.ToString() ?? "").Replace("\n", " "));
        lines.Add("option/view keys: " + string.Join(",", (n["option"] as JsonObject)?.Select(kv => kv.Key) ?? Array.Empty<string>()));
        lines.Add("option: " + (n["option"]?.ToJsonString() ?? "")[..Math.Min(900, n["option"]?.ToJsonString().Length ?? 0)]);
        if (Environment.GetEnvironmentVariable("MW_SAVE") == "1" && w.Type == "map")
        {
            w.Page = page;
            var onPage = board.Widgets!.Where(x => DashboardPages.PageOf(board, x) == page).ToList();
            var footer = onPage.FirstOrDefault(x => x.LayoutRole == DashboardStory.FooterRole);
            var y = footer?.Grid.Y ?? onPage.Select(x => x.Grid.Y + x.Grid.H).DefaultIfEmpty(0).Max();
            const int h = 7;
            foreach (var x in onPage.Where(x => x.Grid != null && x.Grid.Y >= y)) x.Grid.Y += h;
            w.Grid = new GridPosition { X = 0, Y = y, W = 12, H = h };
            board.Widgets!.Add(w);
            await graph.UpdateVertexAsync("Board", board.Key ?? boardId, board);
            lines.Add($"saved on page {page} at y={y}");
        }
        File.WriteAllLines(outPath, lines);
    }
}
