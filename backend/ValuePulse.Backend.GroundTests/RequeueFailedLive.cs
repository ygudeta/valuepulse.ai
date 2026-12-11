using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;

namespace GroundTests;

/// <summary>Re-runs failed job steps (job ids ≥ REQ_FROM) by requeuing their Hangfire jobs. REQ_OUT.</summary>
public class RequeueFailedLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("REQ_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var from = long.Parse(Environment.GetEnvironmentVariable("REQ_FROM")!);
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var hangfire = scope.ServiceProvider.GetRequiredService<IBackgroundJobClient>();
        var log = new List<string>();
        foreach (var j in await db.JobExecutions.Where(j => j.Id >= from && j.Status == JobStatus.Failed).ToListAsync())
        {
            var ok = !string.IsNullOrWhiteSpace(j.HangfireJobId) && hangfire.Requeue(j.HangfireJobId);
            if (ok) { j.Status = JobStatus.Queued; j.Error = null; j.UpdatedAt = DateTime.UtcNow; }
            log.Add($"job {j.Id} conn {j.ConnectionId} {j.JobType}: {(ok ? "requeued" : "could not requeue")}");
        }
        await db.SaveChangesAsync();
        File.WriteAllLines(outPath, log);
    }
}
