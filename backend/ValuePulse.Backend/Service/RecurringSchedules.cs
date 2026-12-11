using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Hangfire;
using Hangfire.Storage;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// The Hangfire side of <see cref="ScheduleRules"/>. An item (connection, dashboard) has a list of schedules; each
    /// active one has its own recurring job (<see cref="ScheduleRules.JobId"/>), a paused or deleted one has none.
    /// The list itself is remembered next to the jobs so paused schedules keep their cron and zone (connections keep
    /// their schedules nowhere else).
    /// </summary>
    public static class RecurringSchedules
    {
        public static string ConnectionJobId(long connectionId) => $"connection-{connectionId}-metadata";
        public static string DashboardJobId(string boardId) => $"dashboard-refresh-{boardId}";
        static string HashKey(string baseId) => $"vp-schedules:{baseId}";

        /// <summary>
        /// Make the recurring jobs match the schedules: register each active one, remove paused ones and any job of a
        /// schedule that is no longer in the list. Returns the schedules as saved (with ids).
        /// </summary>
        public static List<Schedule> ApplyAll(IRecurringJobManager manager, string baseId, IEnumerable<Schedule> schedules,
            Action<string, string, TimeZoneInfo> register)
        {
            var list = ScheduleRules.ReadList(null, schedules);
            var keep = new HashSet<string>();
            foreach (var schedule in list)
            {
                var jobId = ScheduleRules.JobId(baseId, schedule.Id);
                if (ScheduleRules.ShouldRegister(schedule, out var cron, out var zone))
                {
                    register(jobId, cron, zone);
                    keep.Add(jobId);
                }
                else manager.RemoveIfExists(jobId);
            }
            foreach (var stale in JobIds(baseId).Where(id => !keep.Contains(id)))
                manager.RemoveIfExists(stale);
            Remember(baseId, list);
            return list;
        }

        /// <summary>Connection metadata refresh, one recurring job per active schedule.</summary>
        public static List<Schedule> ApplyConnection(IRecurringJobManager manager, long connectionId, IEnumerable<Schedule> schedules)
        {
            manager.RemoveIfExists($"connection-sync-{connectionId}"); // legacy id registered by an older version
            return ApplyAll(manager, ConnectionJobId(connectionId), schedules, (jobId, cron, zone) =>
                manager.AddOrUpdate<JobExecutionService>(
                    jobId,
                    s => s.RunScheduledMetadataExtraction(connectionId, CancellationToken.None),
                    cron,
                    new RecurringJobOptions { TimeZone = zone }));
        }

        /// <summary>Every recurring job and the remembered list of an item that was deleted.</summary>
        public static void RemoveAll(IRecurringJobManager manager, string baseId)
        {
            foreach (var id in JobIds(baseId).Append(baseId).Distinct()) manager.RemoveIfExists(id);
            Forget(baseId);
        }

        /// <summary>
        /// An item's schedules: the remembered list (paused ones included), else what Hangfire has registered,
        /// else null (nothing known; callers show their default).
        /// </summary>
        public static List<Schedule>? Read(string baseId)
        {
            try
            {
                using var connection = JobStorage.Current.GetConnection();
                var saved = connection.GetAllEntriesFromHash(HashKey(baseId));
                if (saved != null && saved.TryGetValue("list", out var json) && !string.IsNullOrWhiteSpace(json))
                    return ScheduleRules.ReadList(null, JsonSerializer.Deserialize<List<Schedule>>(json));
                var ids = JobIds(baseId);
                if (ids.Count == 0) return null;
                var registered = connection.GetRecurringJobs(ids).Where(d => d != null && !d.Removed && !string.IsNullOrWhiteSpace(d.Cron))
                    .Select(d => new Schedule
                    {
                        Id = d.Id == baseId ? ScheduleRules.MainId : d.Id.Substring(baseId.Length + 1),
                        Cron = d.Cron,
                        Timezone = string.IsNullOrWhiteSpace(d.TimeZoneId) ? "UTC" : d.TimeZoneId,
                        Mode = "simple",
                    }).ToList();
                return registered.Count == 0 ? null : ScheduleRules.ReadList(null, registered);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>The recurring job ids of an item: its own id and "{id}:{schedule}" ones.</summary>
        static List<string> JobIds(string baseId)
        {
            try
            {
                using var connection = JobStorage.Current.GetConnection();
                return connection.GetAllItemsFromSet("recurring-jobs")
                    .Where(id => id == baseId || id.StartsWith(baseId + ":", StringComparison.Ordinal))
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        static void Forget(string baseId)
        {
            try
            {
                using var connection = JobStorage.Current.GetConnection();
                using var tx = connection.CreateWriteTransaction();
                tx.RemoveHash(HashKey(baseId));
                tx.Commit();
            }
            catch
            {
                /* storage unavailable: nothing to forget */
            }
        }

        static void Remember(string baseId, List<Schedule> schedules)
        {
            try
            {
                using var connection = JobStorage.Current.GetConnection();
                connection.SetRangeInHash(HashKey(baseId), new Dictionary<string, string>
                {
                    ["list"] = JsonSerializer.Serialize(schedules),
                });
            }
            catch
            {
                /* the recurring jobs are what run; the remembered list is for showing and resuming */
            }
        }
    }
}
