using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class OntDumpLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("ONT_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var o = await graph.GetOntologyByProductIdAsync("18");
        File.WriteAllText(outPath, JsonSerializer.Serialize(o?.Content));
    }
}
