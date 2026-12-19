using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabException(int status, string message) : Exception(message) { public int Status { get; } = status; }

public sealed class CollabMeetingInput
{
    public string Title { get; set; } = "";
    public string? Agenda { get; set; }
    /// <summary>UTC start; empty = now (an instant meeting).</summary>
    public DateTime? StartsAt { get; set; }
    public int Minutes { get; set; } = 30;
    public string? TimeZone { get; set; }
    public List<string> Attendees { get; set; } = new();
    /// <summary>none, daily, weekdays, weekly, biweekly, monthly</summary>
    public string? Repeat { get; set; }
    /// <summary>How many occurrences (2–52)</summary>
    public int? RepeatCount { get; set; }
    /// <summary>A repeat rule (iCalendar RRULE subset, e.g. FREQ=MONTHLY;BYDAY=4SU;COUNT=6); wins over Repeat.</summary>
    public string? Rule { get; set; }
    /// <summary>Cancelling: "one" (this occurrence) or "all" (the rest of the series)</summary>
    public string? Scope { get; set; }
    /// <summary>Editing: true when Attendees (even empty) replaces the guest list.</summary>
    public bool ReplaceAttendees { get; set; }
}

/// <summary>
/// CollabIQ meetings: schedule → invite → join. The meeting is a ValuePulse record; the invite is a standard iCalendar
/// REQUEST sent by email (SMTP) and filed in the attendees' CalDAV calendars on the company's collaboration domain; the
/// room is a Jitsi Meet room. Locally: docker-mailserver, Radicale and Jitsi (local-dev/collab); in production the same
/// protocols reach mailcow/SOGo and a hosted Jitsi.
/// </summary>
public sealed class CollabService
{
    private static readonly Regex EmailRx = new(@"^[^@\s<>,;""]+@[^@\s<>,;""]+\.[^@\s<>,;""]+$|^[^@\s<>,;""]+@[A-Za-z0-9-]+$", RegexOptions.Compiled);
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<CollabService> _log;

    private readonly IServiceProvider _services;
    public CollabService(AppDbContext db, IConfiguration cfg, IHttpClientFactory http, ILogger<CollabService> log, IServiceProvider services)
    { _db = db; _cfg = cfg; _http = http; _log = log; _services = services; }

    private string? C(string key) => _cfg[$"Collab:{key}"];
    private string MailDomain => C("MailDomain") ?? "";
    public string MeetUrl => (C("MeetUrl") ?? "").TrimEnd('/');
    private bool Configured => !string.IsNullOrWhiteSpace(MeetUrl);

    public string JoinUrl(CollabMeetingDb m) => $"{MeetUrl}/{m.Room}";

    // ---- reading ----

    public async Task<object> StatusAsync(CancellationToken ct)
    {
        async Task<bool> Reach(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            try { using var r = await Client().GetAsync(url, ct); return (int)r.StatusCode < 500; } catch { return false; }
        }
        var smtp = false;
        if (!string.IsNullOrWhiteSpace(C("SmtpHost")))
        {
            try { using var s = await SmtpAsync(ct); smtp = s.IsAuthenticated; await s.DisconnectAsync(true, ct); }
            catch (Exception ex) { _log.LogWarning("CollabIQ SMTP check failed: {Message}", ex.Message); }
        }
        return new
        {
            configured = Configured,
            mail = smtp,
            calendar = await Reach(C("CalDavUrl")),
            meet = await Reach(MeetUrl),
            mailDomain = MailDomain,
            webmailUrl = C("WebmailUrl"),
            meetUrl = MeetUrl,
        };
    }

