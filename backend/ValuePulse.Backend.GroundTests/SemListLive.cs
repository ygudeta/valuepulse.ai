using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard.ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.BI.Input;
namespace GroundTests;
public class SemListLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var hub = ActivatorUtilities.CreateInstance<DashboardHub>(scope.ServiceProvider);
        hub.Context = new DashboardLive.CallerCtx("products:productQuery explorer:queryExecute"); hub.Groups = new DashboardLive.FakeGroups();
        var defs = await hub.GetSourceDefinitions(new BoardRequest { SessionId = "sl-" + Guid.NewGuid().ToString("N")[..6], Sources = new() { new() { From = "product", Entity = "18" } } });
        var lines = new List<string>();
        foreach (var d in defs)
        {
            lines.Add($"## {d.Id} | {d.Type} | {d.Name} | empty={d.Empty}");
            lines.Add("  dims: " + string.Join("; ", d.Dimensions.Select(x => x.Id)));
            lines.Add("  measures: " + string.Join("; ", d.Measures.Select(x => x.Id)));
        }
        File.WriteAllLines(outPath, lines);
    }
}
