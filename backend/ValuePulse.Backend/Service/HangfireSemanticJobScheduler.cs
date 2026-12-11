using Hangfire;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Implements the job scheduling interface using Hangfire.
    /// This class acts as the "adapter" between the core business logic (Repository)
    /// and the specific job framework (Hangfire).
    /// </summary>
    public class HangfireSemanticJobScheduler : ISemanticJobScheduler
    {
        private readonly IBackgroundJobClient _backgroundJobClient;
        private readonly AppDbContext _context;

        // Inject AppDbContext to create the tracking record.
        public HangfireSemanticJobScheduler(IBackgroundJobClient backgroundJobClient, AppDbContext context)
        {
            _backgroundJobClient = backgroundJobClient;
            _context = context;
        }

        public void EnqueueSemanticViewBuild(string tableId, long connectionId)
        {
            var connection = _context.Connections.AsNoTracking().FirstOrDefault(c => c.Id == connectionId);
            if (connection == null) return; // a removed connection: nothing to build, and no company to charge it to
            var companyId = connection.CompanyId;

            // Step 1: Create the tracking record for the semantic job.
            var jobExecution = new JobExecution
            {
                ConnectionId = connectionId,
                TableId = tableId, // Record which table this job is for.
                CompanyId = companyId,
                JobType = JobType.SemanticAnalysis,
                Status = JobStatus.Queued,
                HangfireJobId = "pending",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.JobExecutions.Add(jobExecution);
            _context.SaveChanges(); // Use synchronous save in this context for simplicity.

            // Step 2: Enqueue the job, passing our new tracking ID.
            string hangfireJobId = _backgroundJobClient.Enqueue<SemanticJobService>(
                service => service.BuildSemanticViewForTableAsync(jobExecution.Id, tableId));

            // Step 3: Update our record with the real Hangfire ID.
            jobExecution.HangfireJobId = hangfireJobId;
            jobExecution.UpdatedAt = DateTime.UtcNow;
            _context.SaveChanges();
        }
    }
}
