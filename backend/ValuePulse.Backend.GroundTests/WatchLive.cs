using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class WatchLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("WA_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var table = Environment.GetEnvironmentVariable("WA_TABLE") ?? "Table/***REMOVED***";
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var w = ActivatorUtilities.CreateInstance<ValuePulse.Backend.Services.DataQuality.QualityWatcher>(scope.ServiceProvider);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await w.WatchAsync(table);
        var lines = new List<string> { $"{sw.ElapsedMilliseconds} ms · runs={r.Runs}" };
        foreach (var x in r.Findings) lines.Add($"FIND [{x.Level}] {x.Kind} {x.Column}: {x.Title} · {x.Detail} · check={JsonSerializer.Serialize(x.Check?.Conditions)}");
        foreach (var l in r.Learned) lines.Add($"LEARN {l.Column} {JsonSerializer.Serialize(l.Conditions)} · {l.Reason}");
        File.WriteAllLines(outPath, lines);
    }
}
