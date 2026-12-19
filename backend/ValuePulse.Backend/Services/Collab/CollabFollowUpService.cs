using Hangfire;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabRemindInput
{
    /// <summary>1h, tomorrow, nextweek, or custom (then At)</summary>
    public string Preset { get; set; } = "";
    public DateTime? At { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class CollabScheduleInput
{
    public string Body { get; set; } = "";
    public string Preset { get; set; } = "custom";
    public DateTime? At { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class ChatDraftInput { public string Body { get; set; } = ""; }

/// <summary>
/// Chat follow-ups, private to each person: save for later, reminders, mark unread, scheduled messages and drafts
/// that follow the person to another browser. Every timed item is a delayed job on the existing Hangfire server; the
/// database row is the source of truth and a job (or a later sweep) first claims the row, so nothing fires twice,
/// including when the service restarts or a job runs again.
/// </summary>
public class CollabFollowUpService
{
    private readonly AppDbContext _db;
    private readonly CollabChatService _chat;
    private readonly IHubContext<CollabHub> _hub;
    private readonly IBackgroundJobClient? _jobs;

    public CollabFollowUpService(AppDbContext db, CollabChatService chat, IHubContext<CollabHub> hub, IBackgroundJobClient? jobs = null)
    { _db = db; _chat = chat; _hub = hub; _jobs = jobs; }

    // ---- time ----

    public static TimeZoneInfo Zone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id.Trim()); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { throw new CollabException(400, "That time zone isn't known."); }
    }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static DateTime LocalToUtc(DateTime local, TimeZoneInfo tz)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(local)) local = local.AddHours(1); // the clock skipped this time
        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }

    /// <summary>The instant a preset means for this person: "Tomorrow 9:00" is 09:00 on their clock, not the server's.</summary>
    public static DateTime Resolve(string preset, DateTime? at, string? zone, DateTime now)
    {
        var tz = Zone(zone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(now, tz);
        switch ((preset ?? "").ToLowerInvariant())
        {
            case "1h": return now.AddHours(1);
            case "tomorrow": return LocalToUtc(local.Date.AddDays(1).AddHours(9), tz);
            case "nextweek":
                var days = ((int)DayOfWeek.Monday - (int)local.DayOfWeek + 7) % 7;
                return LocalToUtc(local.Date.AddDays(days == 0 ? 7 : days).AddHours(9), tz);
            case "custom":
                if (at is not DateTime a) throw new CollabException(400, "Pick a time.");
                return Utc(a);
            default: throw new CollabException(400, "Pick when.");
        }
    }

    /// <summary>"Fri 18 Dec, 09:00 (Europe/Berlin)": the exact local time and zone.</summary>
    public static string Label(DateTime utc, string? zone)
    {
        TimeZoneInfo tz;
        try { tz = Zone(zone); } catch (CollabException) { tz = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTimeFromUtc(Utc(utc), tz);
        return $"{local:ddd d MMM, HH:mm} ({(tz.Id == TimeZoneInfo.Utc.Id ? "UTC" : tz.Id)})";
    }

    private static DateTime CheckFuture(DateTime at, DateTime now)
    {
        if (at < now.AddSeconds(-5)) throw new CollabException(400, "Pick a time in the future.");
        if (at > now.AddYears(1)) throw new CollabException(400, "Pick a time within the next year.");
        return at;
    }

    // ---- exactly-once claim ----

    /// <summary>Moves the row from one status to another in one statement; true only for the one caller that got it.</summary>
    private async Task<bool> ClaimAsync<T>(IQueryable<T> row, Action<T> change, System.Linq.Expressions.Expression<Func<Microsoft.EntityFrameworkCore.Query.SetPropertyCalls<T>, Microsoft.EntityFrameworkCore.Query.SetPropertyCalls<T>>> bulk, CancellationToken ct) where T : class
    {
        if (_db.Database.IsRelational()) return await row.ExecuteUpdateAsync(bulk, ct) == 1;
        // the in-memory database of the tests has no bulk update
        var one = await row.FirstOrDefaultAsync(ct);
        if (one == null) return false;
        change(one);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ---- save for later and reminders ----

    private async Task<CollabMessageDb> TargetAsync(long companyId, long userId, long messageId, CancellationToken ct) =>
        await _chat.LinkTargetAsync(companyId, userId, messageId, ct);

    public async Task<object> SaveAsync(long companyId, long userId, long messageId, CancellationToken ct)
    {
        var msg = await TargetAsync(companyId, userId, messageId, ct);
        var have = await _db.CollabFollowUps.FirstOrDefaultAsync(f => f.UserId == userId && f.MessageId == messageId && f.Kind == "saved" && f.Status == "open", ct);
        if (have == null)
        {
            have = new CollabFollowUpDb { CompanyId = companyId, UserId = userId, MessageId = messageId, ChannelId = msg.ChannelId, Kind = "saved", Status = "open" };
            _db.CollabFollowUps.Add(have);
            await _db.SaveChangesAsync(ct);
        }
        return new { id = have.Id, messageId, saved = true };
    }

    public async Task<object> RemindAsync(long companyId, long userId, long messageId, CollabRemindInput input, CancellationToken ct)
    {
        var msg = await TargetAsync(companyId, userId, messageId, ct);
        var now = DateTime.UtcNow;
        var due = CheckFuture(Resolve(input.Preset, input.At, input.TimeZone, now), now);
        var f = new CollabFollowUpDb { CompanyId = companyId, UserId = userId, MessageId = messageId, ChannelId = msg.ChannelId, Kind = "reminder", Status = "pending", DueAt = due, TimeZone = input.TimeZone };
        _db.CollabFollowUps.Add(f);
        await _db.SaveChangesAsync(ct);
        _jobs?.Schedule<CollabFollowUpService>(s => s.FireReminderAsync(f.Id), Delay(due, now));
        return new { id = f.Id, messageId, dueAt = due, timeZone = input.TimeZone, label = Label(due, input.TimeZone) };
    }

    private static TimeSpan Delay(DateTime at, DateTime now) => at > now ? at - now : TimeSpan.Zero;

    /// <summary>The Hangfire job for a reminder (also run by the sweep): fires once, then lets the person know.</summary>
    public async Task FireReminderAsync(long id)
    {
        var ct = CancellationToken.None;
        var now = DateTime.UtcNow;
        var row = _db.CollabFollowUps.Where(f => f.Id == id && f.Kind == "reminder" && f.Status == "pending" && f.DueAt <= now.AddSeconds(5));
        var claimed = await ClaimAsync(row, f => { f.Status = "fired"; f.FiredAt = now; },
            s => s.SetProperty(f => f.Status, "fired").SetProperty(f => f.FiredAt, now), ct);
        if (!claimed) return;
        var who = await _db.CollabFollowUps.AsNoTracking().Where(f => f.Id == id).Select(f => new { f.UserId, f.MessageId, f.ChannelId }).FirstAsync(ct);
        await _hub.Clients.User(who.UserId.ToString()).SendAsync("collabFollowUp", new { kind = "reminder", id, messageId = who.MessageId, channelId = who.ChannelId }, ct);
    }

    public async Task<object> DoneAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var f = await _db.CollabFollowUps.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId && x.CompanyId == companyId, ct) ?? throw new CollabException(404, "That item isn't in your list.");
        if (f.Status != "done") { f.Status = "done"; f.DoneAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct); }
        return new { ok = true };
    }

    /// <summary>The person's Later list: saved messages and reminders. Content of conversations they can no longer read is never sent.</summary>
    public async Task<object> LaterAsync(long companyId, long userId, CancellationToken ct)
    {
        await SweepAsync(companyId, userId, ct);
        var rows = await _db.CollabFollowUps.Where(f => f.UserId == userId && f.CompanyId == companyId && f.Status != "done")
            .OrderBy(f => f.DueAt ?? f.CreatedAt).ThenBy(f => f.Id).Take(200).ToListAsync(ct);
        var visible = await _chat.VisibleChannelIdsAsync(companyId, userId, ct);
        var channelIds = rows.Select(r => r.ChannelId).Distinct().ToList();
        var channels = await _db.CollabChannels.AsNoTracking().Where(c => channelIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var ok = rows.Where(r => visible.Contains(r.ChannelId)).Select(r => r.MessageId).Distinct().ToList();
        var messages = await _db.CollabMessages.AsNoTracking().Where(m => ok.Contains(m.Id) && !m.Deleted).ToDictionaryAsync(m => m.Id, ct);
        var dtos = (await _chat.MessageDtosAsync(messages.Values.ToList(), userId, ct)).Zip(messages.Values).ToDictionary(x => x.Second.Id, x => x.First);
        var items = rows.Select(r =>
        {
            var access = visible.Contains(r.ChannelId);
            channels.TryGetValue(r.ChannelId, out var c);
            var common = new
            {
                id = r.Id, kind = r.Kind, status = r.Status, messageId = r.MessageId, channelId = r.ChannelId,
                channelName = Where(c), dueAt = r.DueAt == null ? (DateTime?)null : Utc(r.DueAt.Value), timeZone = r.TimeZone,
                label = r.DueAt == null ? null : Label(r.DueAt.Value, r.TimeZone),
            };
            // someone who left the channel gets its name only: no text, sender or attachments
            if (!access) return (object)new { common.id, common.kind, common.status, common.messageId, common.channelId, common.channelName, common.dueAt, common.timeZone, common.label, accessible = false, message = (object?)null, note = "You no longer have access to this channel" };
            var has = dtos.TryGetValue(r.MessageId, out var dto);
            return new { common.id, common.kind, common.status, common.messageId, common.channelId, common.channelName, common.dueAt, common.timeZone, common.label, accessible = has, message = has ? dto : null, note = has ? null : "This message is no longer available" };
        }).ToList();
        return new { items };
    }

    private static string Where(CollabChannelDb? c) => c == null ? "A conversation" : c.Kind == "dm" ? "Direct message" : c.Kind == "channel" ? "#" + c.Name : c.Name ?? "Meeting chat";

    /// <summary>Message ids the person saved or set a reminder on (open ones), to mark them in the conversation.</summary>
    public async Task<List<long>> SavedIdsAsync(long companyId, long userId, Guid channelId, CancellationToken ct) =>
        await _db.CollabFollowUps.AsNoTracking().Where(f => f.UserId == userId && f.ChannelId == channelId && f.Status != "done").Select(f => f.MessageId).Distinct().ToListAsync(ct);

    // ---- mark unread ----

    /// <summary>This message and everything after it become unread (the person's own read position moves back).</summary>
    public async Task<object> MarkUnreadAsync(long companyId, long userId, long messageId, CancellationToken ct)
    {
        var msg = await TargetAsync(companyId, userId, messageId, ct);
        var me = await _db.CollabChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == msg.ChannelId && m.UserId == userId, ct) ?? throw new CollabException(400, "Join the channel first.");
        var at = msg.CreatedAt;
        if (msg.ParentId is long p) at = await _db.CollabMessages.Where(m => m.Id == p).Select(m => m.CreatedAt).FirstOrDefaultAsync(ct) is var pa && pa != default ? pa : at;
        me.LastReadAt = at.AddMilliseconds(-1);
        await _db.SaveChangesAsync(ct);
        var since = me.LastReadAt;
        var unread = await _db.CollabMessages.CountAsync(m => m.ChannelId == msg.ChannelId && m.CreatedAt > since && m.UserId != userId && !m.Deleted && m.ParentId == null, ct);
        return new { channelId = msg.ChannelId, unread, lastReadAt = Utc(me.LastReadAt) };
    }

    // ---- scheduled messages ----

    public async Task<object> ScheduleAsync(long companyId, long userId, Guid channelId, CollabScheduleInput input, CancellationToken ct)
    {
        var body = CollabChatService.CleanBodyPublic(input.Body);
        if (body.Length == 0) throw new CollabException(400, "Write a message.");
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var now = DateTime.UtcNow;
        var at = CheckFuture(Resolve(input.Preset, input.At, input.TimeZone, now), now);
        var s = new CollabScheduledMessageDb { CompanyId = companyId, UserId = userId, ChannelId = channelId, Body = body, SendAt = at, TimeZone = input.TimeZone };
        _db.CollabScheduledMessages.Add(s);
        await _db.SaveChangesAsync(ct);
        _jobs?.Schedule<CollabFollowUpService>(j => j.FireScheduledAsync(s.Id), Delay(at, now));
        return await ScheduledDtoAsync(s, ct);
    }

    public async Task<object> ScheduledAsync(long companyId, long userId, CancellationToken ct)
    {
        await SweepAsync(companyId, userId, ct);
        var rows = await _db.CollabScheduledMessages.Where(s => s.UserId == userId && s.CompanyId == companyId && s.Status == "pending").OrderBy(s => s.SendAt).Take(200).ToListAsync(ct);
        var names = await ChannelNamesAsync(rows.Select(r => r.ChannelId), ct);
        return new { items = rows.Select(r => Dto(r, names)).ToList() };
    }

    private async Task<Dictionary<Guid, string>> ChannelNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        return (await _db.CollabChannels.AsNoTracking().Where(c => set.Contains(c.Id)).ToListAsync(ct)).ToDictionary(c => c.Id, c => Where(c));
    }

    private static object Dto(CollabScheduledMessageDb s, Dictionary<Guid, string> names) => new
    {
        id = s.Id, channelId = s.ChannelId, channelName = names.GetValueOrDefault(s.ChannelId) ?? "A conversation", body = s.Body,
        sendAt = Utc(s.SendAt), timeZone = s.TimeZone, label = Label(s.SendAt, s.TimeZone), status = s.Status,
    };

    private async Task<object> ScheduledDtoAsync(CollabScheduledMessageDb s, CancellationToken ct) => Dto(s, await ChannelNamesAsync(new[] { s.ChannelId }, ct));

    private async Task<CollabScheduledMessageDb> OwnPendingAsync(long companyId, long userId, long id, CancellationToken ct) =>
        await _db.CollabScheduledMessages.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId && s.CompanyId == companyId && s.Status == "pending", ct)
            ?? throw new CollabException(404, "That scheduled message isn't in your list.");

    public async Task<object> EditScheduledAsync(long companyId, long userId, long id, CollabScheduleInput input, CancellationToken ct)
    {
        var s = await OwnPendingAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(input.Body))
        {
            var body = CollabChatService.CleanBodyPublic(input.Body);
            if (body.Length == 0) throw new CollabException(400, "Write a message.");
            s.Body = body;
        }
        var rescheduled = false;
        if (input.At != null || (!string.IsNullOrWhiteSpace(input.Preset) && input.Preset != "custom"))
        {
            s.SendAt = CheckFuture(Resolve(input.Preset, input.At, input.TimeZone ?? s.TimeZone, now), now);
            if (!string.IsNullOrWhiteSpace(input.TimeZone)) s.TimeZone = input.TimeZone;
            rescheduled = true;
        }
        await _db.SaveChangesAsync(ct);
        // an older job for this message wakes up, sees it is not due yet and does nothing
        if (rescheduled) _jobs?.Schedule<CollabFollowUpService>(j => j.FireScheduledAsync(s.Id), Delay(s.SendAt, now));
        return await ScheduledDtoAsync(s, ct);
    }

    public async Task<object> CancelScheduledAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var s = await OwnPendingAsync(companyId, userId, id, ct);
        s.Status = "cancelled"; s.FinishedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new { ok = true };
    }

    public async Task<object> SendNowAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var s = await OwnPendingAsync(companyId, userId, id, ct);
        var outcome = await DeliverAsync(s.Id, DateTime.MaxValue, ct);
        return new { ok = outcome == "sent", outcome, reason = outcome == "sent" ? null : (await _db.CollabScheduledMessages.AsNoTracking().Where(x => x.Id == id).Select(x => x.Reason).FirstOrDefaultAsync(ct)) };
    }

    /// <summary>The Hangfire job for a scheduled message (also run by the sweep).</summary>
    public Task FireScheduledAsync(long id) => DeliverAsync(id, DateTime.UtcNow.AddSeconds(5), CancellationToken.None);

    /// <summary>
    /// Claims the message (pending to sending, only if it is due) and posts it as the person. A second run finds nothing
    /// to claim. If the person can no longer post there, nothing is posted and the text becomes a draft with the reason.
    /// </summary>
    private async Task<string> DeliverAsync(long id, DateTime dueBy, CancellationToken ct)
    {
        var row = _db.CollabScheduledMessages.Where(s => s.Id == id && s.Status == "pending" && s.SendAt <= dueBy);
        if (!await ClaimAsync(row, s => s.Status = "sending", s => s.SetProperty(x => x.Status, "sending"), ct)) return "skipped";
        var s = await _db.CollabScheduledMessages.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        try
        {
            var active = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == s.UserId && u.CompanyId == s.CompanyId && (u.Status == null || u.Status == "active"), ct);
            if (!active) throw new CollabException(403, "Your account is not active.");
            var sent = await _chat.PostAsync(s.CompanyId, s.UserId, s.ChannelId, new CollabPostInput { Body = s.Body }, ct);
            var messageId = (long?)sent.GetType().GetProperty("id")?.GetValue(sent);
            await FinishAsync(id, "sent", null, messageId, ct);
            return "sent";
        }
        catch (CollabException ex)
        {
            await KeepAsDraftAsync(s, Plain(ex), ct);
            return "draft";
        }
        catch (Exception)
        {
            await KeepAsDraftAsync(s, "Something went wrong while sending, so it was kept as a draft.", ct);
            return "draft";
        }
    }

    private static string Plain(CollabException ex) => ex.Status is 403 or 404
        ? "You are no longer in this conversation, so the message was not sent. It is kept here as a draft."
        : $"{ex.Message} It is kept here as a draft.";

    private async Task FinishAsync(long id, string status, string? reason, long? sentId, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        var s = await _db.CollabScheduledMessages.FirstAsync(x => x.Id == id, ct);
        s.Status = status; s.Reason = reason; s.SentMessageId = sentId; s.FinishedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    private async Task KeepAsDraftAsync(CollabScheduledMessageDb s, string reason, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        var d = await _db.CollabDrafts.FirstOrDefaultAsync(x => x.UserId == s.UserId && x.ChannelId == s.ChannelId, ct);
        if (d == null) _db.CollabDrafts.Add(new CollabDraftDb { CompanyId = s.CompanyId, UserId = s.UserId, ChannelId = s.ChannelId, Body = s.Body, Reason = reason });
        else { d.Body = string.IsNullOrWhiteSpace(d.Body) ? s.Body : d.Body + "\n\n" + s.Body; d.Reason = reason; d.UpdatedAt = DateTime.UtcNow; }
        var row = await _db.CollabScheduledMessages.FirstAsync(x => x.Id == s.Id, ct);
        row.Status = "draft"; row.Reason = reason; row.FinishedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Catches anything due that no job delivered (a job lost while the service was down). It runs when the person opens
    /// their lists and uses the same claim as the jobs, so it cannot double-send; no recurring job or startup hook.
    /// </summary>
    public async Task SweepAsync(long companyId, long userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var dueMessages = await _db.CollabScheduledMessages.AsNoTracking().Where(s => s.UserId == userId && s.CompanyId == companyId && s.Status == "pending" && s.SendAt <= now).Select(s => s.Id).ToListAsync(ct);
        foreach (var id in dueMessages) await DeliverAsync(id, now.AddSeconds(5), ct);
        var dueReminders = await _db.CollabFollowUps.AsNoTracking().Where(f => f.UserId == userId && f.CompanyId == companyId && f.Kind == "reminder" && f.Status == "pending" && f.DueAt <= now).Select(f => f.Id).ToListAsync(ct);
        foreach (var id in dueReminders) await FireReminderAsync(id);
    }

    // ---- drafts ----

    public async Task<object> DraftsAsync(long companyId, long userId, CancellationToken ct)
    {
        await SweepAsync(companyId, userId, ct);
        var drafts = await _db.CollabDrafts.AsNoTracking().Where(d => d.UserId == userId && d.CompanyId == companyId).ToListAsync(ct);
        var scheduled = await _db.CollabScheduledMessages.AsNoTracking().Where(s => s.UserId == userId && s.CompanyId == companyId && s.Status == "pending").Select(s => s.ChannelId).ToListAsync(ct);
        var marks = drafts.Select(d => d.ChannelId).Concat(scheduled).Distinct().ToList();
        return new
        {
            drafts = drafts.Select(d => new { channelId = d.ChannelId, body = d.Body, reason = d.Reason, updatedAt = Utc(d.UpdatedAt) }).ToList(),
            marks = marks.Select(c => new { channelId = c, drafts = drafts.Count(d => d.ChannelId == c), scheduled = scheduled.Count(x => x == c) }).ToList(),
        };
    }

    public async Task<object> SaveDraftAsync(long companyId, long userId, Guid channelId, string? body, CancellationToken ct)
    {
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var text = body ?? "";
        if (text.Length > 20000) throw new CollabException(400, "That draft is too long.");
        var d = await _db.CollabDrafts.FirstOrDefaultAsync(x => x.UserId == userId && x.ChannelId == channelId, ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            if (d != null) { _db.CollabDrafts.Remove(d); await _db.SaveChangesAsync(ct); }
            return new { ok = true, saved = false };
        }
        if (d == null) _db.CollabDrafts.Add(new CollabDraftDb { CompanyId = companyId, UserId = userId, ChannelId = channelId, Body = text });
        else { d.Body = text; d.UpdatedAt = DateTime.UtcNow; d.Reason = null; }
        await _db.SaveChangesAsync(ct);
        return new { ok = true, saved = true };
    }
}
