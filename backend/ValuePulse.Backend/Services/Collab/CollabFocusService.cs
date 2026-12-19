using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabStatusInput
{
    public string? Emoji { get; set; }
    public string? Text { get; set; }
    /// <summary>Minutes until the status clears by itself; null = stays.</summary>
    public int? ClearAfterMinutes { get; set; }
    public bool Dnd { get; set; }
    /// <summary>Minutes until Do not disturb ends; null with Dnd = until switched off.</summary>
    public int? DndMinutes { get; set; }
}

public sealed class CollabLevelInput { public string Level { get; set; } = "all"; }
public sealed class CollabSectionInput { public string Name { get; set; } = ""; }
public sealed class CollabSectionMoveInput { public long? SectionId { get; set; } }
public sealed class CollabFlagInput { public bool On { get; set; } }

/// <summary>
/// The one rule for noise: should a message make a sound for a person? Used by the browser (through the settings
/// it reads), by the launcher count and by agent posts, so they can never disagree.
/// </summary>
public static class FocusRules
{
    public static readonly string[] Levels = { "all", "mentions", "muted" };

    /// <summary>True when the message must not notify (no desktop notification, no launcher count).
    /// Mentions (and every message of a direct message) are always marked in the sidebar whatever this says.</summary>
    public static bool Silent(bool dndActive, string level, bool isMention) =>
        dndActive || (level != "all" && !isMention);

    public static bool DndActive(bool dnd, DateTime? until, DateTime now) => dnd && (until == null || until > now);
}

/// <summary>
/// Chat focus: a person's status, Do not disturb, per-conversation level, stars and sidebar sections. Everything is
/// kept on the server for the signed-in person only, so it follows them to every browser.
/// </summary>
public class CollabFocusService
{
    private readonly AppDbContext _db;
    private readonly CollabChatService _chat;
    private readonly IHubContext<CollabHub> _hub;

    public CollabFocusService(AppDbContext db, CollabChatService chat, IHubContext<CollabHub> hub) { _db = db; _chat = chat; _hub = hub; }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static bool StatusActive(CollabFocusDb f, DateTime now) => (!string.IsNullOrWhiteSpace(f.Emoji) || !string.IsNullOrWhiteSpace(f.StatusText)) && (f.StatusUntil == null || f.StatusUntil > now);

    public sealed record FocusView(long UserId, string? Emoji, string? Text, DateTime? Until, bool Dnd, DateTime? DndUntil, bool Meeting);

    private static FocusView View(long userId, CollabFocusDb? f, bool meeting, DateTime? meetingEnd, DateTime now)
    {
        var status = f != null && StatusActive(f, now);
        var dnd = f != null && FocusRules.DndActive(f.Dnd, f.DndUntil, now);
        // the calendar status is a fixed label and an end time: never the event's title, place or guests
        var cal = !status && meeting;
        return new FocusView(userId,
            status ? f!.Emoji : cal ? "📅" : null,
            status ? f!.StatusText : cal ? "In a meeting" : null,
            status ? (f!.StatusUntil.HasValue ? Utc(f.StatusUntil.Value) : null) : cal ? meetingEnd : null,
            dnd, dnd && f!.DndUntil.HasValue ? Utc(f.DndUntil.Value) : null, cal);
    }

    private async Task ChangedAsync(long companyId, long userId, CancellationToken ct)
    {
        var everyone = await _db.Users.Where(u => u.CompanyId == companyId && u.Kind != "service").Select(u => u.Id.ToString()).ToListAsync(ct);
        await _hub.Clients.Users(everyone).SendAsync("collabStatus", new { userId }, ct);
    }

    // ---- status ----

    /// <summary>Everyone in the company who has a status, is on Do not disturb or is in a meeting right now.</summary>
    public async Task<List<object>> StatusesAsync(long companyId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await _db.CollabFocus.AsNoTracking().Where(f => f.CompanyId == companyId).ToListAsync(ct);
        var meetings = await MeetingsNowAsync(companyId, rows, now, ct);
        var ids = rows.Select(r => r.UserId).Union(meetings.Keys).Distinct();
        var byUser = rows.ToDictionary(r => r.UserId);
        return ids.Select(id => View(id, byUser.GetValueOrDefault(id), meetings.ContainsKey(id), meetings.GetValueOrDefault(id), now))
            .Where(v => v.Emoji != null || v.Text != null || v.Dnd).Select(v => (object)v).ToList();
    }

