using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Helper;

namespace GroundTests;

/// <summary>
/// Cancels the stuck AI enrichment jobs of connections 2–5 (deletes them from Hangfire) and queues a fresh table
/// pipeline for every table, under a new parent job per connection. RQ_OUT.
/// </summary>
public class RequeueLocalPipelinesLive
{
    private sealed record T(string key, string name);

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RQ_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var hangfire = sp.GetRequiredService<IBackgroundJobClient>();
        var graph = sp.GetRequiredService<ArangoGraphService>();
        var scheduler = sp.GetRequiredService<ITableJobScheduler>();
        var log = new List<string>();
        var dialects = new Dictionary<long, string> { [2] = "postgresql", [3] = "mysql", [4] = "mssql", [5] = "oracle" };

        var stuck = await db.JobExecutions.Where(j => j.ConnectionId != null && dialects.Keys.Contains(j.ConnectionId.Value)
            && j.JobType != JobType.MetadataExtraction && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running)).ToListAsync();
        foreach (var j in stuck)
        {
            if (!string.IsNullOrWhiteSpace(j.HangfireJobId)) { try { hangfire.Delete(j.HangfireJobId); } catch { } }
            j.Status = JobStatus.Failed;
            j.Error = "Cancelled: re-run after local-model queueing fix.";
            j.FinishedAt = DateTime.UtcNow; j.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        log.Add($"cancelled {stuck.Count} stuck jobs");

        foreach (var (conn, dialect) in dialects)
        {
            var tables = await graph.QueryAsync<T>(@"
                FOR d IN Database FILTER (d.connectionId || d.ConnectionId) == @conn
                FOR s IN 1..1 OUTBOUND d HasSchema
                FOR t IN 1..1 OUTBOUND s HasTable FILTER t.removedAt == null
                RETURN { key: t._key, name: t.name || t.Name }", new Dictionary<string, object> { { "conn", conn.ToString() } });
            var parent = new JobExecution
            {
                JobName = $"AI enrichment re-run (local gpt-oss:20b) – connection {conn}",
                ConnectionId = conn, CompanyId = 2, JobType = JobType.MetadataExtraction, Status = JobStatus.Succeeded,
                HangfireJobId = "manual", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, StartedAt = DateTime.UtcNow, FinishedAt = DateTime.UtcNow,
            };
            db.JobExecutions.Add(parent);
            await db.SaveChangesAsync();
            foreach (var t in tables) await scheduler.EnqueueTablePipeline(parent.Id, "Table/" + t.key, t.key, conn, dialect);
            log.Add($"conn {conn} ({dialect}): queued pipelines for {tables.Count} tables under job {parent.Id}");
        }
        File.WriteAllLines(outPath, log);
    }
}
