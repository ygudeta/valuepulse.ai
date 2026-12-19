// --- START OF FILE JobExecutionService.cs ---
using Hangfire;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ValuePulse.Backend.API.ControllerModels; 
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// This service acts as the orchestrator for Hangfire background jobs.
    /// It manages the status of the JobExecution record in the database,
    /// providing a persistent log of job activity for the application's UI.
    /// </summary>
    [Queue("critical")]
    public class JobExecutionService
    {
        private readonly ILogger<JobExecutionService> _logger;
        private readonly MetadataJobRunnerService _metadataJobRunner;
        private readonly ConnectionTester _connectionTester;
        private readonly AppDbContext _context;
        private readonly ValuePulse.Backend.API.Services.SchemaDrift.SchemaDriftService _drift;

        public JobExecutionService(
            ILogger<JobExecutionService> logger,
            MetadataJobRunnerService metadataJobRunner,
            ConnectionTester connectionTester,
            AppDbContext context,
            ValuePulse.Backend.API.Services.SchemaDrift.SchemaDriftService drift)
        {
            _drift = drift;
            _logger = logger;
            _metadataJobRunner = metadataJobRunner;
            _connectionTester = connectionTester;
            _context = context;
        }

        [AutomaticRetry(Attempts = 0)] // We explicitly control retries; disable Hangfire's for this orchestrator.
        public async Task RunMetadataExtractionJob(long jobExecutionId, MetadataExtractionRequest request, CancellationToken cancellationToken)
        {
            JobExecution jobExecution = null;
            ValuePulse.Backend.Models.DB.ConnectionDB driftConnection = null;
            var driftStart = DateTime.UtcNow;
            var driftCaptured = false;
            var stopwatch = Stopwatch.StartNew();

            try
            {
                // Step 1: Fetch our tracking record and mark it as 'Running'.
                jobExecution = await _context.JobExecutions.FindAsync(jobExecutionId);
                if (jobExecution == null)
                {
                    _logger.LogError("Cannot run metadata extraction. JobExecution record with ID {JobExecutionId} was not found.", jobExecutionId);
                    return; // Exit if the tracking record doesn't exist.
                }

                jobExecution.Status = JobStatus.Running;
                jobExecution.StartedAt = DateTime.UtcNow;
                jobExecution.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);

                _logger.LogInformation("Starting metadata extraction for JobExecutionId {JobExecutionId}", jobExecutionId);

                // Step 2: Load the connection (without navigation cycles) and execute the core job logic.
                var connection = await _context.Connections.FindAsync(request.ConnectionId);
                if (connection == null)
                {
                    _logger.LogError("Cannot run metadata extraction. Connection {ConnectionId} was not found.", request.ConnectionId);
                    jobExecution.Status = JobStatus.Failed;
                    jobExecution.Error = $"Connection {request.ConnectionId} not found.";
                    return;
                }

                var runRequest = new MetadataExtractionRequest
                {
                    ConnectionId = connection.Id,
                    Platform = connection.PlatformName
                };

                driftConnection = connection;
                driftStart = DateTime.UtcNow;
                await _metadataJobRunner.RunJobAsync(connection, runRequest.Platform, cancellationToken);

                // Schema drift: compare what this run found with the previous snapshot (never fails the job)
                driftCaptured = true;
                await _drift.CaptureAsync(connection, driftStart, false, null, CancellationToken.None);

                // Step 3: If the runner completes without error, mark the job as 'Succeeded'.
                jobExecution.Status = JobStatus.Succeeded;
                _logger.LogInformation("Successfully completed metadata extraction for JobExecutionId {JobExecutionId}", jobExecutionId);
            }
            catch (Exception ex)
            {
                // A failed refresh keeps the last good snapshot and reports no removals
                if (driftConnection != null && !driftCaptured)
                    await _drift.CaptureAsync(driftConnection, driftStart, true, ex.Message, CancellationToken.None);
                // Step 4: If any exception occurs, mark the job as 'Failed' and record the error.
                if (jobExecution != null)
                {
                    jobExecution.Status = JobStatus.Failed;
                    jobExecution.Error = ex.Message; // Store the error message for the UI.
                }
                _logger.LogError(ex, "Failed to execute metadata extraction for JobExecutionId {JobExecutionId}", jobExecutionId);

                // Re-throw the exception to ensure Hangfire registers the job attempt as a failure.
                throw;
            }
            finally
            {
                // Step 5: This block always runs, ensuring we record the completion time and duration.
                stopwatch.Stop();
                if (jobExecution != null)
                {
                    jobExecution.FinishedAt = DateTime.UtcNow;
                    jobExecution.DurationMs = stopwatch.ElapsedMilliseconds;
                    jobExecution.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }
            }
        }

        [AutomaticRetry(Attempts = 0)]
        public async Task RunScheduledMetadataExtraction(long connectionId, CancellationToken cancellationToken)
        {
            // 1. Fetch Connection details needed for the run
            var connection = await _context.Connections.FindAsync(connectionId);
            if (connection == null)
            {
                _logger.LogWarning($"Scheduled job failed: Connection {connectionId} not found.");
                return;
            }

            // 2. Create the Tracking Record (JobExecution)
            var jobExecution = new JobExecution
            {
                JobName = $"Scheduled Metadata Extraction - {connection.Name}",
                ConnectionId = connectionId,
                CompanyId = connection.CompanyId,
                Status = JobStatus.Queued,
                HangfireJobId = "Recurring-Job", // Placeholder, updated later if needed
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            _context.JobExecutions.Add(jobExecution);
            await _context.SaveChangesAsync(cancellationToken);

            // 3. Prepare Request
            var request = new MetadataExtractionRequest
            {
                ConnectionId = connection.Id,
                Platform = connection.PlatformName
            };

            // 4. Delegate to the main runner logic
            await RunMetadataExtractionJob(jobExecution.Id, request, cancellationToken);
        }
        /// <summary>
        /// A fire-and-forget job for testing a connection.
        /// This could be enhanced with the same JobExecution tracking if needed for the UI.
        /// </summary>
        public async Task RunConnectionCheckJob(ConnectionCheckRequest request, CancellationToken cancellationToken)
        {
            _logger.LogInformation("Starting connection check for {ConnectionName}", request.Connection.Name);
            await _connectionTester.TestConnection(request.Connection, cancellationToken);
            _logger.LogInformation("Finished connection check for {ConnectionName}", request.Connection.Name);
        }
    }
}