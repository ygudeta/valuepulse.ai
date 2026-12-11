using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class IssueLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("IS_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var acc = sp.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = sp, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var dq = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        var job = sp.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
        var loader = sp.GetRequiredService<ValuePulse.Backend.Services.DataQuality.RepositoryQualityLoader>();
        var graph = sp.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var t = "Table/***REMOVED***";
        var lines = new List<string>();
        var pid = "QualityProfileRun/264573077";
        var ageCheck = new ValuePulse.Backend.Services.DataQuality.SuggestedCheck { Column = "age_years", ColumnId = "", Type = "plausibility", Severity = "warning", Conditions = new() { ["minValue"] = 0, ["maxValue"] = 25 } };
        var dto = await graph.GetTableWithColumnsByIdAsync(t);
        ageCheck.ColumnId = dto.Columns.First(c => c.Name == "age_years").Key;
        string Show(ValuePulse.Backend.Models.API.Repository.DataQuality.RepositoryQuality q)
        {
            var c = q.Checks.First(x => x.Column == "age_years" && x.Type == "plausibility");
            return $"verdict: passed={q.LastRun!.Passed} failed={q.LastRun.Failed} accepted={q.LastRun.Accepted} · age check {c.Status} issue={(c.Issue == null ? "none" : $"{c.Issue.Status} owner={c.Issue.OwnerName} until={c.Issue.AcceptedUntil:yyyy-MM-dd} reason={c.Issue.AcceptReason}")}";
        }
        // 1. make it fail and run
        await dq.AdoptCheckAsync(t, ageCheck);
        await job.RunChecksAsync(pid, t);
        var q1 = (await loader.LoadRepositoryQualityAsync(t))!;
        lines.Add("1 failing run → " + Show(q1));
        var rule = q1.Checks.First(x => x.Column == "age_years" && x.Type == "plausibility");
        // 2. assign + my issues
        lines.Add("2 assign → " + (await dq.ActOnIssueAsync(t, rule.RuleId, "assign", 2, null, null)).ok);
        var mine = await dq.MyIssuesAsync();
        lines.Add("  my issues: " + JsonSerializer.Serialize(mine.Take(3)));
        // 3. accept, run again
        lines.Add("3 accept → " + (await dq.ActOnIssueAsync(t, rule.RuleId, "accept", null, "Aircraft up to 30 years are in service", 30)).ok);
        await job.RunChecksAsync(pid, t);
        var runs = (await graph.GetProfileRunsForTableAsync(t)).Where(r => r.Status == "completed").OrderByDescending(r => r.CreatedAt).First();
        lines.Add($"  run after accept: failed={runs.FailedCount} accepted={runs.AcceptedCount} → " + Show((await loader.LoadRepositoryQualityAsync(t))!));
        // 4. reopen
        lines.Add("4 reopen → " + (await dq.ActOnIssueAsync(t, rule.RuleId, "reopen", null, null, null)).ok + " · " + Show((await loader.LoadRepositoryQualityAsync(t))!));
        // restore: the check back to ≥ 0, a clean run (resolves the issue)
        ageCheck.Conditions = new() { ["minValue"] = 0 };
        await dq.AdoptCheckAsync(t, ageCheck);
        await job.RunChecksAsync(pid, t);
        lines.Add("restored → " + Show((await loader.LoadRepositoryQualityAsync(t))!) + $" · my issues now {(await dq.MyIssuesAsync()).Count}");
        File.WriteAllLines(outPath, lines);
    }
}
