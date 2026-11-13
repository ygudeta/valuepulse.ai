using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Service;

namespace GroundTests;

/// <summary>Sets a connection's metadata refresh to nightly 2 AM local. Runs when SN_OUT is set (SN_CONN, SN_TZ).</summary>
public class ScheduleNightlyLive
{
    [Fact]
    public void Run()
    {
        var outPath = Environment.GetEnvironmentVariable("SN_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        long conn = long.Parse(Environment.GetEnvironmentVariable("SN_CONN") ?? "1");
        var tz = TimeZoneInfo.FindSystemTimeZoneById(Environment.GetEnvironmentVariable("SN_TZ") ?? "America/New_York");
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
        var storage = scope.ServiceProvider.GetRequiredService<JobStorage>();
        string Show() => string.Join("\n", storage.GetConnection().GetRecurringJobs()
            .Where(j => j.Id.Contains($"-{conn}-") || j.Id.EndsWith($"-{conn}"))
            .Select(j => $"{j.Id}: cron={j.Cron} tz={j.TimeZoneId} next={j.NextExecution:u} last={j.LastExecution:u}"));
        var log = new List<string> { "BEFORE:", Show() };
        manager.RemoveIfExists($"connection-sync-{conn}");
        manager.AddOrUpdate<JobExecutionService>($"connection-{conn}-metadata",
            s => s.RunScheduledMetadataExtraction(conn, CancellationToken.None), "0 2 * * *", new RecurringJobOptions { TimeZone = tz });
        log.Add("AFTER:"); log.Add(Show());
        File.WriteAllLines(outPath, log);
    }
}
