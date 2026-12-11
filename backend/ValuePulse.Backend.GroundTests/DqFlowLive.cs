using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class DqFlowLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("DF_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var save = Environment.GetEnvironmentVariable("DF_SAVE") == "1";
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var acc = sp.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = sp, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var ctl = ActivatorUtilities.CreateInstance<ValuePulse.Backend.API.Controllers.RepositoryController>(sp);
        ctl.ControllerContext = new ControllerContext { HttpContext = acc?.HttpContext ?? new DefaultHttpContext { RequestServices = sp } };
        var key = "***REMOVED***";
        var lines = new List<string>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Log(string x) { File.AppendAllText(outPath + ".log", $"{sw.Elapsed.TotalSeconds:0.0}s {x}" + Environment.NewLine); }
        File.WriteAllText(outPath + ".log", "");
        var sug = (List<ValuePulse.Backend.Services.DataQuality.SuggestedCheck>)((ObjectResult)await ctl.SuggestChecks(key)).Value!;
        lines.Add($"suggested {sug.Count}:");
        foreach (var s in sug) lines.Add($"  [{s.Severity}] {s.Column} {s.Type} {JsonSerializer.Serialize(s.Conditions)} · {s.Reason}");
        var test = (ObjectResult)await ctl.TestChecks(key, new() { Checks = sug.Select(s => new ValuePulse.Backend.API.Controllers.RepositoryController.TestCheck { Column = s.Column, Type = s.Type, Conditions = s.Conditions, Severity = s.Severity }).ToList() });
        lines.Add($"test {test.StatusCode ?? 200}: {JsonSerializer.Serialize(test.Value)}");
        if (save)
        {
            var dq = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
            var payload = new global::QualityProfileCreatePayload
            {
                Name = "aircraft quality checks", Note = "",
                Schedule = new() { Cron = "@daily", Mode = "simple", Timezone = "America/New_York" },
                Checks = sug.GroupBy(s => s.ColumnId).Select(g => new global::ProfileCheckPayload { Id = g.Key, Rules = g.Select(s => new global::ProfileRulePayload { Id = s.Type, Severity = s.Severity, Conditions = s.Conditions.Select(kv => new global::ProfileConditionPayload { Id = kv.Key, Value = kv.Value! }).ToList() }).ToList() }).ToList()
            };
            var graphS = sp.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var existing = (await graphS.GetActiveQualityProfilesAsync()).FirstOrDefault(p => p.TargetTableId == "Table/" + key && p.Name == "aircraft quality checks");
            Log("existing profile: " + existing?.Id);
            var pid = existing?.Id ?? await dq.CreateQualityProfileAsync("Table/" + key, payload);
            Log("profile " + pid);
            lines.Add("profile " + pid);
            var job = sp.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
            Log("run start");
            await job.RunChecksAsync(pid, "Table/" + key);
            Log("run done");
            var loader = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.RepositoryQualityLoader>();
            var q = await loader.LoadRepositoryQualityAsync("Table/" + key);
            Log("loaded");
            lines.Add("lastRun " + JsonSerializer.Serialize(q!.LastRun));
            foreach (var c in q.Checks) lines.Add($"  {c.Status,-11} [{c.Severity}] {c.Column} {c.Type} rows={c.FailingRows} · {c.Detail}");
            lines.Add("definitions: " + string.Join(", ", q.Definitions.Take(5).Select(d => $"{d.Name}:{d.Type} min={d.Minimum} max={d.Maximum}")));
        }
        File.WriteAllLines(outPath, lines);
    }
}
