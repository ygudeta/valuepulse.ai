using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service.Jobs
{
    /// <summary>
    /// Reconciles JobExecution rows that are stuck in Running/Queued because the
    /// Hangfire job was deleted, expired, or the process restarted mid-run.
    /// Runs on the "critical" queue so it always executes even when other lanes are flooded.
    /// </summary>
    [Queue("critical")]
    public class JobStatusSweeperService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<JobStatusSweeperService> _logger;

        // If a job has been Running/Queued longer than this AND there is no live
        // Hangfire record for it, treat it as abandoned.
        private static readonly TimeSpan StaleThreshold = TimeSpan.FromHours(2);

        public JobStatusSweeperService(AppDbContext context, ILogger<JobStatusSweeperService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task ReconcileStaleJobsAsync()
        {
            var monitoring = JobStorage.Current.GetMonitoringApi();
            var now = DateTime.UtcNow;

            var active = await _context.JobExecutions
                .Where(j => j.Status == JobStatus.Running || j.Status == JobStatus.Queued)
                .ToListAsync();

            if (active.Count == 0) return;

            foreach (var job in active)
            {
                // Grouping parents have no Hangfire job: settle them from their children instead
                // (covers a missed roll-up when two children finish at the same moment).
                if (job.HangfireJobId == "group")
                {
                    var children = await _context.JobExecutions.AsNoTracking().Where(c => c.ParentJobId == job.Id).ToListAsync();
                    if (children.Count > 0 && !children.Any(c => c.Status is JobStatus.Queued or JobStatus.Running))
                    {
                        var failed = children.Count(c => c.Status == JobStatus.Failed);
                        job.Status = failed > 0 ? JobStatus.Failed : JobStatus.Succeeded;
                        job.Error = failed > 0 ? $"{failed} of {children.Count} products failed." : null;
                        job.FinishedAt = children.Where(c => c.FinishedAt != null).Select(c => c.FinishedAt).Max();
                        job.StartedAt ??= children.Where(c => c.StartedAt != null).Select(c => c.StartedAt).Min();
                        if (job.StartedAt != null && job.FinishedAt != null)
                            job.DurationMs = (long)(job.FinishedAt.Value - job.StartedAt.Value).TotalMilliseconds;
                        job.UpdatedAt = now;
                    }
                    continue;
                }

                if (string.IsNullOrEmpty(job.HangfireJobId) || job.HangfireJobId == "pending")
                {
                    if (IsStaleByAge(job, now))
                        MarkStale(job, "Job was never enqueued (missing Hangfire id).");
                    continue;
                }

                string? stateName = null;
                bool hasRecord;
                try
                {
                    var details = monitoring.JobDetails(job.HangfireJobId);
                    hasRecord = details != null;
                    stateName = details?.History.FirstOrDefault()?.StateName;
                }
                catch
                {
                    hasRecord = false;
                }

                if (!hasRecord)
                {
                    if (IsStaleByAge(job, now))
                        MarkStale(job, "Hangfire record not found; job abandoned (process restart or expiration).");
                    continue;
                }

                switch (stateName)
                {
                    case "Succeeded":
                        Sync(job, JobStatus.Succeeded, null);
                        break;
                    case "Failed":
                        Sync(job, JobStatus.Failed, "Job reported Failed by Hangfire.");
                        break;
                    case "Deleted":
                        Sync(job, JobStatus.Failed, "Job was deleted.");
                        break;
                    // Processing / Enqueued / Scheduled / Awaiting -> still genuinely active
                }
            }

            await _context.SaveChangesAsync();
        }

        private bool IsStaleByAge(JobExecution job, DateTime now)
        {
            var since = job.StartedAt ?? job.UpdatedAt ?? job.CreatedAt;
            return (now - since) > StaleThreshold;
        }

        private void MarkStale(JobExecution job, string reason)
        {
            job.Status = JobStatus.Failed;
            job.Error = reason;
            job.FinishedAt = DateTime.UtcNow;
            job.UpdatedAt = DateTime.UtcNow;
            _logger.LogWarning("Sweeper marked job {JobId} ({HangfireJobId}) as stale: {Reason}", job.Id, job.HangfireJobId, reason);
        }

        private void Sync(JobExecution job, JobStatus status, string? error)
        {
            job.Status = status;
            job.Error = error ?? job.Error;
            job.FinishedAt = DateTime.UtcNow;
            job.UpdatedAt = DateTime.UtcNow;
        }
    }
}
