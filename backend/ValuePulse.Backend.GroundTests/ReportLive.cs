using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ReportLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RP_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var table = Environment.GetEnvironmentVariable("RP_TABLE") ?? "Table/***REMOVED***";
        var runs = int.Parse(Environment.GetEnvironmentVariable("RP_RUNS") ?? "1");
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var acc = sp.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = sp, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var job = sp.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
        var graph = sp.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var byName = Environment.GetEnvironmentVariable("RP_FULLNAME");
        if (byName != null)
            foreach (var p in await graph.GetActiveQualityProfilesAsync())
                if ((await graph.GetTableByIdAsync(p.TargetTableId))?.FullName == byName) { table = p.TargetTableId; break; }
        var def = (await graph.GetActiveQualityProfilesAsync()).Where(p => p.TargetTableId == table).OrderByDescending(p => p.CreatedAt).First();
        var lines = new List<string> { $"definition {def.Key} '{def.Name}'" };
        for (int i = 0; i < runs; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await job.RunChecksAsync(def.Id, table);
            lines.Add($"run {i + 1}: {sw.ElapsedMilliseconds} ms");
        }
        var reports = await graph.GetQualityReportsAsync(def.Key, 5);
        lines.Add($"reports found: {reports.Count}");
        var r = reports.First();
        lines.Add($"report {r.Key} at {r.CreatedAt:o} status={r.Status} rows={r.Volume.Rows} prev={r.Volume.PreviousRows} freshness={r.Freshness?.Column} {r.Freshness?.Newest:o} age={r.Freshness?.AgeHours}h schemaChanges={r.SchemaChanges.Count}");
        lines.Add($"BOTTOM LINE [{r.BottomLine.Verdict}/{r.BottomLine.Source}] {r.BottomLine.Text}");
        foreach (var x in r.BottomLine.Findings) lines.Add($"  finding [{x.Level}] {x.Title} · {x.Detail}");
        lines.Add($"checks pass={r.Checks.Passed} fail={r.Checks.Failed} results={r.Checks.Results.Count}");
        foreach (var c in r.Columns) lines.Add($"  col {c.Name} [{c.Kind}{(c.Unit != null ? "/" + c.Unit : "")}] blank={c.BlankPct}% distinct={c.Distinct} values={(c.Values == null ? "-" : string.Join(", ", c.Values.Take(4).Select(v => $"{v.Value} {v.Pct}%")))} q={(c.Quantiles == null ? "-" : string.Join("/", c.Quantiles))} hist={(c.HistogramCounts == null ? "-" : string.Join(",", c.HistogramCounts))}");
        foreach (var dr in r.Drift) lines.Add($"  drift [{dr.Level}] {dr.Kind} {dr.Against}: {dr.Text}");
        File.WriteAllLines(outPath, lines);
    }
}
