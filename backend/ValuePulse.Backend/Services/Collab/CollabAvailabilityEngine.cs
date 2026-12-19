using System.Globalization;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>One person in a slot search: their zone, working hours and busy intervals (UTC, no titles).</summary>
public sealed record AvailPerson(long Id, string Name, TimeZoneInfo Tz, int Days, int StartMinute, int EndMinute, IReadOnlyList<(DateTime Start, DateTime End)> Busy);

/// <summary>How a slot looks to one person: free or not, and their own local time.</summary>
public sealed record SlotPerson(long Id, string Name, bool Free, string Zone, string Offset, string Local, string LocalEnd, bool ClocksChange);

public sealed record FoundSlot(DateTime Start, DateTime End, int Free, int Total, List<SlotPerson> People);

public sealed record Blocker(long Id, string Name, string Text);

public sealed record SlotSearch(List<FoundSlot> Slots, List<FoundSlot> NearMisses, List<Blocker> Blockers, int InHours);

/// <summary>
/// The slot search behind "Find a time". Pure: it works on busy intervals only (never titles), in 15-minute steps,
/// on real instants, so a daylight-saving change in anybody's zone moves their local times and their working hours
/// correctly. Deterministic: the same input gives the same slots in the same order.
/// </summary>
public static class CollabAvailabilityEngine
{
    public const int Step = 15;

    public static int DefaultDays => 62; // Monday to Friday

    public static string Offset(TimeZoneInfo tz, DateTime utc)
    {
        var o = tz.GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        return "UTC" + (o < TimeSpan.Zero ? "-" : "+") + o.Duration().ToString("hh\\:mm");
    }

