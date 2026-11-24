using Hangfire;
using ValuePulse.Backend.API.Service.Jobs; 
using Hangfire;
using ValuePulse.Backend.API.Service.Jobs;

namespace ValuePulse.Backend.API.Service
{
    public interface IDashboardJobScheduler
    {
        void UpsertDashboardSchedule(string boardId, Schedule schedule);
        void RemoveDashboardSchedule(string boardId);
        void TriggerNow(string boardId);
    }

    public class HangfireDashboardJobScheduler : IDashboardJobScheduler
    {
        private readonly IRecurringJobManager _recurringJobManager;
        private readonly IBackgroundJobClient _backgroundJobClient;

        public HangfireDashboardJobScheduler(
            IRecurringJobManager recurringJobManager,
            IBackgroundJobClient backgroundJobClient)
        {
            _recurringJobManager = recurringJobManager;
            _backgroundJobClient = backgroundJobClient;
        }

        public void UpsertDashboardSchedule(string boardId, Schedule schedule)
        {
            if (schedule == null || string.IsNullOrWhiteSpace(schedule.Cron))
            {
                RemoveDashboardSchedule(boardId);
                return;
            }

            // Define the recurring job ID using the Board ID
            string recurringJobId = $"dashboard-refresh-{boardId}";

            // Register the job
            // Note: Cron.Never() or specific CRON parsing can be handled here.
            _recurringJobManager.AddOrUpdate<DashboardJobService>(
                recurringJobId,
                service => service.RunScheduledRefreshAsync(boardId),
                schedule.Cron
            );
        }

        public void RemoveDashboardSchedule(string boardId)
        {
            string recurringJobId = $"dashboard-refresh-{boardId}";
            _recurringJobManager.RemoveIfExists(recurringJobId);
        }

        public void TriggerNow(string boardId)
        {
            // Manually enqueue the processing logic immediately
            _backgroundJobClient.Enqueue<DashboardJobService>(
                service => service.RunScheduledRefreshAsync(boardId));
        }
    }
}