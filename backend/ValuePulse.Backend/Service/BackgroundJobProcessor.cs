using ValuePulse.Backend.API.ControllerModels;
using ValuePulse.Backend.API.Utility;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.API.Service
{
    public class BackgroundJobProcessor : BackgroundService
    {
        private readonly IJobRequestQueue<ConnectionPost> _jobQueue;
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<BackgroundJobProcessor> _logger;

        public BackgroundJobProcessor(IJobRequestQueue<ConnectionPost> jobQueue, IServiceProvider serviceProvider, ILogger<BackgroundJobProcessor> logger)
        {
            _jobQueue = jobQueue;
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("BackgroundJobProcessor is running.");

            while (!stoppingToken.IsCancellationRequested)
            {
                var request = await _jobQueue.DequeueAsync(stoppingToken);

                using var scope = _serviceProvider.CreateScope();
                var runner = scope.ServiceProvider.GetRequiredService<MetadataJobRunnerService>();

                try
                {
                    //await runner.RunJobAsync(request, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error occurred while processing MetadataJobRequest.");
                }
            }
        }
    }



}
