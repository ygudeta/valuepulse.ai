using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class BoardGetLive
{
    [Fact]
    public async Task Run()
    {
        var ids = Environment.GetEnvironmentVariable("BG_IDS"); if (string.IsNullOrEmpty(ids)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var lines = new List<string>();
        foreach (var id in ids.Split(','))
        {
            try { var b = await graph.GetBoardByIdAsync($"Board/{id}"); if (b != null && Environment.GetEnvironmentVariable("BG_DUMP") is { Length: > 0 } dump) File.WriteAllText(dump, System.Text.Json.JsonSerializer.Serialize(b));
                lines.Add($"{id}: {(b == null ? "NOT FOUND" : $"{b.Name} company={b.CompanyId} owner={b.Owner?.Id} widgets={b.Widgets?.Count}")}"); }
            catch (Exception ex) { lines.Add($"{id}: ERROR {ex.Message}"); }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("BG_OUT")!, lines);
    }
}
