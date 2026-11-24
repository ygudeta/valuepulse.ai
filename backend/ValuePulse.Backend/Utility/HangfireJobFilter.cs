using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Server;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Utility
{
    public class HangfireJobFilter : IClientFilter, IServerFilter
    {
        private readonly IServiceProvider _serviceProvider;

        public HangfireJobFilter(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        // IClientFilter: Called when a job is created
        public void OnCreating(CreatingContext context)
        {
            // This is where we could intercept job creation if needed,
            // but our current logic in the controller is better for idempotency.
        }

        public void OnCreated(CreatedContext context) { }

        // IServerFilter: Called on the server side during job processing
        public void OnPerforming(PerformingContext context)
        {
            using (var scope = _serviceProvider.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var jobExecution = dbContext.JobExecutions.FirstOrDefault(j => j.HangfireJobId == context.BackgroundJob.Id);

                if (jobExecution != null)
                {
                    jobExecution.Status = JobStatus.Running;
                    jobExecution.StartedAt = DateTime.UtcNow;
                    jobExecution.UpdatedAt = DateTime.UtcNow;
                    dbContext.SaveChanges();
                }
            }
        }

        public void OnPerformed(PerformedContext context)
        {
            using (var scope = _serviceProvider.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var jobExecution = dbContext.JobExecutions.FirstOrDefault(j => j.HangfireJobId == context.BackgroundJob.Id);

                if (jobExecution != null)
                {
                    // A non-null exception means the job failed, even if a retry filter set ExceptionHandled.
                    // (Retries are disabled on our services via [AutomaticRetry(Attempts = 0)]; this guard keeps
                    // the filter correct regardless of filter ordering.)
                    if (context.Exception != null)
                    {
                        jobExecution.Status = JobStatus.Failed;
                        jobExecution.Error = context.Exception.ToString();
                    }
                    else
                    {
                        jobExecution.Status = JobStatus.Succeeded;
                    }

                    jobExecution.FinishedAt = DateTime.UtcNow;
                    jobExecution.UpdatedAt = DateTime.UtcNow;
                    if (jobExecution.StartedAt.HasValue)
                    {
                        jobExecution.DurationMs = (long)(jobExecution.FinishedAt.Value - jobExecution.StartedAt.Value).TotalMilliseconds;
                    }
                    dbContext.SaveChanges();
                }
            }
        }
    }
}