    public static DateTime Local(TimeZoneInfo tz, DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), tz);

    private static string Label(DateTime local) => local.ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Whether the whole slot lies inside the person's working hours on one working day in their own zone.</summary>
    public static bool InHours(AvailPerson p, DateTime startUtc, DateTime endUtc)
    {
        var s = Local(p.Tz, startUtc);
        var e = Local(p.Tz, endUtc);
        if (s.Date != e.Date) return false;
        if ((p.Days & (1 << (int)s.DayOfWeek)) == 0) return false;
        return s.TimeOfDay.TotalMinutes >= p.StartMinute && e.TimeOfDay.TotalMinutes <= p.EndMinute;
    }

    public static bool IsBusy(AvailPerson p, DateTime startUtc, DateTime endUtc)
    {
        foreach (var b in p.Busy)
            if (b.Start < endUtc && b.End > startUtc) return true;
        return false;
    }

    public static DateTime RoundUp(DateTime utc)
    {
        var ticks = TimeSpan.FromMinutes(Step).Ticks;
        return new DateTime((utc.Ticks + ticks - 1) / ticks * ticks, DateTimeKind.Unspecified);
    }

    public static SlotSearch Search(IReadOnlyList<AvailPerson> people, DateTime fromUtc, DateTime toUtc, int minutes, int max = 5)
    {
        fromUtc = RoundUp(DateTime.SpecifyKind(fromUtc, DateTimeKind.Unspecified));
        toUtc = DateTime.SpecifyKind(toUtc, DateTimeKind.Unspecified);
        var length = TimeSpan.FromMinutes(minutes);
        var candidates = new List<(FoundSlot Slot, long Rank, DateTime Day)>();
        var dayZone = people.Count > 0 ? people[0].Tz : TimeZoneInfo.Utc;
        var inHours = 0;
        var busyInHours = people.ToDictionary(p => p.Id, _ => 0);
        for (var t = fromUtc; t + length <= toUtc; t = t.AddMinutes(Step))
        {
            var end = t + length;
            if (people.Count == 0 || !people.All(p => InHours(p, t, end))) continue;
            inHours++;
            var views = new List<SlotPerson>();
            var closeness = 0.0;
            foreach (var p in people)
            {
                var free = !IsBusy(p, t, end);
                if (!free) busyInHours[p.Id]++;
                var ls = Local(p.Tz, t);
                var le = Local(p.Tz, end);
                closeness += Math.Abs((ls.TimeOfDay.TotalMinutes + le.TimeOfDay.TotalMinutes) / 2 - (p.StartMinute + p.EndMinute) / 2.0);
                views.Add(new SlotPerson(p.Id, p.Name, free, p.Tz.Id, Offset(p.Tz, t), Label(ls), le.ToString("HH:mm", CultureInfo.InvariantCulture),
                    p.Tz.GetUtcOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) != p.Tz.GetUtcOffset(DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc))));
            }
            var freeCount = views.Count(v => v.Free);
            var day = Local(dayZone, t).Date;
            // most free first, then the earlier day, then nearest the middle of everybody's working hours, then earlier
            var rank = ((long)(people.Count - freeCount) * 100_000L + (long)(day - Local(dayZone, fromUtc).Date).TotalDays) * 1_000_000L + (long)(closeness * 10);
            candidates.Add((new FoundSlot(t, end, freeCount, people.Count, views), rank, day));
        }

        List<FoundSlot> Pick(IEnumerable<(FoundSlot Slot, long Rank, DateTime Day)> source)
        {
            var chosen = new List<FoundSlot>();
            foreach (var c in source.OrderBy(c => c.Rank).ThenBy(c => c.Slot.Start))
            {
                if (chosen.Any(x => x.Start < c.Slot.End && x.End > c.Slot.Start)) continue; // a different time each, not 15 minutes apart
                chosen.Add(c.Slot);
                if (chosen.Count >= max) break;
            }
            return chosen;
        }

        var fits = Pick(candidates.Where(c => c.Slot.Free == c.Slot.Total));
        var near = fits.Count >= max ? new List<FoundSlot>() : Pick(candidates.Where(c => c.Slot.Free < c.Slot.Total));
        var blockers = fits.Count > 0 ? new List<Blocker>() : Explain(people, minutes, inHours, busyInHours, fromUtc, toUtc);
        return new SlotSearch(fits, near, blockers, inHours);
    }

    /// <summary>The empty state: who blocks which hours, in words.</summary>
    private static List<Blocker> Explain(IReadOnlyList<AvailPerson> people, int minutes, int inHours, Dictionary<long, int> busyInHours, DateTime fromUtc, DateTime toUtc)
    {
        var list = new List<Blocker>();
        string Hm(int m) => $"{m / 60}:{m % 60:00}";
        if (inHours == 0)
        {
            foreach (var p in people.Where(p => p.EndMinute - p.StartMinute < minutes))
                list.Add(new Blocker(p.Id, p.Name, $"{p.Name}'s working hours ({Hm(p.StartMinute)}–{Hm(p.EndMinute)}, {p.Tz.Id}) are shorter than {minutes} minutes."));
            if (list.Count == 0)
                foreach (var p in people)
                    list.Add(new Blocker(p.Id, p.Name, $"{p.Name} works {Hm(p.StartMinute)}–{Hm(p.EndMinute)} ({p.Tz.Id}); that doesn't overlap everyone else's hours in this window."));
            return list;
        }
        foreach (var p in people)
        {
            // busy blocks inside this person's working hours, as their own local times
            var blocks = p.Busy.Where(b => b.End > fromUtc && b.Start < toUtc && InHoursAny(p, b.Start, b.End))
                .OrderBy(b => b.Start).Take(3)
                .Select(b => $"{Local(p.Tz, b.Start).ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}–{Local(p.Tz, b.End):HH:mm}").ToList();
            if (busyInHours[p.Id] > 0 && blocks.Count > 0)
                list.Add(new Blocker(p.Id, p.Name, $"{p.Name} is busy at {string.Join(", ", blocks)}{(p.Busy.Count > 3 ? " and other times" : "")} (their time)."));
        }
        if (list.Count == 0)
            list.Add(new Blocker(0, "", "Everyone's busy times together leave no gap that long inside working hours."));
        return list;
    }

    private static bool InHoursAny(AvailPerson p, DateTime s, DateTime e)
    {
        var ls = Local(p.Tz, s);
        var le = Local(p.Tz, e);
        if ((p.Days & (1 << (int)ls.DayOfWeek)) == 0) return false;
        return le.Date > ls.Date || (le.TimeOfDay.TotalMinutes > p.StartMinute && ls.TimeOfDay.TotalMinutes < p.EndMinute);
    }
}
