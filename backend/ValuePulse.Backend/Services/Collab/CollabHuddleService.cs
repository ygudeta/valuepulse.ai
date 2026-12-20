using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

public sealed class CollabHuddleNotesInput { public bool On { get; set; } }

/// <summary>
/// Huddles: a one-click call in a channel or direct message. One active huddle per conversation (a unique filtered
/// index), a random room name that only the join call hands to members, presence pings, and automatic ending of stale
/// huddles. The card in the thread is a system message with a "huddle" link; its live state comes from here.
/// </summary>
public class CollabHuddleService
{
    /// <summary>People ping every 15 s; a person unseen for this long has dropped off.</summary>
    public static TimeSpan PresenceTimeout = TimeSpan.FromSeconds(45);
    /// <summary>A huddle nobody is in for this long is ended.</summary>
    public static TimeSpan EmptyTimeout = TimeSpan.FromMinutes(2);
    public static TimeSpan MaxLength = TimeSpan.FromHours(12);

    private readonly AppDbContext _db;
    private readonly IHubContext<CollabHub> _hub;
    private readonly CollabChatService _chat;
    private readonly IConfiguration _cfg;

    public CollabHuddleService(AppDbContext db, IHubContext<CollabHub> hub, CollabChatService chat, IConfiguration cfg)
    { _db = db; _hub = hub; _chat = chat; _cfg = cfg; }

    private string MeetUrl => (_cfg["Collab:MeetUrl"] ?? "").TrimEnd('/');

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static bool Present(CollabHuddlePerson p, DateTime now) => p.LeftAt == null && now - Utc(p.LastSeenAt) <= PresenceTimeout;

    private static string NewRoom() => "huddle-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    // ---- start / join ----

