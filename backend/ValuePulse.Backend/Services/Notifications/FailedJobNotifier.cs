using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Notifications;

/// <summary>
/// Tells the owner of a data product or connection when one of its jobs or quality checks has failed. Jobs are failed in
/// many places, so this looks at the one table they all write to; one item per job, however often it is looked at.
/// </summary>
public sealed class FailedJobNotifier(IServiceScopeFactory scopes, ILogger<FailedJobNotifier> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(60), Window = TimeSpan.FromHours(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Every, stoppingToken);
                using var scope = scopes.CreateScope();
                await ScanAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<NotificationEmitter>(), DateTime.UtcNow);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogWarning("Notifications: failed-job pass failed: {Message}", ex.Message); }
        }
    }

    public static async Task<int> ScanAsync(AppDbContext db, NotificationEmitter emit, DateTime now)
    {
        var since = now - Window;
        var failed = await db.JobExecutions.AsNoTracking()
            .Where(j => j.Status == JobStatus.Failed && j.ParentJobId == null && (j.FinishedAt ?? j.UpdatedAt ?? j.CreatedAt) > since)
            .Select(j => new
            {
                Job = j, Product = j.Product == null ? (long?)null : j.Product.OwnerId, Connection = j.Connection == null ? null : j.Connection.OwnerId,
            }).Take(200).ToListAsync();
        var sent = 0;
        foreach (var f in failed)
        {
            var owner = f.Product ?? f.Connection;
            if (owner is not long who || who <= 0) continue;
            var reason = JobDescriptionGenerator.ExplainError(f.Job.Error);
            await emit.EmitAsync(new NotifyEvent(f.Job.CompanyId, "job_failed", "job", f.Job.Id.ToString(), "failed", null,
                $"{JobDescriptionGenerator.GenerateRunName(f.Job)} failed", reason.Length > 160 ? reason[..160] : reason, new[] { who }));
            sent++;
        }
        return sent;
    }
}
