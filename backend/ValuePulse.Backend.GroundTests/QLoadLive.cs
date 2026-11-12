using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class QLoadLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("QL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var loader = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.DataQuality.RepositoryQualityLoader>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var q = await loader.LoadRepositoryQualityAsync("Table/***REMOVED***");
        var lines = new List<string> { $"load {sw.ElapsedMilliseconds} ms", "lastRun " + JsonSerializer.Serialize(q!.LastRun) };
        foreach (var h in q.History) lines.Add($"hist {h.At:o} {h.Status} p={h.Passed} f={h.Failed} b={h.BlockingFailed}");
        foreach (var d in q.Definitions) lines.Add($"def {d.Name}: min={d.Minimum} max={d.Maximum} mean={d.Mean} labels={d.MinLabel}..{d.MaxLabel}");
        foreach (var c in q.Checks) lines.Add($"  {c.Status,-11} [{c.Severity}] {c.Column} {c.Type} rows={c.FailingRows} · {c.Detail}");
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var dto = await graph.GetTableWithColumnsByIdAsync("Table/***REMOVED***");
        var st = dto.Columns.First(c => c.Name == "status");
        foreach (var r in await graph.GetRulesForColumnForProfileAsync(st.Id, "QualityProfileRun/264573077"))
            lines.Add($"profile-rule key={r.Key} id={r.Id} type={r.RuleDefinitionId} sev={r.Severity} json={r.ConfiguredConditionsJson}");
        foreach (var r in await graph.GetRulesForColumnAsync(st.Id))
            lines.Add($"column-rule key={r.Key} id={r.Id} type={r.RuleDefinitionId} json={r.ConfiguredConditionsJson}");
        foreach (var run in (await graph.GetProfileRunsForTableAsync("Table/***REMOVED***")).OrderByDescending(r => r.CreatedAt).Take(3))
            lines.Add($"run {run.Key} at={run.CreatedAt:o} status={run.Status} batch={run.ExecutionBatchId} passed={run.PassedCount} failed={run.FailedCount}");
        foreach (var sn in (await graph.GetSnapshotsForColumnAsync(st.Id)).OrderByDescending(x => x.ProfiledAt).Take(3))
            lines.Add($"snap at={sn.ProfiledAt:o} batch={sn.ExecutionBatchId} max={sn.MaxValue} metrics={JsonSerializer.Serialize(sn.RuleMetrics)}");
        var ing = dto.Columns.First(c => c.Name == "ingestion_timestamp");
        foreach (var sn in (await graph.GetSnapshotsForColumnAsync(ing.Id)).OrderByDescending(x => x.ProfiledAt).Take(2))
            lines.Add($"ingest snap at={sn.ProfiledAt:o} batch={sn.ExecutionBatchId} max={sn.MaxValue}");
        File.WriteAllLines(outPath, lines);
    }
}
