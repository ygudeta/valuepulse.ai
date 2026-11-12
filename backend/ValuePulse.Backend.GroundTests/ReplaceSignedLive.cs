using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;
/// Rebuilds the board's "Delay vs Network Average by State" map until the AI's SQL is really signed, and swaps it in.
public class ReplaceSignedLive
{
    private const string F = "mv:SghM0P17vohIZBAHFsB2hvVnlsi0NDgGUs350FQ7pr8";
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("RS_ID"); if (string.IsNullOrEmpty(id)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var session = "rs-" + Guid.NewGuid().ToString("N")[..6];
        await hub.GetSourceDefinitions(new BoardRequest { SessionId = session, Sources = new() { new() { From = "product", Entity = "18" } } });
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync("Board/" + id);
        var old = board!.Widgets!.First(w => w.Name == "Delay vs Network Average by State");
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var w = await hub.CreateWidget(new WidgetGenDto
            {
                Name = old.Name, Type = "map", Semantic = F,
                Metrics = new Metrics { X = new() { new SemanticView { Id = $"{F}|j_departure_airport|state" } }, Y = new(), Single = new() { new SemanticView { Id = $"{F}||average_delay_minutes" } } },
                Display = old.Display, Page = old.Page,
                Instruction = "Signed difference: for each departure state, AVG(delay_minutes) minus the overall AVG(delay_minutes) across all flights (computed in a CROSS JOIN subquery). Return exactly two columns: the state, and delay_vs_network = state average minus network average. Values must be negative for states better than the network. Do not return the raw average.",
            }, session);
            var n = JsonNode.Parse(JsonSerializer.Serialize((object)w))!;
            var ms = n["option"]?["measures"]?.AsArray();
            var min = ms?.FirstOrDefault()?["min"]?.GetValue<double>() ?? 0; var max = ms?.FirstOrDefault()?["max"]?.GetValue<double>() ?? 0;
            lines.Add($"attempt {attempt}: {ms?.ToJsonString()}");
            if (min < 0 && max > 0)
            {
                w.Id = old.Id; w.Grid = old.Grid; w.Page = old.Page; w.Display = old.Display; w.Name = old.Name;
                w.Description = "Each state's average departure delay minus the network average, in minutes: orange is worse than the network, blue is better.";
                var i = board.Widgets!.IndexOf(old); board.Widgets[i] = w;
                await graph.UpdateVertexAsync("Board", id, board);
                lines.Add("replaced");
                break;
            }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("RS_OUT")!, lines);
    }
}
