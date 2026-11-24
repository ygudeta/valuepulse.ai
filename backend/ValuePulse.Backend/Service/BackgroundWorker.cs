namespace ValuePulse.Backend.API.Service
{
    public class BackgroundWorker : BackgroundService
    {
        private readonly ILogger<BackgroundWorker> _logger;
        private readonly IBackgroundTaskQueue _taskQueue;
        private readonly IServiceProvider _serviceProvider;

        public BackgroundWorker(
            IBackgroundTaskQueue taskQueue,
            ILogger<BackgroundWorker> logger,
            IServiceProvider serviceProvider)
        {
            _taskQueue = taskQueue;
            _logger = logger;
            _serviceProvider = serviceProvider;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Background Worker is starting.");

            while (!stoppingToken.IsCancellationRequested)
            {
                // Wait for a job to become available
                var workItem = await _taskQueue.DequeueAsync(stoppingToken);

                try
                {
                    _logger.LogInformation("Dequeued a new background job. Executing...");

                    // THIS IS THE KEY PART: Create a new DI scope for the job.
                    // This ensures that scoped services are handled correctly.
                    using (var scope = _serviceProvider.CreateScope())
                    {
                        // Execute the actual work, passing in the new scope's provider and the token.
                        await workItem(scope.ServiceProvider, stoppingToken);
                    }

                    _logger.LogInformation("Background job finished.");
                }
                catch (Exception ex)
                {
                    // This prevents the entire worker from crashing if one job fails.
                    _logger.LogError(ex, "An error occurred executing a background job.");
                }
            }

            _logger.LogInformation("Background Worker is stopping.");
        }
    }
}
