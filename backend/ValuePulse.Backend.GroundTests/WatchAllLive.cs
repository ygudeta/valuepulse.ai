using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class WatchAllLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var w = ActivatorUtilities.CreateInstance<ValuePulse.Backend.Services.DataQuality.QualityWatcher>(scope.ServiceProvider);
        var tables = (await graph.GetActiveQualityProfilesAsync()).Select(p => p.TargetTableId).Where(t => t != null).Distinct().ToList();
        var lines = new List<string> { $"{tables.Count} tables with active profiles" };
        foreach (var t in tables)
        {
            try
            {
                var r = await w.WatchAsync(t);
                var name = (await graph.GetTableByIdAsync(t))?.FullName;
                lines.Add($"## {name} runs={r.Runs} findings={r.Findings.Count} learned={r.Learned.Count}");
                foreach (var x in r.Findings) lines.Add($"   [{x.Level}] {x.Kind} {x.Column}: {x.Title} · {x.Detail}{(x.Check != null ? " → " + x.Check.Type + " " + JsonSerializer.Serialize(x.Check.Conditions) : "")}");
            }
            catch (Exception e) { lines.Add($"## {t} ERROR {e.Message}"); }
        }
        File.WriteAllLines(outPath, lines);
    }
}
