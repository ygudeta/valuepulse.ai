using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.BI;
namespace GroundTests;
public class PatchTextLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("PT_ID"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var board = await graph.GetBoardByIdAsync("Board/" + id);
        var n = 0;
        foreach (var w in board!.Widgets!.OfType<WidgetHtml>())
        {
            var v = w.Option?.Value ?? "";
            var nv = v.Replace(Environment.GetEnvironmentVariable("PT_FROM")!, Environment.GetEnvironmentVariable("PT_TO")!);
            if (nv == v) continue;
            w.Option!.Value = nv; n++;
        }
        foreach (var name in (Environment.GetEnvironmentVariable("PT_LOWER") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = board.Widgets!.FirstOrDefault(x => x.Name == name);
            if (w == null) continue;
            w.Display ??= new WidgetDisplay(); w.Display.Better = "lower"; n++;
        }
        await graph.UpdateVertexAsync("Board", id, board);
        File.WriteAllText(Environment.GetEnvironmentVariable("PT_OUT")!, $"patched {n}");
    }
}
