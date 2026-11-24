using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class AdoptLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("AD_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var dq = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        var w = ActivatorUtilities.CreateInstance<ValuePulse.Backend.Services.DataQuality.QualityWatcher>(sp);
        var t = "Table/***REMOVED***";
        string Age() { var j = JsonDocument.Parse(JsonSerializer.Serialize(dq.GetEditableChecksAsync(t).Result)).RootElement; var cs = j.GetProperty("checks").EnumerateArray().Where(c => c.GetProperty("column").GetString() == "age_years" && c.GetProperty("type").GetString() == "plausibility").ToList(); return $"{cs.Count} check(s) {string.Join(" ", cs.Select(c => c.GetProperty("conditions").GetRawText()))} total={j.GetProperty("checks").GetArrayLength()}"; }
        var lines = new List<string> { "before: " + Age() };
        var learned = (await w.WatchAsync(t)).Learned.First(l => l.Column == "age_years");
        lines.Add("adopt: " + await dq.AdoptCheckAsync(t, learned) + " → " + Age());
        learned.Conditions = new() { ["minValue"] = 0 };
        lines.Add("restore: " + await dq.AdoptCheckAsync(t, learned) + " → " + Age());
        File.WriteAllLines(outPath, lines);
    }
}
