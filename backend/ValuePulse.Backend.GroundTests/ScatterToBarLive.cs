using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.BI;
namespace GroundTests;
/// Switches small labelled scatters (<= 12 points) on a saved board to bars; data and queries are unchanged.
public class ScatterToBarLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("SB_BOARD"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync($"Board/{id}");
        var lines = new List<string>();
        foreach (var w in board.Widgets!.OfType<WidgetChart>().Where(w => w.Type is "scatter" or "bubble"))
        {
            var view = JsonNode.Parse(JsonSerializer.Serialize(w.View))?.AsObject();
            var rows = view?["dataset"]?["source"]?.AsArray().Count ?? 0;
            if (view == null || rows > 12) continue;
            view["type"] = "bar";
            w.View = JsonSerializer.Deserialize<ChartView>(view.ToJsonString());
            w.Type = "bar";
            if (w.Config != null) w.Config.ChartType = "bar";
            lines.Add($"{w.Name}: scatter -> bar ({rows} points)");
        }
        await graph.UpdateVertexAsync("Board", board.Key ?? id, board);
        File.WriteAllLines(Environment.GetEnvironmentVariable("SB_OUT")!, lines);
    }
}
