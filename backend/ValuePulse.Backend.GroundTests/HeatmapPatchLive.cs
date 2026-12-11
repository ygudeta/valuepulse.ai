using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.BI;
namespace GroundTests;
/// Turns a saved weekday x hour widget into a heatmap of its first measure (data unchanged, Monday first).
public class HeatmapPatchLive
{
    static readonly string[] Days = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("HP_BOARD"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync($"Board/{id}");
        var log = new List<string>();
        foreach (var w in board.Widgets!.OfType<WidgetChart>().Where(w => (w.Name ?? "").Contains("Weekday and Hour")))
        {
            var v = JsonSerializer.Deserialize<ChartView>(JsonSerializer.Serialize(w.View))!;
            var dims = v.Dataset.Dimensions; var metric = dims.FindIndex(2, d => d.Type == "number");
            v.Type = ChartType.heatmap;
            v.Dataset = new ChartDataset
            {
                Dimensions = new() { new() { Name = dims[0].Name, DisplayName = "Weekday", Type = "ordinal" }, new() { Name = dims[1].Name, DisplayName = "Hour of day", Type = "ordinal" }, dims[metric] },
                Source = v.Dataset.Source
                    .OrderBy(r => Array.IndexOf(Days, (r[0]?.ToString() ?? "").ToLowerInvariant()[..Math.Min(3, (r[0]?.ToString() ?? "").Length)]))
                    .ThenBy(r => int.Parse(r[1]!.ToString()!))
                    .Select(r => new List<object> { r[0]!.ToString()!, int.Parse(r[1]!.ToString()!).ToString("00"), double.Parse(r[metric]!.ToString()!, System.Globalization.CultureInfo.InvariantCulture) }).ToList(),
            };
            w.View = v; w.Type = "heatmap"; if (w.Config != null) w.Config.ChartType = "heatmap";
            log.Add($"{w.Name}: -> heatmap of {dims[metric].DisplayName ?? dims[metric].Name}, {v.Dataset.Source.Count} cells");
        }
        await graph.UpdateVertexAsync("Board", board.Key ?? id, board);
        File.WriteAllLines(Environment.GetEnvironmentVariable("HP_OUT")!, log);
    }
}
