using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Enum;

namespace GroundTests;

/// <summary>Aborts the local-model enrichment of connections 2–5 and deletes the connections (as the Delete endpoint does). DEL_OUT.</summary>
public class DeleteLocalConnectionsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("DEL_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var hangfire = sp.GetRequiredService<IBackgroundJobClient>();
        var recurring = sp.GetRequiredService<IRecurringJobManager>();
        var ids = (Environment.GetEnvironmentVariable("DEL_IDS") ?? "2,3,4,5").Split(",").Select(long.Parse).ToArray();
        var log = new List<string>();

        var open = await db.JobExecutions.Where(j => j.ConnectionId != null && ids.Contains(j.ConnectionId.Value)
            && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running)).ToListAsync();
        foreach (var j in open)
        {
            if (!string.IsNullOrWhiteSpace(j.HangfireJobId) && j.HangfireJobId != "manual") { try { hangfire.Delete(j.HangfireJobId); } catch { } }
            j.Status = JobStatus.Failed; j.Error = "Aborted by user: connection deleted.";
            j.FinishedAt = DateTime.UtcNow; j.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        log.Add($"aborted {open.Count} queued/running jobs");

        var conns = await db.Connections.Where(c => ids.Contains(c.Id) && c.CompanyId == 2).ToListAsync();
        foreach (var c in conns)
        {
            recurring.RemoveIfExists($"connection-{c.Id}-metadata");
            recurring.RemoveIfExists($"connection-sync-{c.Id}");
            log.Add($"deleting connection {c.Id} {c.Name} ({c.PlatformName})");
        }
        db.Connections.RemoveRange(conns);
        await db.SaveChangesAsync();
        log.Add("left: " + string.Join(",", await db.Connections.Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync()));
        File.WriteAllLines(outPath, log);
    }
}