    public async Task<List<object>> ListAsync(long companyId, long userId, string? view, CancellationToken ct)
    {
        var emails = await EmailsAsync(companyId, userId, ct);
        var now = DateTime.UtcNow;
        var rows = await _db.CollabMeetings.Where(m => m.CompanyId == companyId).OrderBy(m => m.StartsAt).ToListAsync(ct);
        rows = rows.Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email))).ToList();
        rows = view switch
        {
            "past" => rows.Where(m => m.EndsAt < now || m.Status == "cancelled").OrderByDescending(m => m.StartsAt).Take(200).ToList(),
            _ => rows.Where(m => m.EndsAt >= now && m.Status != "cancelled").ToList(),
        };
        var names = await OrganizerNamesAsync(rows.Select(m => m.OrganizerUserId), ct);
        var own = await OrganizerEmailsAsync(companyId, rows.Select(m => m.OrganizerUserId), ct);
        return rows.Select(m => Dto(m, names, userId, own)).ToList();
    }

    public async Task<object> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var m = await FindAsync(companyId, id, ct);
        var names = await OrganizerNamesAsync(new[] { m.OrganizerUserId }, ct);
        return Dto(m, names, userId, await OrganizerEmailsAsync(companyId, new[] { m.OrganizerUserId }, ct));
    }

    /// <summary>The addresses that are "me": the ValuePulse login email and the CollabIQ mailbox.</summary>
    private async Task<HashSet<string>> EmailsAsync(long companyId, long userId, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var login = await _db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrEmpty(login)) set.Add(login.ToLowerInvariant());
        var box = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrEmpty(box)) set.Add(box.ToLowerInvariant());
        return set;
    }

    /// <summary>
    /// The calendar for a date range: CollabIQ meetings the user organizes or attends, plus any other events in the
    /// user's own CalDAV calendar (for example, accepted invites from outside, or events added in webmail).
    /// </summary>
    public async Task<object> CalendarAsync(long companyId, long userId, DateTime from, DateTime to, CancellationToken ct)
    {
        from = DateTime.SpecifyKind(from.ToUniversalTime(), DateTimeKind.Unspecified);
        to = DateTime.SpecifyKind(to.ToUniversalTime(), DateTimeKind.Unspecified);
        var emails = await EmailsAsync(companyId, userId, ct);
        var rows = await _db.CollabMeetings.Where(m => m.CompanyId == companyId && m.EndsAt > from && m.StartsAt < to).ToListAsync(ct);
        rows = rows.Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email))).ToList();
        var names = await OrganizerNamesAsync(rows.Select(m => m.OrganizerUserId), ct);
        var organizers = await OrganizerEmailsAsync(companyId, rows.Select(m => m.OrganizerUserId), ct);
        var events = rows.Select(m =>
        {
            var me = m.Attendees.FirstOrDefault(a => emails.Contains(a.Email));
            return (object)new
            {
                id = m.Id.ToString(), meetingId = (Guid?)m.Id, seriesId = m.SeriesId, repeat = RepeatLabel(m), title = m.Title, start = Utc0(m.StartsAt), end = Utc0(m.EndsAt),
                status = m.Status, joinUrl = JoinUrl(m), organizer = names.GetValueOrDefault(m.OrganizerUserId),
                isOrganizer = m.OrganizerUserId == userId, response = m.OrganizerUserId == userId ? "accepted" : me?.Status ?? "needs-action",
                attendees = Guests(m, organizers), agenda = m.Agenda, source = "collabiq",
            };
        }).ToList();
        var known = rows.Select(m => m.Uid).ToHashSet();
        var box = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        if (box != null)
        {
            try
            {
                foreach (var e in await CalDavEventsAsync(box.Split('@')[0].ToLowerInvariant(), from, to, ct))
                    // CollabIQ's own meetings (series, moved occurrences) come from the meeting records above
                    if (!known.Contains(e.Uid) && !e.Uid.EndsWith("@valuepulse.collabiq") && e.End > from && e.Start < to)
                        events.Add(new { id = e.Uid, meetingId = (Guid?)null, seriesId = (Guid?)null, repeat = (string?)null, title = e.Title, start = e.Start, end = e.End, status = "scheduled", joinUrl = e.Url, organizer = e.Organizer, isOrganizer = false, response = "accepted", attendees = new List<CollabAttendee>(), agenda = e.Description, source = "calendar" });
            }
            catch (Exception ex) { _log.LogWarning("CollabIQ calendar read failed: {Message}", ex.Message); }
        }
        return new { mailbox = box, events };
    }

    /// <summary>
    /// A colleague's calendar next to yours ("Search for people"): their CollabIQ meetings in the range. Meetings you're
    /// part of show their title; the others only show as busy.
    /// </summary>
    public async Task<object> PersonCalendarAsync(long companyId, long viewerId, long personId, DateTime from, DateTime to, CancellationToken ct)
    {
        if (!await _db.Users.AnyAsync(u => u.Id == personId && u.CompanyId == companyId, ct)) throw new CollabException(404, "Person not found.");
        from = DateTime.SpecifyKind(from.ToUniversalTime(), DateTimeKind.Unspecified);
        to = DateTime.SpecifyKind(to.ToUniversalTime(), DateTimeKind.Unspecified);
        var theirs = await EmailsAsync(companyId, personId, ct);
        var mine = await EmailsAsync(companyId, viewerId, ct);
        var rows = await _db.CollabMeetings.Where(m => m.CompanyId == companyId && m.Status != "cancelled" && m.EndsAt > from && m.StartsAt < to).ToListAsync(ct);
        rows = rows.Where(m => (m.OrganizerUserId == personId || m.Attendees.Any(a => theirs.Contains(a.Email) && a.Status != "declined"))).ToList();
        return rows.OrderBy(m => m.StartsAt).Select(m =>
        {
            var shared = m.OrganizerUserId == viewerId || m.Attendees.Any(a => mine.Contains(a.Email));
            return new { start = Utc0(m.StartsAt), end = Utc0(m.EndsAt), title = shared ? m.Title : "Busy", shared, meetingId = shared ? m.Id : (Guid?)null };
        }).ToList();
    }

    private sealed record CalEvent(string Uid, string Title, DateTime Start, DateTime End, string? Url, string? Organizer, string? Description);

    private async Task<List<CalEvent>> CalDavEventsAsync(string user, DateTime from, DateTime to, CancellationToken ct)
    {
        var baseUrl = (C("CalDavUrl") ?? "").TrimEnd('/');
        if (baseUrl.Length == 0) return new();
        var req = Req(new HttpMethod("REPORT"), $"{baseUrl}/{Uri.EscapeDataString(user)}/calendar/", "1");
        req.Content = new StringContent(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-query xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop><c:calendar-data/></d:prop>"
            + $"<c:filter><c:comp-filter name=\"VCALENDAR\"><c:comp-filter name=\"VEVENT\"><c:time-range start=\"{Utc(from)}\" end=\"{Utc(to)}\"/></c:comp-filter></c:comp-filter></c:filter></c:calendar-query>",
            Encoding.UTF8, "application/xml");
        using var r = await Client().SendAsync(req, ct);
        if (!r.IsSuccessStatusCode) return new();
        var xml = System.Xml.Linq.XDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        System.Xml.Linq.XNamespace cal = "urn:ietf:params:xml:ns:caldav";
        var list = new List<CalEvent>();
        foreach (var data in xml.Descendants(cal + "calendar-data"))
        {
            var ics = System.Text.RegularExpressions.Regex.Replace(data.Value, @"\r?\n[ \t]", "");
            string? V(string n) { var mm = System.Text.RegularExpressions.Regex.Match(ics, $@"^{n}(;[^:\r\n]*)?:(.*)$", System.Text.RegularExpressions.RegexOptions.Multiline); return mm.Success ? mm.Groups[2].Value.Trim().Replace("\\n", "\n").Replace("\\,", ",").Replace("\\;", ";") : null; }
            var start = CollabMailService.IcsDate(V("DTSTART")); var end = CollabMailService.IcsDate(V("DTEND")) ?? start?.AddHours(1);
            if (V("UID") is not { } uid || start == null) continue;
            list.Add(new CalEvent(uid, V("SUMMARY") ?? "(No title)", start.Value, end!.Value, V("URL") ?? V("LOCATION"), V("ORGANIZER")?.Replace("mailto:", ""), V("DESCRIPTION")));
        }
        return list;
    }

    /// <summary>An attendee accepts, declines or says maybe. The meeting record is the source of truth; the calendars get
    /// the new answer.</summary>
    public async Task<object> RespondAsync(long companyId, long userId, Guid id, string response, CancellationToken ct)
    {
        if (response is not ("accepted" or "declined" or "tentative")) throw new CollabException(400, "Answer accepted, declined or tentative.");
        var m = await FindAsync(companyId, id, ct);
        var emails = await EmailsAsync(companyId, userId, ct);
        var mine = m.Attendees.Where(a => emails.Contains(a.Email)).ToList();
        if (mine.Count == 0) throw new CollabException(403, "You're not invited to this meeting.");
        // an answer to a repeating meeting is for the whole series (as in Outlook and Google Calendar)
        var all = m.SeriesId is Guid sid ? await _db.CollabMeetings.Where(x => x.SeriesId == sid).ToListAsync(ct) : new List<CollabMeetingDb> { m };
        foreach (var x in all)
        {
            x.Attendees = x.Attendees.Select(a => emails.Contains(a.Email) ? new CollabAttendee { Email = a.Email, Name = a.Name, Status = response, Agent = a.Agent, AgentUserId = a.AgentUserId, JoinedAt = a.JoinedAt } : a).ToList();
            x.UpdatedDate = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        if (m.SeriesId is Guid master && m.Id != master) m = all.First(x => x.Id == master);
        try { await FileInCalendarsAsync(m, "REQUEST", await _db.Users.Where(u => u.Id == m.OrganizerUserId).Select(u => u.Name).FirstOrDefaultAsync(ct), ct); }
        catch (Exception ex) { _log.LogWarning("CollabIQ calendar update failed: {Message}", ex.Message); }
        return await GetAsync(companyId, userId, id, ct);
    }

    // ---- writing ----

    public async Task<object> CreateAsync(long companyId, long userId, CollabMeetingInput input, CancellationToken ct)
    {
        if (!Configured) throw new CollabException(409, "CollabIQ isn't set up: no video meeting server is configured.");
        var title = (input.Title ?? "").Trim();
        var instant = input.StartsAt == null;
        if (title.Length == 0) title = instant ? "Instant meeting" : throw new CollabException(400, "Give the meeting a title.");
        if (title.Length > 300) throw new CollabException(400, "The title is too long (300 characters at most).");
        var minutes = input.Minutes is >= 5 and <= 720 ? input.Minutes : throw new CollabException(400, "A meeting lasts 5 minutes to 12 hours.");
        var start = instant ? DateTime.UtcNow : DateTime.SpecifyKind(input.StartsAt!.Value.ToUniversalTime(), DateTimeKind.Utc);
        if (!instant && start < DateTime.UtcNow.AddMinutes(-5)) throw new CollabException(400, "The start time has already passed.");

        var attendees = new List<CollabAttendee>();
        // the organizer is already on the meeting: adding yourself as a guest would list you twice
        var own = await EmailsAsync(companyId, userId, ct);
        foreach (var raw in input.Attendees ?? new())
        {
            var (name, email) = ParseAddress(raw);
            if (email == null) throw new CollabException(400, $"\"{raw}\" isn't an email address.");
            if (own.Contains(email)) continue;
            if (attendees.All(a => a.Email != email)) attendees.Add(new CollabAttendee { Email = email, Name = name });
        }
        if (attendees.Count > 100) throw new CollabException(400, "Invite 100 people at most.");
        // AI agents never invite; people can invite agents, who accept by themselves
        var agentSvc = _services.GetRequiredService<CollabAgentService>();
        var acceptedAgents = await agentSvc.PrepareAsync(companyId, userId, attendees, ct);

        var m = new CollabMeetingDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, OrganizerUserId = userId,
            Title = title, Agenda = string.IsNullOrWhiteSpace(input.Agenda) ? null : input.Agenda.Trim(),
            StartsAt = start, EndsAt = start.AddMinutes(minutes), TimeZone = input.TimeZone,
            Room = RoomName(title), Uid = $"{Guid.NewGuid():N}@valuepulse.collabiq", Attendees = attendees,
        };
        _db.CollabMeetings.Add(m);
        // a repeating meeting: every occurrence is its own record (so it can move or be cancelled alone), the first
        // one carries the rule; guests get one invite for the series
        var rule = instant ? null : CollabRule.Parse(input.Rule ?? CollabRule.FromChoice(input.Repeat, input.RepeatCount));
        if (rule != null)
        {
            var tz = CollabRule.Zone(m.TimeZone);
            var all = rule.Expand(start, tz);
            if (all.Count == 0) throw new CollabException(400, "That repeat rule has no dates.");
            // the series starts on its first matching day (weekly on Monday, created on a Sunday → Monday)
            m.StartsAt = all[0];
            m.EndsAt = all[0].AddMinutes(minutes);
            m.SeriesId = m.Id;
            m.SeriesRule = rule.ToRRule(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(all[0], DateTimeKind.Unspecified), tz));
            m.OriginalStart = m.StartsAt;
            var local = m.Uid.Split('@')[0];
            var i = 1;
            foreach (var at in all.Skip(1))
            {
                _db.CollabMeetings.Add(new CollabMeetingDb
                {
                    Id = Guid.NewGuid(), CompanyId = companyId, OrganizerUserId = userId, Title = m.Title, Agenda = m.Agenda,
                    StartsAt = at, EndsAt = at.AddMinutes(minutes), TimeZone = m.TimeZone, Room = m.Room,
                    Uid = $"{local}-{i++}@valuepulse.collabiq", Attendees = attendees.Select(a => new CollabAttendee { Email = a.Email, Name = a.Name, Agent = a.Agent, AgentUserId = a.AgentUserId, Status = a.Agent ? a.Status : "needs-action" }).ToList(),
                    SeriesId = m.Id, SeriesRule = m.SeriesRule, OriginalStart = at, InviteLog = "Part of a repeating meeting.",
                });
            }
        }
        await _db.SaveChangesAsync(ct);
        await agentSvc.AuditAcceptedAsync(companyId, userId, m.Id, m.Title, acceptedAgents, ct);

        m.InviteLog = await DeliverAsync(m, "REQUEST", ct);
        m.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (_services.GetService<Agents.AgentEventService>() is { } agentEvents) await agentEvents.OnMeetingAsync(m);
        return await GetAsync(companyId, userId, m.Id, ct);
    }

    /// <summary>
    /// The meeting behind a video room (for the join page): the occurrence nearest to now when the room belongs to a
    /// series. Null when the room isn't a CollabIQ meeting the person may see.
    /// </summary>
    public async Task<object?> ByRoomAsync(long companyId, long userId, string room, CancellationToken ct)
    {
        var emails = await EmailsAsync(companyId, userId, ct);
        var rows = await _db.CollabMeetings.Where(m => m.CompanyId == companyId && m.Room == room && m.Status != "cancelled").ToListAsync(ct);
        rows = rows.Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => emails.Contains(a.Email))).ToList();
        var now = DateTime.UtcNow;
        var m = rows.OrderBy(x => x.EndsAt < now ? (now - x.EndsAt).TotalMinutes + 1e6 : Math.Abs((x.StartsAt - now).TotalMinutes)).FirstOrDefault();
        return m == null ? null : await GetAsync(companyId, userId, m.Id, ct);
    }

    /// <summary>
    /// "Prep me": what this meeting is about and what to bring — from the agenda, the notes and action items of earlier
    /// meetings in the series (or with the same name), the meeting's chat, and recent emails with the guests.
    /// </summary>
    public async Task<object> BriefAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var m = await FindAsync(companyId, id, ct);
        var emails = await EmailsAsync(companyId, userId, ct);
        if (m.OrganizerUserId != userId && !m.Attendees.Any(a => emails.Contains(a.Email))) throw new CollabException(403, "You're not invited to this meeting.");
        var me = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var organizer = await _db.Users.Where(u => u.Id == m.OrganizerUserId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var sources = new List<string>();
        // earlier meetings like this one, and what came out of them
        var title = m.Title.ToLower();
        var earlier = await _db.CollabMeetings.Where(x => x.CompanyId == companyId && x.Id != m.Id && x.StartsAt < m.StartsAt
                && ((m.SeriesId != null && x.SeriesId == m.SeriesId) || x.Title.ToLower() == title)).Select(x => x.Id).ToListAsync(ct);
        var notes = await _db.CollabRecordings.Where(r => r.MeetingId != null && (earlier.Contains(r.MeetingId.Value) || r.MeetingId == m.Id) && r.Summary != null)
            .OrderByDescending(r => r.StartedAt).Take(3).Select(r => new { r.Id, r.StartedAt, r.Summary, r.NotesJson }).ToListAsync(ct);
        // skipped (trimmed) ranges never reach the brief: a trimmed recording contributes only the summary written from
        // its trimmed transcript, and nothing at all while that is not (yet) available
        var noteIds = notes.Select(n => n.Id).ToList();
        var noteCuts = await CollabTrims.ForAsync(_db, noteIds, ct);
        var trimSummaries = await _db.CollabRecordingTrimSummaries.AsNoTracking().Where(x => noteIds.Contains(x.RecordingId)).ToDictionaryAsync(x => x.RecordingId, ct);
        var usable = new List<(DateTime StartedAt, string? Summary, string? NotesJson)>();
        foreach (var n in notes)
        {
            if (!noteCuts.TryGetValue(n.Id, out var cut) || cut.Count == 0) usable.Add((n.StartedAt, n.Summary, n.NotesJson));
            else if (trimSummaries.TryGetValue(n.Id, out var t) && t.TrimKey == CollabTrims.Key(cut) && !string.IsNullOrWhiteSpace(t.Summary))
                usable.Add((n.StartedAt, t.Summary, t.NotesJson));
        }
        foreach (var n in usable)
            sources.Add($"Notes from {n.StartedAt:MMM d}: {CollabAi.Clip(n.Summary, 700)}{(n.NotesJson != null ? " Action items: " + CollabAi.Clip(System.Text.RegularExpressions.Regex.Match(n.NotesJson, "\"actionItems\":\\[.*?\\]").Value, 700) : "")}");
        // the meeting's chat
        var channel = await _db.CollabChannels.Where(c => c.MeetingId == m.Id || (m.SeriesId != null && c.MeetingId == m.SeriesId)).Select(c => c.Id).FirstOrDefaultAsync(ct);
        if (channel != Guid.Empty)
        {
            var msgs = await _db.CollabMessages.Where(x => x.ChannelId == channel && !x.Deleted).OrderByDescending(x => x.Id).Take(25).ToListAsync(ct);
            var ids = msgs.Select(x => x.UserId).Distinct().ToList();
            var names = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
            foreach (var x in msgs.AsEnumerable().Reverse()) sources.Add($"Meeting chat {x.CreatedAt:MMM d} {names.GetValueOrDefault(x.UserId)}: {CollabAi.Clip(x.Body, 300)}");
        }
        // recent emails with the guests
        try
        {
            var mail = _services.GetRequiredService<CollabMailService>();
            sources.AddRange(await mail.RecentWithAsync(companyId, userId, m.Attendees.Select(a => a.Email), 21, ct));
        }
        catch (Exception ex) { _log.LogInformation("CollabIQ brief: no mail context ({Message})", ex.Message); }

        var sb = new System.Text.StringBuilder(CollabAi.Voice);
        sb.AppendLine($"\nPrepare {me} for this meeting.");
        sb.AppendLine("Shape: {\"summary\": \"what the meeting is for and where things stand, 2 sentences\", \"prep\": [\"what to prepare or decide, 2-4 items\"], \"openItems\": [{\"task\": \"…\", \"owner\": \"name or null\"}], \"questions\": [\"good questions to raise\"], \"context\": [{\"kind\": \"email|chat|notes\", \"title\": \"short\", \"detail\": \"one line\"}]}");
        sb.AppendLine("If there is little material, say so in the summary and keep the lists short; don't pad.");
        sb.AppendLine($"\nMeeting: {m.Title}\nWhen: {When(m)}\nOrganizer: {organizer}\nGuests: {string.Join(", ", m.Attendees.Select(a => a.Name ?? a.Email))}\nAgenda: {m.Agenda ?? "(none)"}");
        if (sources.Count > 0) sb.AppendLine("\nMaterial:\n" + string.Join("\n", sources));
        var json = await CollabAi.JsonAsync(_services, companyId, userId, sb.ToString(), 2200, ct);
        return new { brief = json, sources = new { notes = usable.Count, chat = sources.Count(x => x.StartsWith("Meeting chat")), emails = sources.Count(x => x.StartsWith("Email")) } };
    }

    /// <summary>"Let PulseIQ take notes": who gets them, in which language, and whether it starts by itself — for
    /// this meeting, and with <paramref name="future"/> for the series' later instances.</summary>
    public async Task<object> NotesSettingsAsync(long companyId, long userId, Guid id, bool autoNotes, string? notesTo, string? language, bool future, CancellationToken ct)
    {
        var m = await FindAsync(companyId, id, ct);
        if (m.OrganizerUserId != userId) throw new CollabException(403, "Only the organizer can change the meeting's note taking.");
        var to = notesTo is "me" or "host" or "everyone" ? notesTo : "me";
        var lang = string.IsNullOrWhiteSpace(language) ? null : language.Trim().ToLowerInvariant()[..Math.Min(language.Trim().Length, 16)];
        var targets = new List<CollabMeetingDb> { m };
        if (future && m.SeriesId is Guid sid)
            targets.AddRange(await _db.CollabMeetings.Where(x => x.SeriesId == sid && x.Id != m.Id && x.StartsAt >= m.StartsAt).ToListAsync(ct));
        foreach (var x in targets) { x.AutoNotes = autoNotes; x.NotesTo = to; x.NotesLanguage = lang; }
        await _db.SaveChangesAsync(ct);
        return new { ok = true, updated = targets.Count };
    }

    /// <summary>The organizer changes the meeting (title, agenda, time, guests): everyone gets the updated invite,
    /// removed guests a cancellation, and the calendars move.</summary>
    public async Task<object> UpdateAsync(long companyId, long userId, Guid id, CollabMeetingInput input, CancellationToken ct)
    {
        var m = await FindAsync(companyId, id, ct);
        if (m.OrganizerUserId != userId) throw new CollabException(403, "Only the organizer can change the meeting.");
        if (m.Status == "cancelled") throw new CollabException(409, "The meeting was cancelled.");
        if (!string.IsNullOrWhiteSpace(input.Title)) m.Title = input.Title.Trim().Length > 300 ? input.Title.Trim()[..300] : input.Title.Trim();
        if (input.Agenda != null) m.Agenda = string.IsNullOrWhiteSpace(input.Agenda) ? null : input.Agenda.Trim();
        if (input.StartsAt is DateTime start)
        {
            var minutes = input.Minutes is >= 5 and <= 720 ? input.Minutes : (int)(m.EndsAt - m.StartsAt).TotalMinutes;
            m.StartsAt = DateTime.SpecifyKind(start.ToUniversalTime(), DateTimeKind.Utc);
            m.EndsAt = m.StartsAt.AddMinutes(minutes);
            // a ceremony starts when its event says; OriginalStart keeps the repeat's usual time for the days after
            var ceremony = await _db.CollabCeremonies.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.MeetingId == m.Id && x.Status == "scheduled", ct);
            if (ceremony != null && ceremony.StartsAt != m.StartsAt)
            {
                m.OriginalStart ??= ceremony.StartsAt;
                ceremony.StartsAt = m.StartsAt;
            }
        }
        else if (input.Minutes is >= 5 and <= 720) m.EndsAt = m.StartsAt.AddMinutes(input.Minutes);
        var removed = new List<CollabAttendee>();
        var agentSvc = _services.GetRequiredService<CollabAgentService>();
        var acceptedAgents = new List<(long Id, string Name)>();
        if (input.Attendees is { Count: > 0 } || input.ReplaceAttendees)
        {
            var next = new List<CollabAttendee>();
            var own = await EmailsAsync(companyId, userId, ct);
            foreach (var raw in input.Attendees ?? new())
            {
                var (name, email) = ParseAddress(raw);
                if (email == null) throw new CollabException(400, $"\"{raw}\" isn't an email address.");
                if (own.Contains(email)) continue; // the organizer isn't their own guest
                if (next.All(a => a.Email != email)) next.Add(m.Attendees.FirstOrDefault(a => a.Email == email) ?? new CollabAttendee { Email = email, Name = name });
            }
            acceptedAgents = await agentSvc.PrepareAsync(companyId, userId, next, ct);
            removed = m.Attendees.Where(a => next.All(n => n.Email != a.Email) && !own.Contains(a.Email)).ToList();
            m.Attendees = next;
        }
        m.Sequence++;
        m.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await agentSvc.AuditAcceptedAsync(companyId, userId, m.Id, m.Title, acceptedAgents, ct);
        if (_services.GetService<Agents.AgentEventService>() is { } agentEvents) await agentEvents.OnMeetingAsync(m);
        if (m.SeriesId is Guid series)
        {
            // one occurrence changed: guests get an update for that date only; calendars skip it in the series and
            // show the moved one on its own
            var master = await _db.CollabMeetings.FirstAsync(x => x.Id == series, ct);
            master.Sequence++;
            AddExDate(master, m.OriginalStart ?? m.StartsAt);
            var organizer = await _db.Users.Where(u => u.Id == m.OrganizerUserId).Select(u => new { u.Name, u.Email }).FirstOrDefaultAsync(ct);
            var one = new List<string>();
            m.IcsUid = master.Uid;
            m.IcsRecurrenceId = m.OriginalStart ?? m.StartsAt;
            m.Sequence = master.Sequence;
            try { if (m.Attendees.Count > 0) one.Add(await SendInviteAsync(m, "REQUEST", organizer?.Name, organizer?.Email, ct, true)); } catch (Exception ex) { one.Add($"Email not sent: {ex.Message}"); }
            m.IcsUid = null;
            m.IcsRecurrenceId = null;
            try
            {
                await FileInCalendarsAsync(master, "REQUEST", organizer?.Name, ct);
                var standalone = new CollabMeetingDb { Id = m.Id, CompanyId = m.CompanyId, OrganizerUserId = m.OrganizerUserId, Title = m.Title, Agenda = m.Agenda, StartsAt = m.StartsAt, EndsAt = m.EndsAt, Room = m.Room, Uid = $"{m.Id:N}@valuepulse.collabiq", Sequence = m.Sequence, Attendees = m.Attendees, TimeZone = m.TimeZone };
                one.Add(await FileInCalendarsAsync(standalone, "REQUEST", organizer?.Name, ct));
            }
            catch (Exception ex) { _log.LogWarning("CollabIQ calendar update failed: {Message}", ex.Message); }
            m.InviteLog = string.Join(" ", one.Where(x => x.Length > 0));
            await _db.SaveChangesAsync(ct);
            return await GetAsync(companyId, userId, id, ct);
        }
        var log = await DeliverAsync(m, "REQUEST", ct, updated: true);
        if (removed.Count > 0)
        {
            var gone = new CollabMeetingDb { Id = m.Id, CompanyId = m.CompanyId, OrganizerUserId = m.OrganizerUserId, Title = m.Title, StartsAt = m.StartsAt, EndsAt = m.EndsAt, Room = m.Room, Uid = m.Uid, Sequence = m.Sequence, Attendees = removed, TimeZone = m.TimeZone };
            try { await SendInviteAsync(gone, "CANCEL", null, null, ct); } catch (Exception ex) { _log.LogWarning("CollabIQ removal notice failed: {Message}", ex.Message); }
        }
        m.InviteLog = log;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(companyId, userId, id, ct);
    }

    public async Task<object> CancelAsync(long companyId, long userId, Guid id, CancellationToken ct, string? scope = null)
    {
        var m = await FindAsync(companyId, id, ct);
        if (m.OrganizerUserId != userId) throw new CollabException(403, "Only the organizer can cancel the meeting.");
        if (m.Status == "cancelled") return await GetAsync(companyId, userId, id, ct);
        if (m.SeriesId is Guid series)
        {
            var master = await _db.CollabMeetings.FirstAsync(x => x.Id == series, ct);
            if (scope == "all")
            {
                // the series ends: this and every later occurrence; guests get one cancellation for the series
                foreach (var x in await _db.CollabMeetings.Where(x => x.SeriesId == series && x.StartsAt >= m.StartsAt && x.Status != "cancelled").ToListAsync(ct))
                { x.Status = "cancelled"; x.UpdatedDate = DateTime.UtcNow; }
                master.Sequence++;
                var earlier = await _db.CollabMeetings.AnyAsync(x => x.SeriesId == series && x.StartsAt < m.StartsAt && x.Status != "cancelled", ct);
                if (earlier)
                {
                    // past occurrences stay: the rule ends before this one
                    master.SeriesRule = System.Text.RegularExpressions.Regex.Replace(master.SeriesRule ?? "", @";(COUNT|UNTIL)=[^;]+", "") + $";UNTIL={Utc(m.StartsAt.AddSeconds(-1))}";
                    master.InviteLog = await DeliverAsync(master, "REQUEST", ct, updated: true);
                }
                else master.InviteLog = await DeliverAsync(master, "CANCEL", ct);
                await _db.SaveChangesAsync(ct);
                if (!earlier) await RemoveAgentInvitesAsync(companyId, await _db.CollabMeetings.Where(x => x.SeriesId == series || x.Id == series).Select(x => x.Id).ToListAsync(ct));
                return await GetAsync(companyId, userId, id, ct);
            }
            // just this occurrence: a cancellation for that date, and the series skips it
            m.Status = "cancelled";
            m.UpdatedDate = DateTime.UtcNow;
            master.Sequence++;
            AddExDate(master, m.OriginalStart ?? m.StartsAt);
            m.IcsUid = master.Uid;
            m.IcsRecurrenceId = m.OriginalStart ?? m.StartsAt;
            m.Sequence = master.Sequence;
            var organizer = await _db.Users.Where(u => u.Id == m.OrganizerUserId).Select(u => new { u.Name, u.Email }).FirstOrDefaultAsync(ct);
            try { m.InviteLog = m.Attendees.Count > 0 ? await SendInviteAsync(m, "CANCEL", organizer?.Name, organizer?.Email, ct) : ""; } catch (Exception ex) { m.InviteLog = $"Email not sent: {ex.Message}"; }
            try { await FileInCalendarsAsync(master, "REQUEST", organizer?.Name, ct); } catch (Exception ex) { _log.LogWarning("CollabIQ calendar update failed: {Message}", ex.Message); }
            await _db.SaveChangesAsync(ct);
            return await GetAsync(companyId, userId, id, ct);
        }
        m.Status = "cancelled";
        m.Sequence++;
        m.InviteLog = await DeliverAsync(m, "CANCEL", ct);
        m.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await RemoveAgentInvitesAsync(companyId, new() { m.Id });
        return await GetAsync(companyId, userId, id, ct);
    }

    /// <summary>A cancelled meeting's invitations leave the agents' queues.</summary>
    private async Task RemoveAgentInvitesAsync(long companyId, List<Guid> meetings)
    {
        if (_services.GetService<Agents.AgentEventService>() is not { } agentEvents) return;
        foreach (var meeting in meetings) await agentEvents.OnSourceRemovedAsync(companyId, "meeting", meeting.ToString());
    }

    // ---- delivery: email (iTIP over iMIP) and CalDAV ----

    private async Task<string> DeliverAsync(CollabMeetingDb m, string method, CancellationToken ct, bool updated = false)
    {
        var organizer = await _db.Users.Where(u => u.Id == m.OrganizerUserId).Select(u => new { u.Name, u.Email }).FirstOrDefaultAsync(ct);
        var log = new List<string>();
        if (m.Attendees.Count > 0)
        {
            try { log.Add(await SendInviteAsync(m, method, organizer?.Name, organizer?.Email, ct, updated)); }
            catch (Exception ex) { _log.LogWarning(ex, "CollabIQ invite email failed"); log.Add($"Email not sent: {ex.Message}"); }
        }
        try { log.Add(await FileInCalendarsAsync(m, method, organizer?.Name, ct)); }
        catch (Exception ex) { _log.LogWarning(ex, "CollabIQ calendar filing failed"); log.Add($"Calendars not updated: {ex.Message}"); }
        return string.Join(" ", log.Where(s => s.Length > 0));
    }

    private bool Local(string email) => MailDomain.Length > 0 && email.EndsWith("@" + MailDomain, StringComparison.OrdinalIgnoreCase);
    /// <summary>Locally only mailboxes on the collaboration domain can receive mail (no outbound relay).</summary>
    private bool CanDeliver(string email) => Local(email) || string.Equals(C("DeliverExternal"), "true", StringComparison.OrdinalIgnoreCase);

    private async Task<string> SendInviteAsync(CollabMeetingDb m, string method, string? organizerName, string? organizerEmail, CancellationToken ct, bool updated = false)
    {
        var to = m.Attendees.Where(a => CanDeliver(a.Email)).ToList();
        // AI agents get the invite in their own calendar, not by email: they are not outside guests
        var skipped = m.Attendees.Count(a => !a.Agent && !CanDeliver(a.Email));
        if (to.Count == 0 && skipped == 0) return "";
        if (to.Count == 0) return $"No email sent: {skipped} address(es) are outside {MailDomain}, and this server doesn't send outside it.";

        var sender = C("SmtpUser") ?? $"collab@{MailDomain}";
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress($"{organizerName ?? "ValuePulse"} via CollabIQ", sender));
        if (!string.IsNullOrWhiteSpace(organizerEmail)) msg.ReplyTo.Add(new MailboxAddress(organizerName, organizerEmail));
        foreach (var a in to) msg.To.Add(new MailboxAddress(a.Name ?? "", a.Email));
        msg.Subject = (method == "CANCEL" ? "Cancelled: " : updated ? "Updated invitation: " : "Invitation: ") + m.Title + " @ " + When(m);

        var join = JoinUrl(m);
        var text = method == "CANCEL"
            ? $"{organizerName ?? "The organizer"} cancelled this meeting.\n\n{m.Title}\n{When(m)}\n"
            : $"{organizerName ?? "Someone"} invited you to a meeting.\n\n{m.Title}\n{When(m)}\n\nJoin: {join}\n" + (m.Agenda is { } ag ? $"\nAgenda:\n{ag}\n" : "");
        var html = method == "CANCEL"
            ? $"<p>{H(organizerName ?? "The organizer")} cancelled this meeting.</p><p><b>{H(m.Title)}</b><br>{H(When(m))}</p>"
            : $"<p>{H(organizerName ?? "Someone")} invited you to a meeting.</p><p><b>{H(m.Title)}</b><br>{H(When(m))}</p>"
              + $"<p><a href=\"{H(join)}\" style=\"display:inline-block;padding:10px 18px;background:#4338ca;color:#fff;border-radius:8px;text-decoration:none\">Join meeting</a></p>"
              + (m.Agenda is { } ag2 ? $"<p><b>Agenda</b><br>{H(ag2).Replace("\n", "<br>")}</p>" : "")
              + "<p style=\"color:#666;font-size:12px\">Sent with CollabIQ by ValuePulse</p>";

        var ics = Ics(m, method, organizerName, true);
        var alt = new MultipartAlternative
        {
            new TextPart("plain") { Text = text },
            new TextPart("html") { Text = html },
        };
        var cal = new TextPart("calendar") { Text = ics, ContentTransferEncoding = ContentEncoding.Base64 };
        cal.ContentType.Parameters.Add("method", method);
        cal.ContentType.Charset = "utf-8";
        alt.Add(cal);
        var file = new MimePart("application", "ics")
        {
            Content = new MimeContent(new MemoryStream(Encoding.UTF8.GetBytes(ics))),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = method == "CANCEL" ? "cancel.ics" : "invite.ics",
        };
        msg.Body = new Multipart("mixed") { alt, file };

        using var smtp = await SmtpAsync(ct);
        await smtp.SendAsync(msg, ct);
        await smtp.DisconnectAsync(true, ct);
        return $"Email sent to {to.Count}." + (skipped > 0 ? $" {skipped} address(es) outside {MailDomain} weren't emailed (no outbound relay)." : "");
    }

    private async Task<SmtpClient> SmtpAsync(CancellationToken ct)
    {
        var smtp = new SmtpClient { Timeout = 15000 };
        if (TrustLocal)
        {
            // local self-signed certificate only: accept it, and don't wait on a revocation check it can't answer
            smtp.ServerCertificateValidationCallback = (_, _, _, _) => true;
            smtp.CheckCertificateRevocation = false;
        }
        await smtp.ConnectAsync(C("SmtpHost"), int.TryParse(C("SmtpPort"), out var port) ? port : 587, SecureSocketOptions.StartTls, ct);
        if (!string.IsNullOrEmpty(C("SmtpUser"))) await smtp.AuthenticateAsync(C("SmtpUser"), C("SmtpPassword"), ct);
        return smtp;
    }

    /// <summary>File the event in the service calendar and each attendee's calendar on the collaboration domain.</summary>
    private async Task<string> FileInCalendarsAsync(CollabMeetingDb m, string method, string? organizerName, CancellationToken ct)
    {
        var baseUrl = (C("CalDavUrl") ?? "").TrimEnd('/');
        if (baseUrl.Length == 0) return "";
        var users = new List<string> { C("CalDavUser") ?? "collab" };
        users.AddRange(m.Attendees.Where(a => Local(a.Email)).Select(a => a.Email.Split('@')[0].ToLowerInvariant()));
        var own = await _db.CollabMailboxes.Where(x => x.UserId == m.OrganizerUserId && x.CompanyId == m.CompanyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        if (own != null) users.Add(own.Split('@')[0].ToLowerInvariant());
        users = users.Distinct().ToList();
        var http = Client();
        var body = Ics(m, method, organizerName, false);
        var ok = 0;
        foreach (var user in users)
        {
            var cal = $"{baseUrl}/{Uri.EscapeDataString(user)}/calendar/";
            var item = cal + Uri.EscapeDataString(m.Uid.Split('@')[0]) + ".ics";
            if (method == "CANCEL")
            {
                using var del = await http.SendAsync(Req(HttpMethod.Delete, item), ct);
                if (del.IsSuccessStatusCode || del.StatusCode == HttpStatusCode.NotFound) ok++;
                continue;
            }
            await EnsureCalendarAsync(http, baseUrl, user, ct);
            var put = Req(HttpMethod.Put, item);
            put.Content = new StringContent(body, Encoding.UTF8);
            put.Content.Headers.ContentType = new MediaTypeHeaderValue("text/calendar") { CharSet = "utf-8" };
            using var r = await http.SendAsync(put, ct);
            if (r.IsSuccessStatusCode) ok++;
            // the calendar name is an email's local part: log the meeting, not the person (personal data in logs)
            else _log.LogWarning("CollabIQ CalDAV PUT for meeting {Meeting} failed for one calendar: {Status}", m.Id, (int)r.StatusCode);
        }
        return method == "CANCEL" ? $"Removed from {ok} calendar(s)." : $"Added to {ok} calendar(s).";
    }

    private async Task EnsureCalendarAsync(HttpClient http, string baseUrl, string user, CancellationToken ct)
    {
        var principal = $"{baseUrl}/{Uri.EscapeDataString(user)}/";
        using (var head = await http.SendAsync(Req(new HttpMethod("PROPFIND"), principal + "calendar/", "0"), ct))
            if (head.IsSuccessStatusCode) return;
        using (await http.SendAsync(Req(new HttpMethod("MKCOL"), principal), ct)) { }
        var mk = Req(new HttpMethod("MKCALENDAR"), principal + "calendar/");
        mk.Content = new StringContent(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><C:mkcalendar xmlns:D=\"DAV:\" xmlns:C=\"urn:ietf:params:xml:ns:caldav\"><D:set><D:prop><D:displayname>Calendar</D:displayname></D:prop></D:set></C:mkcalendar>",
            Encoding.UTF8, "application/xml");
        using (await http.SendAsync(mk, ct)) { }
    }

    private HttpRequestMessage Req(HttpMethod method, string url, string? depth = null)
    {
        var r = new HttpRequestMessage(method, url);
        r.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{C("CalDavUser")}:{C("CalDavPassword")}")));
        if (depth != null) r.Headers.Add("Depth", depth);
        return r;
    }

    private bool TrustLocal => string.Equals(C("TrustLocalCertificates"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Local development only (TrustLocalCertificates): the Jitsi and mail certificates are self-signed.</summary>
    private static readonly HttpClient LocalClient = new(new SocketsHttpHandler
    {
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
    }) { Timeout = TimeSpan.FromSeconds(10) };

    private HttpClient Client()
    {
        if (TrustLocal) return LocalClient;
        var c = _http.CreateClient("collab");
        c.Timeout = TimeSpan.FromSeconds(10);
        return c;
    }

    // ---- iCalendar (RFC 5545 / 5546) ----

    internal string Ics(CollabMeetingDb m, string method, string? organizerName, bool withMethod)
    {
        var join = JoinUrl(m);
        var sender = C("SmtpUser") ?? $"collab@{MailDomain}";
        var lines = new List<string> { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//ValuePulse//CollabIQ//EN", "CALSCALE:GREGORIAN" };
        if (withMethod) lines.Add("METHOD:" + method);
        // a series is written in its own time zone, so "10:00 every Monday" stays 10:00 after daylight saving changes
        var tz = CollabRule.Zone(m.TimeZone);
        var zoned = (m.SeriesRule != null || m.IcsRecurrenceId != null) && tz.Id != TimeZoneInfo.Utc.Id;
        string At(string name, DateTime utc) => zoned
            ? $"{name};TZID={tz.Id}:{TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), tz):yyyyMMdd'T'HHmmss}"
            : $"{name}:{Utc(utc)}";
        if (zoned) lines.AddRange(CollabRule.VTimeZone(tz, Utc0(m.StartsAt).Year));
        lines.AddRange(new[]
        {
            "BEGIN:VEVENT",
            "UID:" + (m.IcsUid ?? m.Uid),
            "DTSTAMP:" + Utc(DateTime.UtcNow),
            At("DTSTART", m.StartsAt),
            At("DTEND", m.EndsAt),
            "SEQUENCE:" + m.Sequence,
            "STATUS:" + (method == "CANCEL" ? "CANCELLED" : "CONFIRMED"),
            "SUMMARY:" + Esc(m.Title),
            "LOCATION:" + Esc(join),
            "URL:" + join,
            "DESCRIPTION:" + Esc($"Join: {join}" + (m.Agenda is { } agenda ? $"\n\n{agenda}" : "")),
            $"ORGANIZER;CN={Param(organizerName ?? "ValuePulse")}:mailto:{sender}",
        });
        if (m.IcsRecurrenceId is DateTime rid) lines.Add(At("RECURRENCE-ID", rid));
        else if (m.SeriesRule != null)
        {
            lines.Add("RRULE:" + m.SeriesRule);
            foreach (var x in (m.SeriesExDates ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (DateTime.TryParseExact(x, "yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var ex))
                    lines.Add(At("EXDATE", DateTime.SpecifyKind(ex, DateTimeKind.Unspecified)));
        }
        foreach (var a in m.Attendees)
            lines.Add($"ATTENDEE;CN={Param(a.Name ?? a.Email)};ROLE=REQ-PARTICIPANT;PARTSTAT={a.Status.ToUpperInvariant()};RSVP=TRUE:mailto:{a.Email}");
        if (method != "CANCEL")
            lines.AddRange(new[] { "BEGIN:VALARM", "ACTION:DISPLAY", "DESCRIPTION:" + Esc(m.Title), "TRIGGER:-PT10M", "END:VALARM" });
        lines.AddRange(new[] { "END:VEVENT", "END:VCALENDAR" });
        return string.Concat(lines.Select(l => Fold(l) + "\r\n"));
    }

    private static string Utc(DateTime d) => Utc0(d).ToString("yyyyMMdd'T'HHmmss'Z'");

    private static void AddExDate(CollabMeetingDb master, DateTime at)
    {
        var list = (master.SeriesExDates ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var stamp = Utc(at);
        if (!list.Contains(stamp)) list.Add(stamp);
        master.SeriesExDates = string.Join(",", list);
    }

    /// <summary>"Weekly on Monday", "Monthly on the fourth Sunday" … for a series</summary>
    private static string? RepeatLabel(CollabMeetingDb m)
    {
        if (m.SeriesRule == null) return null;
        try
        {
            var tz = CollabRule.Zone(m.TimeZone);
            return CollabRule.Parse(m.SeriesRule)?.Label(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(m.StartsAt, DateTimeKind.Unspecified), tz));
        }
        catch { return "Repeats"; }
    }
    internal static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\n").Replace("\n", "\\n");
    private static string Param(string s) => "\"" + s.Replace("\"", "'") + "\"";

    /// <summary>Lines longer than 75 octets continue on the next line after CRLF + space, never inside a UTF-8 character.</summary>
    internal static string Fold(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        if (bytes.Length <= 75) return line;
        var sb = new StringBuilder();
        int start = 0, limit = 75;
        while (start < bytes.Length)
        {
            var end = Math.Min(start + limit, bytes.Length);
            while (end < bytes.Length && (bytes[end] & 0xC0) == 0x80) end--;
            if (sb.Length > 0) sb.Append("\r\n ");
            sb.Append(Encoding.UTF8.GetString(bytes, start, end - start));
            start = end;
            limit = 74;
        }
        return sb.ToString();
    }

    // ---- helpers ----

    internal static (string? name, string? email) ParseAddress(string raw)
    {
        var s = (raw ?? "").Trim();
        string? name = null;
        var lt = s.LastIndexOf('<');
        if (lt >= 0 && s.EndsWith('>')) { name = s[..lt].Trim().Trim('"'); s = s[(lt + 1)..^1].Trim(); }
        s = s.ToLowerInvariant();
        return EmailRx.IsMatch(s) ? (string.IsNullOrEmpty(name) ? null : name, s) : (null, null);
    }

    internal static string RoomName(string title)
    {
        var slug = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        const string abc = "abcdefghijkmnpqrstuvwxyz23456789";
        var rnd = string.Concat(RandomNumberGenerator.GetBytes(12).Select(b => abc[b % abc.Length]));
        return (slug.Length > 0 ? slug + "-" : "meeting-") + rnd;
    }

    private static string When(CollabMeetingDb m)
    {
        TimeZoneInfo tz;
        try { tz = string.IsNullOrWhiteSpace(m.TimeZone) ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(m.TimeZone); }
        catch { tz = TimeZoneInfo.Utc; }
        var s = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(m.StartsAt, DateTimeKind.Unspecified), tz);
        var e = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(m.EndsAt, DateTimeKind.Unspecified), tz);
        return $"{s:ddd d MMM yyyy, HH:mm}–{e:HH:mm} ({(tz == TimeZoneInfo.Utc ? "UTC" : m.TimeZone)})";
    }

    private static string H(string s) => WebUtility.HtmlEncode(s);

    private async Task<CollabMeetingDb> FindAsync(long companyId, Guid id, CancellationToken ct) =>
        await _db.CollabMeetings.FirstOrDefaultAsync(m => m.Id == id && m.CompanyId == companyId, ct)
        ?? throw new CollabException(404, "Meeting not found.");

    private async Task<Dictionary<long, string>> OrganizerNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        return await _db.Users.Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
    }

    /// <summary>The addresses of each organizer (login and CollabIQ mailbox), to tell them apart from guests.</summary>
    private async Task<Dictionary<long, HashSet<string>>> OrganizerEmailsAsync(long companyId, IEnumerable<long> ids, CancellationToken ct)
    {
        var map = new Dictionary<long, HashSet<string>>();
        foreach (var id in ids.Distinct()) map[id] = await EmailsAsync(companyId, id, ct);
        return map;
    }

    /// <summary>
    /// The guests without the organizer: meetings saved before self-invites were dropped at create time still list
    /// the organizer as a guest, which showed them twice ("You · Organizer" and again as "Awaiting").
    /// </summary>
    private static List<CollabAttendee> Guests(CollabMeetingDb m, Dictionary<long, HashSet<string>>? organizers) =>
        organizers != null && organizers.TryGetValue(m.OrganizerUserId, out var own) && own.Count > 0
            ? m.Attendees.Where(a => a.Email == null || !own.Contains(a.Email)).ToList()
            : m.Attendees;

    private object Dto(CollabMeetingDb m, Dictionary<long, string> names, long userId, Dictionary<long, HashSet<string>>? organizers = null) => new
    {
        // stored as UTC in "timestamp without time zone" (legacy Npgsql timestamps): say so, or browsers read local time
        id = m.Id, title = m.Title, agenda = m.Agenda, startsAt = Utc0(m.StartsAt), endsAt = Utc0(m.EndsAt), timeZone = m.TimeZone,
        status = m.Status, joinUrl = JoinUrl(m), room = m.Room,
        organizer = names.GetValueOrDefault(m.OrganizerUserId), isOrganizer = m.OrganizerUserId == userId,
        attendees = Guests(m, organizers), inviteLog = m.InviteLog, createdDate = Utc0(m.CreatedDate),
        seriesId = m.SeriesId, repeat = RepeatLabel(m),
        autoNotes = m.AutoNotes, notesTo = m.NotesTo ?? "me", notesLanguage = m.NotesLanguage ?? "",
    };

    private static DateTime Utc0(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
}
