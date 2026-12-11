using System;
using System.Collections.Generic;
using System.Linq;
using Cronos;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// One rule for every schedule picked with the shared schedule picker (connection refresh, dashboard refresh,
    /// data-quality reports, jobs). A schedule is { cron, timezone, mode, paused }. A paused schedule keeps its cron
    /// and zone but has no recurring job and no next run until it is resumed; an empty cron (or the legacy mode "off")
    /// is treated the same way. Manual runs work either way. Nothing here throws.
    /// </summary>
    public static class ScheduleRules
    {
        public const string OffMode = "off";

        /// <summary>The id of an item's first (or only, older single-schedule) schedule: its recurring job keeps the old id.</summary>
        public const string MainId = "main";

        /// <summary>
        /// An item's schedules as a list: the list when one was sent or saved, else the single older schedule as a
        /// one-item list, else none. Every schedule gets a unique id ("main" for the first one without an id).
        /// </summary>
        public static List<Schedule> ReadList(Schedule? single, IEnumerable<Schedule?>? list)
        {
            var source = list != null
                ? list.Where(s => s != null).Select(s => s!).ToList()
                : single != null && !string.IsNullOrWhiteSpace(single.Cron) ? new List<Schedule> { single } : new List<Schedule>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<Schedule>();
            foreach (var s in source)
            {
                var id = Slug(s.Id);
                if (id == null) id = seen.Contains(MainId) ? null : MainId;
                if (id == null || seen.Contains(id))
                {
                    var n = result.Count + 1;
                    while (seen.Contains($"s{n}")) n++;
                    id = $"s{n}";
                }
                seen.Add(id);
                result.Add(new Schedule { Id = id, Cron = s.Cron ?? "", Timezone = s.Timezone, Mode = string.IsNullOrWhiteSpace(s.Mode) ? "simple" : s.Mode, Paused = s.Paused == true ? true : null });
            }
            return result;
        }

        /// <summary>The first active schedule (else the first): what older single-schedule readers see.</summary>
        public static Schedule? Primary(IReadOnlyList<Schedule> schedules) =>
            schedules.FirstOrDefault(s => !IsInactive(s)) ?? schedules.FirstOrDefault();

        /// <summary>One recurring job per schedule: the item's id, plus ":" and the schedule id after the first.</summary>
        public static string JobId(string baseId, string? scheduleId) =>
            string.IsNullOrEmpty(scheduleId) || scheduleId == MainId ? baseId : $"{baseId}:{scheduleId}";

        /// <summary>The soonest next run over an item's active schedules; null when none is active.</summary>
        public static DateTimeOffset? NextOccurrence(IEnumerable<Schedule>? schedules, DateTimeOffset from) =>
            (schedules ?? Enumerable.Empty<Schedule>()).Select(s => NextOccurrence(s, from)).Where(t => t != null).Min();

        /// <summary>A short English sentence for emails: "Daily at 6:00 AM", "Every Monday at 9:00 AM"; the cron otherwise.</summary>
        public static string Describe(Schedule? schedule)
        {
            if (schedule == null || string.IsNullOrWhiteSpace(schedule.Cron)) return "Not scheduled";
            var p = NormalizeCron(schedule.Cron).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 5 || p[3] != "*" || !int.TryParse(p[0], out var mi) || mi is < 0 or > 59) return $"On schedule ({schedule.Cron})";
            if (p[1] == "*" && p[2] == "*" && p[4] == "*") return mi == 0 ? "Every hour" : $"Every hour at :{mi:00}";
            if (!int.TryParse(p[1], out var h) || h is < 0 or > 23) return $"On schedule ({schedule.Cron})";
            var at = new DateTime(2000, 1, 1, h, mi, 0).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
            var days = System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.DayNames;
            if (p[2] == "*" && p[4] == "*") return $"Daily at {at}";
            if (p[2] == "*" && p[4] == "1-5") return $"Weekdays at {at}";
            if (p[2] == "*" && int.TryParse(p[4], out var d) && d is >= 0 and <= 7) return $"Every {days[d % 7]} at {at}";
            if (p[4] == "*" && int.TryParse(p[2], out var dom)) return $"Monthly on day {dom} at {at}";
            return $"On schedule ({schedule.Cron})";
        }

        /// <summary>Why a list of schedules can't be saved (an active schedule with an unreadable cron or zone); null when it can.</summary>
        public static string? Problem(IEnumerable<Schedule>? schedules)
        {
            foreach (var s in schedules ?? Enumerable.Empty<Schedule>())
            {
                if (IsInactive(s)) continue;
                if (!IsValidCron(s.Cron)) return $"Invalid schedule '{s.Cron}'.";
                if (!TryResolveTimeZone(s.Timezone, out _)) return $"Unknown timezone '{s.Timezone}'.";
            }
            return null;
        }

        /// <summary>letters, digits, '-' and '_' only (it becomes part of a job id); null when nothing is left</summary>
        static string? Slug(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var clean = new string(id.Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(40).ToArray());
            return clean.Length == 0 ? null : clean;
        }

        /// <summary>
        /// Nothing should run on its own: paused, no cron, or mode "off". A missing schedule counts too
        /// (callers that default a missing schedule, like a new connection's nightly refresh, do so first).
        /// </summary>
        public static bool IsInactive(Schedule? schedule) =>
            schedule == null
            || schedule.Paused == true
            || string.Equals(schedule.Mode?.Trim(), OffMode, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(schedule.Cron);

        /// <summary>The same schedule with its paused flag set (cron, zone and mode kept).</summary>
        public static Schedule WithPaused(Schedule? schedule, bool paused) => new()
        {
            Id = schedule?.Id,
            Cron = schedule?.Cron ?? "",
            Timezone = schedule?.Timezone,
            Mode = string.IsNullOrWhiteSpace(schedule?.Mode) ? "simple" : schedule!.Mode,
            Paused = paused ? true : null,
        };

        /// <summary>"@daily" → "0 0 * * *" (Cronos and Hangfire both read 5-field crons).</summary>
        public static string NormalizeCron(string cron)
        {
            var c = cron.Trim();
            return c.ToLowerInvariant() switch
            {
                "@hourly" => "0 * * * *",
                "@daily" or "@midnight" => "0 0 * * *",
                "@weekly" => "0 0 * * 0",
                "@monthly" => "0 0 1 * *",
                "@yearly" or "@annually" => "0 0 1 1 *",
                _ => c,
            };
        }

        public static bool IsValidCron(string? cron)
        {
            if (string.IsNullOrWhiteSpace(cron)) return false;
            try { CronExpression.Parse(NormalizeCron(cron)); return true; }
            catch { return false; }
        }

        /// <summary>The zone the schedule runs in; an empty zone has always meant UTC.</summary>
        public static bool TryResolveTimeZone(string? id, out TimeZoneInfo zone)
        {
            zone = TimeZoneInfo.Utc;
            if (string.IsNullOrWhiteSpace(id)) return true;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); return true; }
            catch { return false; }
        }

        public static TimeZoneInfo ResolveTimeZone(string? id) => TryResolveTimeZone(id, out var zone) ? zone : TimeZoneInfo.Utc;

        /// <summary>
        /// Register a recurring job, or remove it? True with the cron to register (and its zone) when the schedule is active;
        /// false when it is paused or has no cron (the caller removes the recurring job).
        /// </summary>
        public static bool ShouldRegister(Schedule? schedule, out string cron, out TimeZoneInfo zone)
        {
            cron = "";
            zone = TimeZoneInfo.Utc;
            if (IsInactive(schedule)) return false;
            cron = NormalizeCron(schedule!.Cron!);
            zone = ResolveTimeZone(schedule.Timezone);
            return true;
        }

        /// <summary>The next time the schedule fires after <paramref name="from"/>; null when it is paused, empty or unreadable.</summary>
        public static DateTimeOffset? NextOccurrence(Schedule? schedule, DateTimeOffset from)
        {
            if (IsInactive(schedule)) return null;
            try
            {
                var expr = CronExpression.Parse(NormalizeCron(schedule!.Cron!));
                return expr.GetNextOccurrence(from, ResolveTimeZone(schedule.Timezone));
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Body of the schedule-only endpoints (Pause / Resume / Delete without opening an editor).</summary>
    public class SchedulesPayload
    {
        [System.Text.Json.Serialization.JsonPropertyName("schedules")]
        public List<Schedule>? Schedules { get; set; }
    }
}
