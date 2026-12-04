using Hangfire;
using ValuePulse.Backend.API.Service.Jobs;

namespace ValuePulse.Backend.API.Service
{
    public interface IDashboardJobScheduler
    {
        void UpsertDashboardSchedule(string boardId, Schedule schedule);
        /// <summary>One recurring refresh per active schedule; paused or deleted schedules have none.</summary>
        System.Collections.Generic.List<Schedule> UpsertDashboardSchedules(string boardId, System.Collections.Generic.IEnumerable<Schedule> schedules);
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

        public void UpsertDashboardSchedule(string boardId, Schedule schedule) =>
            UpsertDashboardSchedules(boardId, ScheduleRules.ReadList(schedule, null));

        public System.Collections.Generic.List<Schedule> UpsertDashboardSchedules(string boardId, System.Collections.Generic.IEnumerable<Schedule> schedules) =>
            // paused or no cron: no recurring job (the board refreshes only when someone starts it); resuming re-registers
            RecurringSchedules.ApplyAll(_recurringJobManager, RecurringSchedules.DashboardJobId(boardId), schedules, (jobId, cron, zone) =>
                _recurringJobManager.AddOrUpdate<DashboardJobService>(
                    jobId,
                    service => service.RunScheduledRefreshAsync(boardId),
                    cron,
                    new RecurringJobOptions { TimeZone = zone }));

        public void RemoveDashboardSchedule(string boardId) =>
            RecurringSchedules.RemoveAll(_recurringJobManager, RecurringSchedules.DashboardJobId(boardId));

        public void TriggerNow(string boardId)
        {
            // Manually enqueue the processing logic immediately
            _backgroundJobClient.Enqueue<DashboardJobService>(
                service => service.RunScheduledRefreshAsync(boardId));
        }
    }
}