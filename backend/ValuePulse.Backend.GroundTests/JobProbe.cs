using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GroundTests;

/// <summary>Job executions for connections JOB_CONNS (comma list), grouped by type and status. JOB_OUT.</summary>
public class JobProbe
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("JOB_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var ids = (Environment.GetEnvironmentVariable("JOB_CONNS") ?? "2,3,4,5").Split(',').Select(long.Parse).ToList();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var since = DateTime.TryParse(Environment.GetEnvironmentVariable("JOB_SINCE"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue;
        var jobs = await db.JobExecutions.AsNoTracking().Where(j => j.ConnectionId != null && ids.Contains(j.ConnectionId.Value) && j.CreatedAt >= since).ToListAsync();
        var lines = jobs.GroupBy(j => new { j.ConnectionId, j.JobType, j.Status })
            .OrderBy(g => g.Key.ConnectionId).ThenBy(g => g.Key.JobType.ToString())
            .Select(g => $"conn {g.Key.ConnectionId} {g.Key.JobType,-24} {g.Key.Status,-10} {g.Count(),4}  avg {(g.Where(j => j.DurationMs > 0).Select(j => (double?)j.DurationMs).Average() ?? 0) / 1000:0.0}s")
            .ToList();
        lines.AddRange(jobs.Where(j => j.Status.ToString() == "Failed").Take(6).Select(j => $"FAIL conn {j.ConnectionId} {j.JobType}: {j.Error?[..Math.Min(160, j.Error.Length)]}"));
        File.WriteAllLines(outPath, lines);
    }
}
