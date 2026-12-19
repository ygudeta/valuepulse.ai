using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabFindInput
{
    /// <summary>Guests: email addresses ("Name &lt;email&gt;" is fine). Company members only.</summary>
    public List<string> Attendees { get; set; } = new();
    public int Minutes { get; set; } = 30;
    /// <summary>The window starts here (UTC); empty = now.</summary>
    public DateTime? From { get; set; }
    /// <summary>The window's length in days (1-30, default 7)</summary>
    public int Days { get; set; } = 7;
    /// <summary>The organizer's zone (IANA); also the zone of anybody who never set their own working hours.</summary>
    public string? TimeZone { get; set; }
}

public sealed class CollabWorkingHoursInput
{
    public string? TimeZone { get; set; }
    /// <summary>0 = Sunday … 6 = Saturday</summary>
    public List<int> Days { get; set; } = new();
    public int Start { get; set; } = 9 * 60;
    public int End { get; set; } = 17 * 60;
}

public sealed class CollabPollInput
{
    public string Title { get; set; } = "";
    public int Minutes { get; set; } = 30;
    public string? TimeZone { get; set; }
    public List<string> Attendees { get; set; } = new();
    /// <summary>Candidate starts (UTC), 1-10</summary>
    public List<DateTime> Slots { get; set; } = new();
}

public sealed class CollabPollVotesInput
{
    /// <summary>slot id → yes, maybe or no</summary>
    public Dictionary<Guid, string> Answers { get; set; } = new();
}

public sealed class CollabPollPickInput { public Guid SlotId { get; set; } }

/// <summary>
/// Find a time and availability polls. Availability is free/busy only: other people's meetings are used as
/// (start, end) pairs and their titles never leave this class. Polls reach company members only; there is no public link.
/// </summary>
public sealed class CollabAvailabilityService
{
    public const int MaxPeople = 12, MaxSlots = 10;
    private readonly AppDbContext _db;
    private readonly CollabService _meetings;
    private readonly IServiceProvider _services;

    public CollabAvailabilityService(AppDbContext db, CollabService meetings, IServiceProvider services)
    { _db = db; _meetings = meetings; _services = services; }

    private static DateTime Utc0(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime Raw(DateTime d) => DateTime.SpecifyKind(d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d, DateTimeKind.Unspecified);

    // ---- working hours ----

    private static object HoursDto(long userId, CollabWorkingHoursDb? h, string fallbackZone) => new
    {
        userId, timeZone = h?.TimeZone ?? fallbackZone,
        days = Enumerable.Range(0, 7).Where(d => ((h?.Days ?? CollabAvailabilityEngine.DefaultDays) & (1 << d)) != 0).ToList(),
        start = h?.StartMinute ?? 9 * 60, end = h?.EndMinute ?? 17 * 60, isDefault = h == null,
    };

    public async Task<object> HoursAsync(long companyId, long userId, string? zone, CancellationToken ct)
    {
        var h = await _db.CollabWorkingHours.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.UserId == userId, ct);
        return HoursDto(userId, h, CollabRule.Zone(zone).Id);
    }