    /// <summary>People in a calendar event that is running now (their switch on), with the event's end time.</summary>
    private async Task<Dictionary<long, DateTime>> MeetingsNowAsync(long companyId, List<CollabFocusDb> focus, DateTime now, CancellationToken ct)
    {
        var running = await _db.CollabMeetings.AsNoTracking().Where(m => m.CompanyId == companyId && m.Status == "scheduled" && m.StartsAt <= now && m.EndsAt > now).ToListAsync(ct);
        var result = new Dictionary<long, DateTime>();
        if (running.Count == 0) return result;
        var off = focus.Where(f => !f.CalendarStatus).Select(f => f.UserId).ToHashSet();
        var emails = running.SelectMany(m => m.Attendees.Where(a => !a.Agent).Select(a => a.Email.ToLowerInvariant())).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Kind != "service" && u.Kind != "support" && u.Email != null && emails.Contains(u.Email.ToLower()))
            .Select(u => new { u.Id, Email = u.Email!.ToLower() }).ToListAsync(ct);
        foreach (var m in running)
        {
            var end = Utc(m.EndsAt);
            var people = m.Attendees.Where(a => !a.Agent && a.Status != "declined").Select(a => a.Email.ToLowerInvariant()).ToHashSet();
            var ids = users.Where(u => people.Contains(u.Email)).Select(u => u.Id).Append(m.OrganizerUserId);
            foreach (var id in ids.Where(i => !off.Contains(i)))
                if (!result.TryGetValue(id, out var e) || end > e) result[id] = end;
        }
        return result;
    }

    public async Task<object> SetStatusAsync(long companyId, long userId, CollabStatusInput p, CancellationToken ct)
    {
        var emoji = (p.Emoji ?? "").Trim();
        var text = (p.Text ?? "").Trim();
        if (emoji.Length > 16) throw new CollabException(400, "Pick a single emoji.");
        if (text.Length > 100) throw new CollabException(400, "Keep the status to 100 characters.");
        if (p.ClearAfterMinutes is < 1 or > 60 * 24 * 366 || p.DndMinutes is < 1 or > 60 * 24 * 366) throw new CollabException(400, "That time isn't valid.");
        var now = DateTime.UtcNow;
        var f = await GetOrAddAsync(companyId, userId, ct);
        f.Emoji = emoji.Length == 0 ? null : emoji;
        f.StatusText = text.Length == 0 ? null : text;
        f.StatusUntil = f.Emoji == null && f.StatusText == null || p.ClearAfterMinutes == null ? null : now.AddMinutes(p.ClearAfterMinutes.Value);
        f.Dnd = p.Dnd;
        f.DndUntil = p.Dnd && p.DndMinutes != null ? now.AddMinutes(p.DndMinutes.Value) : null;
        f.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        await ChangedAsync(companyId, userId, ct);
        return View(userId, f, false, null, now);
    }

    /// <summary>Clears the emoji, text and expiry only; Do not disturb is left as it is.</summary>
    public async Task<object> ClearStatusAsync(long companyId, long userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var f = await GetOrAddAsync(companyId, userId, ct);
        f.Emoji = null;
        f.StatusText = null;
        f.StatusUntil = null;
        f.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        await ChangedAsync(companyId, userId, ct);
        return View(userId, f, false, null, now);
    }

    public async Task<object> SetCalendarStatusAsync(long companyId, long userId, bool on, CancellationToken ct)
    {
        var f = await GetOrAddAsync(companyId, userId, ct);
        f.CalendarStatus = on;
        f.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await ChangedAsync(companyId, userId, ct);
        return new { calendarStatus = on };
    }

    private async Task<CollabFocusDb> GetOrAddAsync(long companyId, long userId, CancellationToken ct)
    {
        var f = await _db.CollabFocus.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (f != null) return f;
        f = new CollabFocusDb { CompanyId = companyId, UserId = userId };
        _db.CollabFocus.Add(f);
        return f;
    }

    // ---- everything for the signed-in person ----

    public async Task<object> MineAsync(long companyId, long userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var f = await _db.CollabFocus.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var meetings = await MeetingsNowAsync(companyId, f == null ? new() : new() { f }, now, ct);
        var levels = await _db.CollabChannelLevels.AsNoTracking().Where(l => l.UserId == userId).ToDictionaryAsync(l => l.ChannelId, l => l.Level, ct);
        var stars = await _db.CollabStars.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.ChannelId).ToListAsync(ct);
        var sections = await _db.CollabSections.AsNoTracking().Where(s => s.UserId == userId).OrderBy(s => s.Position).ThenBy(s => s.Id).ToListAsync(ct);
        var items = await _db.CollabSectionItems.AsNoTracking().Where(i => i.UserId == userId).ToListAsync(ct);
        return new
        {
            status = View(userId, f, meetings.ContainsKey(userId), meetings.GetValueOrDefault(userId), now),
            // what is set (even when it has run out), for the form
            emoji = f != null && StatusActive(f, now) ? f.Emoji : null,
            text = f != null && StatusActive(f, now) ? f.StatusText : null,
            dnd = f != null && FocusRules.DndActive(f.Dnd, f.DndUntil, now),
            calendarStatus = f?.CalendarStatus ?? true,
            levels, stars,
            sections = sections.Select(s => new { s.Id, s.Name, s.Collapsed, channels = items.Where(i => i.SectionId == s.Id).Select(i => i.ChannelId).ToList() }).ToList(),
        };
    }

    // ---- levels, stars, sections ----

    public async Task<object> SetLevelAsync(long companyId, long userId, Guid channelId, string level, CancellationToken ct)
    {
        level = (level ?? "").Trim().ToLowerInvariant();
        if (!FocusRules.Levels.Contains(level)) throw new CollabException(400, "Choose All messages, Mentions only or Muted.");
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var row = await _db.CollabChannelLevels.FirstOrDefaultAsync(l => l.UserId == userId && l.ChannelId == channelId, ct);
        if (level == "all") { if (row != null) _db.CollabChannelLevels.Remove(row); }
        else if (row == null) _db.CollabChannelLevels.Add(new CollabChannelLevelDb { CompanyId = companyId, UserId = userId, ChannelId = channelId, Level = level });
        else row.Level = level;
        await _db.SaveChangesAsync(ct);
        return new { channelId, level };
    }

    public async Task<object> SetStarAsync(long companyId, long userId, Guid channelId, bool on, CancellationToken ct)
    {
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var row = await _db.CollabStars.FirstOrDefaultAsync(s => s.UserId == userId && s.ChannelId == channelId, ct);
        if (on && row == null) _db.CollabStars.Add(new CollabStarDb { CompanyId = companyId, UserId = userId, ChannelId = channelId });
        else if (!on && row != null) _db.CollabStars.Remove(row);
        await _db.SaveChangesAsync(ct);
        return new { channelId, starred = on };
    }

    private static string SectionName(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0 || n.Length > 60) throw new CollabException(400, "Give the section a name of up to 60 characters.");
        return n;
    }

    public async Task<object> CreateSectionAsync(long companyId, long userId, string? name, CancellationToken ct)
    {
        var n = SectionName(name);
        if (await _db.CollabSections.CountAsync(s => s.UserId == userId, ct) >= 30) throw new CollabException(400, "You can have up to 30 sections.");
        var next = (await _db.CollabSections.Where(s => s.UserId == userId).MaxAsync(s => (int?)s.Position, ct) ?? -1) + 1;
        var s = new CollabSectionDb { CompanyId = companyId, UserId = userId, Name = n, Position = next };
        _db.CollabSections.Add(s);
        await _db.SaveChangesAsync(ct);
        return new { s.Id, s.Name, s.Collapsed, channels = new List<Guid>() };
    }

    private async Task<CollabSectionDb> MySection(long userId, long id, CancellationToken ct) =>
        await _db.CollabSections.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId, ct) ?? throw new CollabException(404, "Section not found.");

    public async Task<object> RenameSectionAsync(long userId, long id, string? name, CancellationToken ct)
    {
        var s = await MySection(userId, id, ct);
        s.Name = SectionName(name);
        await _db.SaveChangesAsync(ct);
        return new { s.Id, s.Name };
    }

    public async Task<object> CollapseSectionAsync(long userId, long id, bool collapsed, CancellationToken ct)
    {
        var s = await MySection(userId, id, ct);
        s.Collapsed = collapsed;
        await _db.SaveChangesAsync(ct);
        return new { s.Id, s.Collapsed };
    }

    public async Task<object> DeleteSectionAsync(long userId, long id, CancellationToken ct)
    {
        var s = await MySection(userId, id, ct);
        _db.CollabSectionItems.RemoveRange(_db.CollabSectionItems.Where(i => i.SectionId == id && i.UserId == userId));
        _db.CollabSections.Remove(s);
        await _db.SaveChangesAsync(ct);
        return new { ok = true };
    }

    /// <summary>Put a conversation in one of the person's sections, or (null) back in the default lists.</summary>
    public async Task<object> MoveAsync(long companyId, long userId, Guid channelId, long? sectionId, CancellationToken ct)
    {
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        if (sectionId != null) await MySection(userId, sectionId.Value, ct);
        var row = await _db.CollabSectionItems.FirstOrDefaultAsync(i => i.UserId == userId && i.ChannelId == channelId, ct);
        if (sectionId == null) { if (row != null) _db.CollabSectionItems.Remove(row); }
        else if (row == null) _db.CollabSectionItems.Add(new CollabSectionItemDb { CompanyId = companyId, UserId = userId, ChannelId = channelId, SectionId = sectionId.Value });
        else row.SectionId = sectionId.Value;
        await _db.SaveChangesAsync(ct);
        return new { channelId, sectionId };
    }

    // ---- the decision, for the server side (launcher count, agent posts) ----

    public async Task<(bool Dnd, Dictionary<Guid, string> Levels)> SettingsAsync(long userId, CancellationToken ct)
    {
        var f = await _db.CollabFocus.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var levels = await _db.CollabChannelLevels.AsNoTracking().Where(l => l.UserId == userId).ToDictionaryAsync(l => l.ChannelId, l => l.Level, ct);
        return (f != null && FocusRules.DndActive(f.Dnd, f.DndUntil, DateTime.UtcNow), levels);
    }
}
