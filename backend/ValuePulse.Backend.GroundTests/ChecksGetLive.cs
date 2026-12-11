using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ChecksGetLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CG_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var graph = sp.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var key = "***REMOVED***";
        var lines = new List<string>();
        foreach (var p in (await graph.GetActiveQualityProfilesAsync()).Where(p => p.TargetTableId == "Table/" + key))
            lines.Add($"active profile {p.Key} '{p.Name}' created={p.CreatedAt:o} cron={p.Schedule?.Cron}");
        var dq = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        lines.Add(JsonSerializer.Serialize(await dq.GetEditableChecksAsync("Table/" + key)));
        File.WriteAllLines(outPath, lines);
    }
}