    public async Task<object> SaveHoursAsync(long companyId, long userId, CollabWorkingHoursInput input, CancellationToken ct)
    {
        var days = (input.Days ?? new()).Distinct().ToList();
        if (days.Count == 0 || days.Any(d => d is < 0 or > 6)) throw new CollabException(400, "Choose at least one working day.");
        if (input.Start < 0 || input.End > 24 * 60 || input.End - input.Start < CollabAvailabilityEngine.Step || input.Start % CollabAvailabilityEngine.Step != 0 || input.End % CollabAvailabilityEngine.Step != 0)
            throw new CollabException(400, "Working hours need a start before the end, in 15-minute steps.");
        var zone = string.IsNullOrWhiteSpace(input.TimeZone) ? "UTC" : input.TimeZone.Trim();
        try { TimeZoneInfo.FindSystemTimeZoneById(zone); } catch { throw new CollabException(400, "That time zone isn't known."); }
        var h = await _db.CollabWorkingHours.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.UserId == userId, ct);
        if (h == null) _db.CollabWorkingHours.Add(h = new CollabWorkingHoursDb { CompanyId = companyId, UserId = userId });
        h.TimeZone = zone; h.Days = days.Aggregate(0, (a, d) => a | (1 << d)); h.StartMinute = input.Start; h.EndMinute = input.End; h.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return HoursDto(userId, h, zone);
    }

    // ---- people and busy time ----

    private sealed record Member(long Id, string Name, string Email, HashSet<string> Emails);

    private static string EmailOf(string raw)
    {
        var m = Regex.Match(raw ?? "", @"<([^>]+)>");
        return (m.Success ? m.Groups[1].Value : raw ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>The company members behind these addresses; the rest (outside people, agents) are returned as skipped.</summary>
    private async Task<(List<Member> People, List<string> Skipped)> MembersAsync(long companyId, IEnumerable<string> addresses, CancellationToken ct)
    {
        var wanted = addresses.Select(EmailOf).Where(a => a.Length > 0).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Status == "active" && u.Kind != "service" && u.Kind != "support")
            .Select(u => new { u.Id, u.Name, u.Email }).ToListAsync(ct);
        var boxes = await _db.CollabMailboxes.AsNoTracking().Where(b => b.CompanyId == companyId).Select(b => new { b.UserId, b.Address }).ToListAsync(ct);
        var people = new List<Member>();
        var skipped = new List<string>();
        foreach (var a in wanted)
        {
            var u = users.FirstOrDefault(x => string.Equals(x.Email, a, StringComparison.OrdinalIgnoreCase))
                ?? users.FirstOrDefault(x => boxes.Any(b => b.UserId == x.Id && string.Equals(b.Address, a, StringComparison.OrdinalIgnoreCase)));
            if (u == null) { skipped.Add(a); continue; }
            if (people.Any(p => p.Id == u.Id)) continue;
            var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { (u.Email ?? "").ToLowerInvariant() };
            foreach (var b in boxes.Where(b => b.UserId == u.Id)) emails.Add(b.Address.ToLowerInvariant());
            people.Add(new Member(u.Id, u.Name ?? u.Email ?? "", (u.Email ?? "").ToLowerInvariant(), emails));
        }
        return (people, skipped);
    }

    private async Task<Member> SelfAsync(long companyId, long userId, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().Where(x => x.Id == userId && x.CompanyId == companyId).Select(x => new { x.Id, x.Name, x.Email }).FirstOrDefaultAsync(ct)
            ?? throw new CollabException(404, "Person not found.");
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { (u.Email ?? "").ToLowerInvariant() };
        foreach (var b in await _db.CollabMailboxes.AsNoTracking().Where(b => b.CompanyId == companyId && b.UserId == userId).Select(b => b.Address).ToListAsync(ct)) emails.Add(b.ToLowerInvariant());
        return new Member(u.Id, u.Name ?? u.Email ?? "", (u.Email ?? "").ToLowerInvariant(), emails);
    }

    /// <summary>
    /// Busy intervals only. Meetings the person organizes or is invited to (accepted, tentative or not answered); declined
    /// and cancelled ones don't block. Each repeat of a series is its own record, so repeats count. Titles are never read out.
    /// </summary>
    private async Task<Dictionary<long, List<(DateTime Start, DateTime End)>>> BusyAsync(long companyId, IReadOnlyList<Member> people, DateTime from, DateTime to, CancellationToken ct)
    {
        var rows = await _db.CollabMeetings.AsNoTracking().Where(m => m.CompanyId == companyId && m.Status != "cancelled" && m.EndsAt > from && m.StartsAt < to)
            .ToListAsync(ct);
        var result = new Dictionary<long, List<(DateTime, DateTime)>>();
        foreach (var p in people)
            result[p.Id] = rows.Where(m => m.OrganizerUserId == p.Id || m.Attendees.Any(a => a.Status != "declined" && p.Emails.Contains(a.Email)))
                .Select(m => (Raw(m.StartsAt), Raw(m.EndsAt))).OrderBy(b => b.Item1).ToList();
        return result;
    }

    /// <summary>Busy start and end for company members, and nothing else.</summary>
    public async Task<object> BusyForAsync(long companyId, IEnumerable<string> addresses, DateTime from, DateTime to, CancellationToken ct)
    {
        if (to <= from || (to - from).TotalDays > 62) throw new CollabException(400, "Ask for 62 days at most.");
        var (people, _) = await MembersAsync(companyId, addresses, ct);
        var busy = await BusyAsync(companyId, people, Raw(from), Raw(to), ct);
        return people.Select(p => new { userId = p.Id, name = p.Name, busy = busy[p.Id].Select(b => new { start = Utc0(b.Start), end = Utc0(b.End) }).ToList() }).ToList();
    }

    // ---- find a time ----

    private async Task<(List<Member> People, List<AvailPerson> Avail, List<string> Skipped)> LoadAsync(long companyId, long organizerId, IEnumerable<string> addresses, DateTime from, DateTime to, string? zone, CancellationToken ct)
    {
        var (guests, skipped) = await MembersAsync(companyId, addresses, ct);
        var me = await SelfAsync(companyId, organizerId, ct);
        var people = new List<Member> { me };
        people.AddRange(guests.Where(g => g.Id != me.Id));
        if (people.Count > MaxPeople) throw new CollabException(400, $"Find a time works for up to {MaxPeople} people.");
        var ids = people.Select(p => p.Id).ToList();
        var hours = await _db.CollabWorkingHours.AsNoTracking().Where(h => h.CompanyId == companyId && ids.Contains(h.UserId)).ToListAsync(ct);
        var busy = await BusyAsync(companyId, people, from, to, ct);
        var fallback = CollabRule.Zone(zone);
        var avail = people.Select(p =>
        {
            var h = hours.FirstOrDefault(x => x.UserId == p.Id);
            var tz = h == null ? fallback : CollabRule.Zone(h.TimeZone);
            return new AvailPerson(p.Id, p.Name, tz, h?.Days ?? CollabAvailabilityEngine.DefaultDays, h?.StartMinute ?? 9 * 60, h?.EndMinute ?? 17 * 60, busy[p.Id]);
        }).ToList();
        return (people, avail, skipped);
    }

    public async Task<object> FindAsync(long companyId, long userId, CollabFindInput input, CancellationToken ct)
    {
        if (input.Minutes is < 15 or > 480) throw new CollabException(400, "A meeting lasts 15 minutes to 8 hours.");
        var days = Math.Clamp(input.Days, 1, 30);
        var from = Raw(input.From ?? DateTime.UtcNow);
        var now = Raw(DateTime.UtcNow);
        if (from < now) from = now;
        var to = from.AddDays(days);
        var (_, avail, skipped) = await LoadAsync(companyId, userId, input.Attendees ?? new(), from, to.AddMinutes(input.Minutes), input.TimeZone, ct);
        var found = CollabAvailabilityEngine.Search(avail, from, to, input.Minutes);
        object Slot(FoundSlot s) => new
        {
            start = Utc0(s.Start), end = Utc0(s.End), free = s.Free, total = s.Total,
            people = s.People.Select(p => new { userId = p.Id, name = p.Name, free = p.Free, zone = p.Zone, offset = p.Offset, local = p.Local, localEnd = p.LocalEnd, clocksChange = p.ClocksChange }).ToList(),
        };
        return new
        {
            slots = found.Slots.Select(Slot).ToList(),
            nearMisses = found.NearMisses.Select(Slot).ToList(),
            blockers = found.Blockers.Select(b => new { userId = b.Id, name = b.Name, text = b.Text }).ToList(),
            skipped, minutes = input.Minutes, days, from = Utc0(from), to = Utc0(to),
            people = avail.Select(p => new { userId = p.Id, name = p.Name, zone = p.Tz.Id }).ToList(),
        };
    }

    // ---- polls ----

    private async Task<CollabPollDb> PollAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        // a person who isn't on the poll gets the same answer as for a poll that doesn't exist
        var p = await _db.CollabPolls.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (p == null || (p.OrganizerUserId != userId && p.People.All(x => x.UserId != userId))) throw new CollabException(404, "That poll doesn't exist.");
        return p;
    }

    public async Task<object> CreatePollAsync(long companyId, long userId, CollabPollInput input, CancellationToken ct)
    {
        var title = (input.Title ?? "").Trim();
        if (title.Length == 0) throw new CollabException(400, "Give the poll a title.");
        if (title.Length > 300) throw new CollabException(400, "The title is too long (300 characters at most).");
        if (input.Minutes is < 15 or > 480) throw new CollabException(400, "A meeting lasts 15 minutes to 8 hours.");
        var slots = (input.Slots ?? new()).Select(Raw).Distinct().OrderBy(s => s).ToList();
        if (slots.Count == 0 || slots.Count > MaxSlots) throw new CollabException(400, $"Offer 1 to {MaxSlots} times.");
        if (slots.Any(s => s < Raw(DateTime.UtcNow))) throw new CollabException(400, "Every time must be in the future.");
        var (guests, skipped) = await MembersAsync(companyId, input.Attendees ?? new(), ct);
        if (skipped.Count > 0) throw new CollabException(400, "Polls are for company members only: " + string.Join(", ", skipped) + ".");
        guests = guests.Where(g => g.Id != userId).ToList();
        if (guests.Count == 0) throw new CollabException(400, "Ask at least one colleague.");
        if (guests.Count > MaxPeople) throw new CollabException(400, $"A poll reaches {MaxPeople} people at most.");
        var poll = new CollabPollDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, OrganizerUserId = userId, Title = title, Minutes = input.Minutes,
            TimeZone = string.IsNullOrWhiteSpace(input.TimeZone) ? null : CollabRule.Zone(input.TimeZone).Id,
            People = guests.Select(g => new CollabPollPerson { UserId = g.Id, Email = g.Email, Name = g.Name }).ToList(),
        };
        _db.CollabPolls.Add(poll);
        foreach (var s in slots) _db.CollabPollSlots.Add(new CollabPollSlotDb { Id = Guid.NewGuid(), PollId = poll.Id, StartsAt = s, EndsAt = s.AddMinutes(input.Minutes) });
        await _db.SaveChangesAsync(ct);
        if (_services.GetService<Notifications.NotificationEmitter>() is { } centre)
        {
            var who = (await SelfAsync(companyId, userId, ct)).Name;
            await centre.EmitAsync(new Notifications.NotifyEvent(companyId, "assigned", "poll", poll.Id.ToString(), "poll-open", userId,
                $"{who} asks when you can meet", title, guests.Select(g => g.Id).ToList()));
        }
        return await GetPollAsync(companyId, userId, poll.Id, ct);
    }

    public async Task<List<object>> ListPollsAsync(long companyId, long userId, CancellationToken ct)
    {
        var rows = (await _db.CollabPolls.AsNoTracking().Where(p => p.CompanyId == companyId).OrderByDescending(p => p.CreatedDate).Take(200).ToListAsync(ct))
            .Where(p => p.OrganizerUserId == userId || p.People.Any(x => x.UserId == userId)).ToList();
        var ids = rows.Select(r => r.Id).ToList();
        var mine = (await _db.CollabPollVotes.AsNoTracking().Where(v => ids.Contains(v.PollId) && v.UserId == userId).Select(v => v.PollId).Distinct().ToListAsync(ct)).ToHashSet();
        var names = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && rows.Select(r => r.OrganizerUserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.Select(p => (object)new
        {
            id = p.Id, title = p.Title, minutes = p.Minutes, status = p.Status, organizer = names.GetValueOrDefault(p.OrganizerUserId),
            isOrganizer = p.OrganizerUserId == userId, people = p.People.Count, answered = mine.Contains(p.Id), meetingId = p.MeetingId, created = Utc0(p.CreatedDate),
        }).ToList();
    }

    public async Task<object> GetPollAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var p = await PollAsync(companyId, userId, id, ct);
        var organizer = p.OrganizerUserId == userId;
        var slots = await _db.CollabPollSlots.AsNoTracking().Where(s => s.PollId == p.Id).OrderBy(s => s.StartsAt).ToListAsync(ct);
        var votes = await _db.CollabPollVotes.AsNoTracking().Where(v => v.PollId == p.Id).ToListAsync(ct);
        var orgName = await _db.Users.AsNoTracking().Where(u => u.Id == p.OrganizerUserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        // everyone who may vote: the organizer too (their answers count in the ranking)
        var voters = p.People.Select(x => (x.UserId, x.Name)).Prepend((p.OrganizerUserId, orgName ?? "Organizer")).ToList();
        static int Points(string a) => a == "yes" ? 2 : a == "maybe" ? 1 : 0;
        return new
        {
            id = p.Id, title = p.Title, minutes = p.Minutes, timeZone = p.TimeZone, status = p.Status, isOrganizer = organizer, organizer = orgName,
            meetingId = p.MeetingId, chosenSlotId = p.ChosenSlotId, people = p.People.Select(x => new { userId = x.UserId, name = x.Name }).ToList(),
            slots = slots.Select(s =>
            {
                var forSlot = votes.Where(v => v.SlotId == s.Id).ToList();
                return new
                {
                    id = s.Id, start = Utc0(s.StartsAt), end = Utc0(s.EndsAt),
                    yes = forSlot.Count(v => v.Answer == "yes"), maybe = forSlot.Count(v => v.Answer == "maybe"), no = forSlot.Count(v => v.Answer == "no"),
                    score = forSlot.Sum(v => Points(v.Answer)),
                    mine = forSlot.FirstOrDefault(v => v.UserId == userId)?.Answer,
                    // the whole grid is the organizer's; everybody else sees their own answers
                    answers = organizer ? voters.Select(v => new { userId = v.Item1, name = v.Item2, answer = forSlot.FirstOrDefault(x => x.UserId == v.Item1)?.Answer }).ToList() : null,
                };
            }).ToList(),
        };
    }

    public async Task<object> VoteAsync(long companyId, long userId, Guid id, CollabPollVotesInput input, CancellationToken ct)
    {
        var p = await PollAsync(companyId, userId, id, ct);
        if (p.Status != "open") throw new CollabException(409, "This poll is closed.");
        var slots = await _db.CollabPollSlots.Where(s => s.PollId == p.Id).Select(s => s.Id).ToListAsync(ct);
        foreach (var (slot, answer) in input.Answers ?? new())
        {
            if (!slots.Contains(slot)) throw new CollabException(400, "That time isn't part of this poll.");
            if (answer is not ("yes" or "maybe" or "no")) throw new CollabException(400, "Answer yes, maybe or no.");
        }
        var mine = await _db.CollabPollVotes.Where(v => v.PollId == p.Id && v.UserId == userId).ToListAsync(ct);
        foreach (var (slot, answer) in input.Answers!)
        {
            var v = mine.FirstOrDefault(x => x.SlotId == slot);
            if (v == null) _db.CollabPollVotes.Add(new CollabPollVoteDb { PollId = p.Id, SlotId = slot, UserId = userId, Answer = answer });
            else { v.Answer = answer; v.UpdatedDate = DateTime.UtcNow; }
        }
        await _db.SaveChangesAsync(ct);
        return await GetPollAsync(companyId, userId, id, ct);
    }

    /// <summary>The organizer picks a time: the meeting is created, the invites go out to the poll's people, and the poll closes.</summary>
    public async Task<object> PickAsync(long companyId, long userId, Guid id, Guid slotId, CancellationToken ct)
    {
        var p = await PollAsync(companyId, userId, id, ct);
        if (p.OrganizerUserId != userId) throw new CollabException(403, "Only the organizer can pick the time.");
        if (p.Status != "open") throw new CollabException(409, "This poll is closed.");
        var slot = await _db.CollabPollSlots.FirstOrDefaultAsync(s => s.Id == slotId && s.PollId == p.Id, ct) ?? throw new CollabException(400, "That time isn't part of this poll.");
        var created = await _meetings.CreateAsync(companyId, userId, new CollabMeetingInput
        {
            Title = p.Title, StartsAt = Utc0(slot.StartsAt), Minutes = p.Minutes, TimeZone = p.TimeZone,
            Attendees = p.People.Select(x => string.IsNullOrWhiteSpace(x.Name) ? x.Email : $"{x.Name} <{x.Email}>").ToList(),
        }, ct);
        p.Status = "closed"; p.ChosenSlotId = slot.Id; p.ClosedDate = DateTime.UtcNow;
        p.MeetingId = created.GetType().GetProperty("id")?.GetValue(created) is Guid g ? g : null;
        await _db.SaveChangesAsync(ct);
        return await GetPollAsync(companyId, userId, id, ct);
    }

    public async Task<object> ClosePollAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var p = await PollAsync(companyId, userId, id, ct);
        if (p.OrganizerUserId != userId) throw new CollabException(403, "Only the organizer can close the poll.");
        if (p.Status == "open") { p.Status = "closed"; p.ClosedDate = DateTime.UtcNow; await _db.SaveChangesAsync(ct); }
        return await GetPollAsync(companyId, userId, id, ct);
    }
}