    /// <summary>Pressing Huddle: starts one, or joins the one already running in this conversation.</summary>
    public async Task<object> StartAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct); // 404 / 403 for people who can't open it
        var channel = await _db.CollabChannels.FirstAsync(c => c.Id == channelId, ct);
        if (channel.Kind == "meeting") throw new CollabException(400, "Huddles are for channels and direct messages.");
        var now = DateTime.UtcNow;
        var h = await ActiveAsync(channelId, ct);
        if (h != null && await EndIfStaleAsync(h, now, ct)) h = null;
        var created = false;
        if (h == null)
        {
            h = new CollabHuddleDb { CompanyId = companyId, ChannelId = channelId, Room = NewRoom(), StartedBy = userId, StartedAt = now, LastPresenceAt = now };
            _db.CollabHuddles.Add(h);
            try { await _db.SaveChangesAsync(ct); created = true; }
            catch (DbUpdateException)
            {
                // someone pressed at the same moment: the database allows one, so join theirs
                _db.Entry(h).State = EntityState.Detached;
                h = await ActiveAsync(channelId, ct) ?? throw new CollabException(409, "Try the huddle again.");
            }
        }
        await JoinPersonAsync(h, userId, now, ct);
        if (created)
        {
            var who = await NameAsync(userId, ct);
            var dto = await _chat.PostSystemWithIdAsync(companyId, channelId, $"{who} started a huddle", new List<CollabLink> { new("huddle", h.Id.ToString(), "Huddle") }, ct);
            h.MessageId = dto;
            await _db.SaveChangesAsync(ct);
        }
        await BroadcastAsync(h, created && channel.Kind == "dm", ct);
        return await WithRoomAsync(h, created, ct);
    }

    /// <summary>The Join button: checked against the conversation's membership every time.</summary>
    public async Task<object> JoinAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var h = await LoadAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        if (h.EndedAt != null || await EndIfStaleAsync(h, now, ct)) throw new CollabException(409, "This huddle has ended.");
        await JoinPersonAsync(h, userId, now, ct);
        await BroadcastAsync(h, false, ct);
        return await WithRoomAsync(h, false, ct);
    }

    private async Task<bool> JoinPersonAsync(CollabHuddleDb h, long userId, DateTime now, CancellationToken ct)
    {
        var me = h.People.FirstOrDefault(p => p.UserId == userId);
        var fresh = me == null || me.LeftAt != null || !Present(me, now);
        if (me == null) h.People = h.People.Append(new CollabHuddlePerson { UserId = userId, JoinedAt = now, LastSeenAt = now }).ToList();
        else
        {
            h.People = h.People.Select(p => p.UserId != userId ? p : new CollabHuddlePerson { UserId = p.UserId, JoinedAt = fresh ? now : p.JoinedAt, LastSeenAt = now }).ToList();
        }
        h.LastPresenceAt = now;
        await _db.SaveChangesAsync(ct);
        return fresh;
    }

    // ---- presence / leave / notes ----

    public async Task<object> PresenceAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var h = await LoadAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        if (h.EndedAt != null || await EndIfStaleAsync(h, now, ct)) return new { ended = true, huddle = await DtoAsync(h, ct) };
        var me = h.People.FirstOrDefault(p => p.UserId == userId);
        if (me == null || me.LeftAt != null) return new { ended = false, inCall = false, huddle = await DtoAsync(h, ct) };
        var wasPresent = Present(me, now);
        h.People = h.People.Select(p => p.UserId != userId ? p : new CollabHuddlePerson { UserId = p.UserId, JoinedAt = p.JoinedAt, LastSeenAt = now }).ToList();
        h.LastPresenceAt = now;
        await _db.SaveChangesAsync(ct);
        if (!wasPresent) await BroadcastAsync(h, false, ct);
        return new { ended = false, inCall = true, huddle = await DtoAsync(h, ct) };
    }

    public async Task<object> LeaveAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var h = await LoadAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        if (h.EndedAt == null)
        {
            h.People = h.People.Select(p => p.UserId != userId ? p : new CollabHuddlePerson { UserId = p.UserId, JoinedAt = p.JoinedAt, LastSeenAt = now, LeftAt = now }).ToList();
            h.LastPresenceAt = now;
            if (!h.People.Any(p => Present(p, now))) End(h, now, "left");
            else if (h.NotesBy == userId) { h.NotesOn = false; h.NotesBy = null; } // the notes run in that person's browser
            await _db.SaveChangesAsync(ct);
            await BroadcastAsync(h, false, ct);
        }
        return new { huddle = await DtoAsync(h, ct) };
    }

    /// <summary>Take notes on or off. Visible to everyone through the card and the banner; only people in the call can change it.</summary>
    public async Task<object> NotesAsync(long companyId, long userId, Guid id, bool on, CancellationToken ct)
    {
        var h = await LoadAsync(companyId, userId, id, ct);
        var now = DateTime.UtcNow;
        if (h.EndedAt != null) throw new CollabException(409, "This huddle has ended.");
        if (!h.People.Any(p => p.UserId == userId && Present(p, now))) throw new CollabException(403, "Join the huddle first.");
        h.NotesOn = on;
        h.NotesBy = on ? userId : null;
        await _db.SaveChangesAsync(ct);
        await BroadcastAsync(h, false, ct);
        return new { huddle = await DtoAsync(h, ct) };
    }

    public async Task<object> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var h = await LoadAsync(companyId, userId, id, ct);
        await EndIfStaleAsync(h, DateTime.UtcNow, ct);
        return new { huddle = await DtoAsync(h, ct) };
    }

    /// <summary>The huddle running in a conversation, if any (for the header and for people opening it late).</summary>
    public async Task<object> ForChannelAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        await _chat.EnsureVisibleAsync(companyId, userId, channelId, ct);
        var h = await ActiveAsync(channelId, ct);
        if (h != null && await EndIfStaleAsync(h, DateTime.UtcNow, ct)) h = null;
        return new { huddle = h == null ? null : await DtoAsync(h, ct) };
    }

    // ---- stale huddles ----

    /// <summary>The background job's entry point: ends every huddle that is empty, silent or too long. Returns how many.</summary>
    public async Task<int> EndStaleAsync(DateTime? at, CancellationToken ct)
    {
        var now = at ?? DateTime.UtcNow;
        var active = await _db.CollabHuddles.Where(h => h.EndedAt == null).ToListAsync(ct);
        var n = 0;
        foreach (var h in active) if (await EndIfStaleAsync(h, now, ct)) n++;
        return n;
    }

    private async Task<bool> EndIfStaleAsync(CollabHuddleDb h, DateTime now, CancellationToken ct)
    {
        if (h.EndedAt != null) return false;
        string? reason = null;
        var lastSeen = h.People.Count == 0 ? Utc(h.LastPresenceAt) : h.People.Max(p => p.LeftAt != null ? Utc(p.LeftAt.Value) : Utc(p.LastSeenAt));
        if (now - Utc(h.StartedAt) > MaxLength) reason = "too-long";
        else if (!h.People.Any(p => Present(p, now)) && now - lastSeen >= EmptyTimeout) reason = "stale";
        if (reason == null) return false;
        End(h, reason == "too-long" ? now : (lastSeen >= Utc(h.StartedAt) ? lastSeen : now), reason);
        await _db.SaveChangesAsync(ct);
        await BroadcastAsync(h, false, ct);
        return true;
    }

    private static void End(CollabHuddleDb h, DateTime at, string reason)
    {
        h.EndedAt = at;
        h.EndedReason = reason;
        h.NotesOn = false;
        h.NotesBy = null;
    }

    // ---- shaping ----

    private async Task<CollabHuddleDb?> ActiveAsync(Guid channelId, CancellationToken ct) =>
        await _db.CollabHuddles.FirstOrDefaultAsync(h => h.ChannelId == channelId && h.EndedAt == null, ct);

    /// <summary>The huddle, if the person may read its conversation (a non-member of a private conversation gets 403, nothing else).</summary>
    private async Task<CollabHuddleDb> LoadAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var h = await _db.CollabHuddles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new CollabException(404, "Huddle not found.");
        await _chat.EnsureVisibleAsync(companyId, userId, h.ChannelId, ct);
        return h;
    }

    private async Task<string> NameAsync(long userId, CancellationToken ct) =>
        await _db.Users.Where(u => u.Id == userId).Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct) ?? "Someone";

    /// <summary>What a card shows: who is in, notes mark, duration. Never the room name.</summary>
    public async Task<object> DtoAsync(CollabHuddleDb h, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var ended = h.EndedAt != null;
        var people = ended ? h.People.OrderBy(p => p.JoinedAt).ToList() : h.People.Where(p => Present(p, now)).OrderBy(p => p.JoinedAt).ToList();
        var ids = people.Select(p => p.UserId).Append(h.StartedBy).Concat(h.NotesBy is long nb ? new[] { nb } : Array.Empty<long>()).Distinct().ToList();
        var names = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        var end = h.EndedAt ?? now;
        return new
        {
            id = h.Id, channelId = h.ChannelId, active = !ended, startedBy = h.StartedBy, startedByName = names.GetValueOrDefault(h.StartedBy),
            startedAt = Utc(h.StartedAt), endedAt = h.EndedAt == null ? (DateTime?)null : Utc(h.EndedAt.Value), endedReason = h.EndedReason,
            durationSeconds = (int)Math.Max(0, (end - Utc(h.StartedAt)).TotalSeconds),
            people = people.Select(p => new { id = p.UserId, name = names.GetValueOrDefault(p.UserId) ?? "Someone" }).ToList(),
            count = people.Count, notesOn = h.NotesOn, notesBy = h.NotesBy, notesByName = h.NotesBy is long n ? names.GetValueOrDefault(n) : null,
        };
    }

    /// <summary>Only the join and start calls (which have checked membership) carry the room.</summary>
    private async Task<object> WithRoomAsync(CollabHuddleDb h, bool created, CancellationToken ct) =>
        new { huddle = await DtoAsync(h, ct), room = h.Room, joinUrl = MeetUrl.Length == 0 ? null : $"{MeetUrl}/{h.Room}", created };

    private async Task BroadcastAsync(CollabHuddleDb h, bool notify, CancellationToken ct)
    {
        var to = await _db.CollabChannelMembers.Where(m => m.ChannelId == h.ChannelId).Select(m => m.UserId.ToString()).ToListAsync(ct);
        await _hub.Clients.Users(to).SendAsync("collabHuddle", new { channelId = h.ChannelId, huddle = await DtoAsync(h, ct), notify }, ct);
    }
}

/// <summary>Ends stale huddles every 20 seconds, so no card keeps saying "live" when nobody is there.</summary>
public sealed class CollabHuddleWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CollabHuddleWorker> _log;
    public CollabHuddleWorker(IServiceScopeFactory scopes, ILogger<CollabHuddleWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<CollabHuddleService>().EndStaleAsync(null, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning("Huddles: stale pass failed: {Message}", ex.Message); }
        }
    }
}
