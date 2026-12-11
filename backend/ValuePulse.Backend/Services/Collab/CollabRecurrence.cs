using System.Globalization;
using System.Text;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>
/// Repeating meetings, Google Calendar's choices: daily, weekly on some days, monthly on a day or on the nth / last
/// weekday, yearly, every N, ending never / on a date / after N times. The rule is a subset of iCalendar RRULE and is
/// expanded in the meeting's own time zone (a 10:00 weekly meeting stays at 10:00 across daylight saving).
/// </summary>
public sealed class CollabRule
{
    public string Freq { get; set; } = "WEEKLY";
    public int Interval { get; set; } = 1;
    /// <summary>WEEKLY: the days; MONTHLY: one day with its position (4th Sunday = (4, Sunday), last Friday = (-1, Friday))</summary>
    public List<DayOfWeek> Days { get; set; } = new();
    public int? Nth { get; set; }
    public int? Count { get; set; }
    /// <summary>UTC</summary>
    public DateTime? Until { get; set; }

    private static readonly string[] Codes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    public static CollabRule? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().TrimStart("RRULE:".ToCharArray()).Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim().ToUpperInvariant(), p => p[1].Trim().ToUpperInvariant());
        if (!parts.TryGetValue("FREQ", out var freq) || freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY"))
            throw new CollabException(400, "That repeat rule isn't supported.");
        var r = new CollabRule { Freq = freq };
        if (parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var n)) r.Interval = Math.Clamp(n, 1, 99);
        if (parts.TryGetValue("BYDAY", out var by))
            foreach (var d in by.Split(','))
            {
                var code = d.Length >= 2 ? d[^2..] : "";
                var idx = Array.IndexOf(Codes, code);
                if (idx < 0) throw new CollabException(400, "That repeat rule isn't supported.");
                if (!r.Days.Contains((DayOfWeek)idx)) r.Days.Add((DayOfWeek)idx);
                if (d.Length > 2 && int.TryParse(d[..^2], out var nth) && nth is >= -1 and <= 5 and not 0) r.Nth = nth;
            }
        if (parts.TryGetValue("COUNT", out var c) && int.TryParse(c, out var cn)) r.Count = Math.Clamp(cn, 1, 400);
        if (parts.TryGetValue("UNTIL", out var u))
        {
            var fmt = u.Length == 8 ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss'Z'";
            if (DateTime.TryParseExact(u, fmt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var until))
                r.Until = u.Length == 8 ? until.AddDays(1).AddSeconds(-1) : until; // a date means "through that day"
        }
        if (r.Freq == "MONTHLY" && r.Days.Count > 1) r.Days = r.Days.Take(1).ToList();
        if (r.Freq != "MONTHLY") r.Nth = null;
        return r;
    }

    /// <summary>The old simple choices (daily, weekdays, weekly, biweekly, monthly) as a rule.</summary>
    public static string? FromChoice(string? repeat, int? count)
    {
        var rule = repeat switch
        {
            "daily" => "FREQ=DAILY",
            "weekdays" => "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR",
            "weekly" => "FREQ=WEEKLY",
            "biweekly" => "FREQ=WEEKLY;INTERVAL=2",
            "monthly" => "FREQ=MONTHLY",
            "yearly" => "FREQ=YEARLY",
            _ => null,
        };
        return rule == null ? null : count is >= 1 ? $"{rule};COUNT={count}" : rule;
    }

    /// <summary>The rule as written in the invite (always with the days, so every calendar app agrees).</summary>
    public string ToRRule(DateTime firstLocal)
    {
        var sb = new StringBuilder("FREQ=" + Freq);
        if (Interval > 1) sb.Append(";INTERVAL=").Append(Interval);
        if (Freq == "WEEKLY")
        {
            var days = Days.Count > 0 ? Days : new List<DayOfWeek> { firstLocal.DayOfWeek };
            sb.Append(";BYDAY=").Append(string.Join(",", days.OrderBy(d => (int)d).Select(d => Codes[(int)d])));
            sb.Append(";WKST=SU");
        }
        else if (Freq == "MONTHLY" && Nth is int nth && Days.Count == 1) sb.Append(";BYDAY=").Append(nth).Append(Codes[(int)Days[0]]);
        if (Count is int c) sb.Append(";COUNT=").Append(c);
        else if (Until is DateTime u) sb.Append(";UNTIL=").Append(u.ToString("yyyyMMdd'T'HHmmss'Z'"));
        return sb.ToString();
    }

    /// <summary>
    /// The occurrences' starts (UTC), the first one first (it may be later than <paramref name="startUtc"/> when the
    /// start day isn't one of the rule's days). A rule that never ends is laid out a year ahead.
    /// </summary>
    public List<DateTime> Expand(DateTime startUtc, TimeZoneInfo tz, int max = 400)
    {
        var local0 = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Unspecified), tz);
        var time = local0.TimeOfDay;
        var horizon = Count == null && Until == null ? local0.AddDays(366) : local0.AddYears(10);
        var limit = Math.Min(max, Count ?? max);
        var output = new List<DateTime>();
        bool Add(DateTime local)
        {
            if (local < local0) return true;
            if (local > horizon) return false;
            var utc = ToUtc(local, tz);
            if (Until is DateTime u && utc > u) return false;
            output.Add(utc);
            return output.Count < limit;
        }
        for (var k = 0; k < 5000; k++)
        {
            switch (Freq)
            {
                case "DAILY":
                    if (!Add(local0.Date.AddDays((double)k * Interval) + time)) return output;
                    break;
                case "WEEKLY":
                    var days = (Days.Count > 0 ? Days : new List<DayOfWeek> { local0.DayOfWeek }).OrderBy(d => (int)d).ToList();
                    var week = local0.Date.AddDays(-(int)local0.DayOfWeek).AddDays(7.0 * k * Interval);
                    foreach (var d in days)
                        if (!Add(week.AddDays((int)d) + time)) return output;
                    break;
                case "MONTHLY":
                    var month = new DateTime(local0.Year, local0.Month, 1).AddMonths(k * Interval);
                    DateTime? day = Nth is int nth && Days.Count == 1 ? NthWeekday(month, Days[0], nth)
                        : local0.Day <= DateTime.DaysInMonth(month.Year, month.Month) ? month.AddDays(local0.Day - 1) : null; // no 31st in June: skipped
                    if (day != null && !Add(day.Value + time)) return output;
                    if (month > horizon) return output;
                    break;
                case "YEARLY":
                    var y = local0.Year + k * Interval;
                    if (local0.Month != 2 || local0.Day != 29 || DateTime.IsLeapYear(y))
                        if (!Add(new DateTime(y, local0.Month, local0.Day) + time)) return output;
                    if (y > horizon.Year) return output;
                    break;
            }
        }
        return output;
    }

    /// <summary>"Weekly on Monday, Wednesday", "Monthly on the fourth Sunday", "Annually on November 22", ", 10 times"…</summary>
    public string Label(DateTime firstLocal)
    {
        string every(string one, string many) => Interval == 1 ? one : $"Every {Interval} {many}";
        string text;
        switch (Freq)
        {
            case "DAILY": text = every("Daily", "days"); break;
            case "WEEKLY":
                var days = (Days.Count > 0 ? Days : new List<DayOfWeek> { firstLocal.DayOfWeek }).OrderBy(d => (int)d).ToList();
                var weekdays = days.Count == 5 && !days.Contains(DayOfWeek.Saturday) && !days.Contains(DayOfWeek.Sunday);
                text = weekdays && Interval == 1 ? "Every weekday (Monday to Friday)"
                    : $"{every("Weekly", "weeks")} on {(days.Count == 7 ? "all days" : string.Join(", ", days.Select(d => d.ToString())))}";
                break;
            case "MONTHLY":
                text = Nth is int nth && Days.Count == 1 ? $"{every("Monthly", "months")} on the {Ordinal(nth)} {Days[0]}" : $"{every("Monthly", "months")} on day {firstLocal.Day}";
                break;
            default: text = $"{every("Annually", "years")} on {firstLocal:MMMM d}"; break;
        }
        if (Count is int c) text += $", {c} times";
        else if (Until is DateTime u) text += $", until {u:MMM d, yyyy}";
        return text;
    }

    public static string Ordinal(int n) => n switch { -1 => "last", 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", _ => "fifth" };

    private static DateTime? NthWeekday(DateTime month, DayOfWeek dow, int nth)
    {
        if (nth == -1)
        {
            var last = month.AddMonths(1).AddDays(-1);
            return last.AddDays(-(((int)last.DayOfWeek - (int)dow + 7) % 7));
        }
        var first = month.AddDays(((int)dow - (int)month.DayOfWeek + 7) % 7);
        var d = first.AddDays(7 * (nth - 1));
        return d.Month == month.Month ? d : null;
    }

    /// <summary>Local wall time → UTC; a time that doesn't exist (the hour skipped in spring) moves an hour later.</summary>
    public static DateTime ToUtc(DateTime local, TimeZoneInfo tz)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(local)) local = local.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, tz), DateTimeKind.Unspecified);
    }

    public static TimeZoneInfo Zone(string? id)
    {
        try { return string.IsNullOrWhiteSpace(id) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch { return TimeZoneInfo.Utc; }
    }

    /// <summary>
    /// The VTIMEZONE for an invite, worked out from the zone's actual changes in that year (standard time, and
    /// daylight time with its yearly rule when the zone has one), so Outlook and Apple Calendar place it right.
    /// </summary>
    public static List<string> VTimeZone(TimeZoneInfo tz, int year)
    {
        static string Off(TimeSpan t) => (t < TimeSpan.Zero ? "-" : "+") + t.Duration().ToString("hhmm");
        var lines = new List<string> { "BEGIN:VTIMEZONE", "TZID:" + tz.Id };
        // find the moments the offset changes in that year (hour by hour)
        var changes = new List<(DateTime LocalBefore, TimeSpan From, TimeSpan To)>();
        var t = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var prev = tz.GetUtcOffset(t);
        for (var h = 1; h <= 366 * 24; h++)
        {
            var at = t.AddHours(h);
            var off = tz.GetUtcOffset(at);
            if (off != prev) { changes.Add((DateTime.SpecifyKind(at + prev, DateTimeKind.Unspecified), prev, off)); prev = off; }
        }
        if (changes.Count < 2)
        {
            var o = tz.GetUtcOffset(t);
            lines.AddRange(new[] { "BEGIN:STANDARD", "DTSTART:19700101T000000", "TZOFFSETFROM:" + Off(o), "TZOFFSETTO:" + Off(o), "END:STANDARD" });
        }
        else
            foreach (var c in changes.Take(2))
            {
                var kind = c.To > c.From ? "DAYLIGHT" : "STANDARD";
                var d = c.LocalBefore;
                var nth = d.Day + 7 > DateTime.DaysInMonth(d.Year, d.Month) ? -1 : (d.Day - 1) / 7 + 1;
                lines.AddRange(new[]
                {
                    "BEGIN:" + kind, "DTSTART:" + d.ToString("yyyyMMdd'T'HHmmss"),
                    $"RRULE:FREQ=YEARLY;BYMONTH={d.Month};BYDAY={nth}{Codes[(int)d.DayOfWeek]}",
                    "TZOFFSETFROM:" + Off(c.From), "TZOFFSETTO:" + Off(c.To), "END:" + kind,
                });
            }
        lines.Add("END:VTIMEZONE");
        return lines;
    }
}
