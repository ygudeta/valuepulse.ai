using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>
/// Live CollabIQ events. Server → client: collabMessage (new/changed message), collabTyping, collabPresence.
/// Client → server: Typing(channelId). SignalR's user id is the NameIdentifier claim, the ValuePulse user id.
/// </summary>
[Authorize]
public class CollabHub : Hub
{
    /// <summary>open connections per user (this server): online = at least one</summary>
    private static readonly ConcurrentDictionary<long, int> Connections = new();
    public static bool IsOnline(long userId) => Connections.TryGetValue(userId, out var n) && n > 0;

    private readonly AppDbContext _db;
    public CollabHub(AppDbContext db) { _db = db; }

    private long UserId => long.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private long CompanyId => long.TryParse(Context.User?.FindFirstValue("company_id"), out var id) ? id : 0;

    public override async Task OnConnectedAsync()
    {
        if (Connections.AddOrUpdate(UserId, 1, (_, n) => n + 1) == 1) await PresenceAsync(true);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Connections.AddOrUpdate(UserId, 0, (_, n) => Math.Max(0, n - 1)) == 0) await PresenceAsync(false);
        await base.OnDisconnectedAsync(exception);
    }

    private async Task PresenceAsync(bool online)
    {
        var company = CompanyId;
        var everyone = await _db.Users.Where(u => u.CompanyId == company && u.Kind != "service").Select(u => u.Id.ToString()).ToListAsync();
        await Clients.Users(everyone).SendAsync("collabPresence", new { userId = UserId, online });
    }

    /// <summary>"…is typing": tell the other members of the conversation.</summary>
    public async Task Typing(Guid channelId, long? parentId)
    {
        var me = UserId;
        var members = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId).Select(m => m.UserId).ToListAsync();
        if (!members.Contains(me)) return;
        var name = await _db.Users.Where(u => u.Id == me).Select(u => u.Name).FirstOrDefaultAsync();
        await Clients.Users(members.Where(u => u != me).Select(u => u.ToString()).ToList())
            .SendAsync("collabTyping", new { channelId, parentId, userId = me, name });
    }
}

public sealed class CollabChannelInput
{
    public string Name { get; set; } = "";
    public string? Topic { get; set; }
    public bool Private { get; set; }
    public List<long> Members { get; set; } = new();
}
public sealed class CollabPostInput
{
    public string Body { get; set; } = "";
    public long? ParentId { get; set; }
}
public sealed class CollabReactInput { public string Emoji { get; set; } = ""; }
public sealed record CollabLink(string Kind, string Id, string Title, string? ContentType = null, long? Size = null);

/// <summary>
/// CollabIQ Chat: channels (public/private), direct messages and a thread per meeting, stored in ValuePulse. Messages
/// have threads, emoji reactions, @mentions (people, @channel, data products) and file attachments (saved in WorkIQ).
/// Mentions are written in the body as @[Name](user:ID) / @[Name](product:ID); @channel and @here notify everyone.
/// </summary>
public class CollabChatService
{
    public const long MaxFileBytes = 100L * 1024 * 1024;
    private static readonly Regex MentionRx = new(@"@\[([^\]]+)\]\((user|product):(\d+)\)", RegexOptions.Compiled);
    private static readonly Regex AllRx = new(@"(^|\s)@(channel|here|everyone)\b", RegexOptions.Compiled);
    // every "@" that could still start a mention (a whole run of them, so removing one can't leave another behind)
    private static readonly Regex LiveAtRx = new(@"@+(?=\[|(?:channel|here|everyone)\b)", RegexOptions.Compiled);
    private readonly AppDbContext _db;
    private readonly IHubContext<CollabHub> _hub;
    private readonly WorkIqService _files;
    private readonly CollabChatIndexer _index;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IServiceProvider _services;
    public CollabChatService(AppDbContext db, IHubContext<CollabHub> hub, WorkIqService files, CollabChatIndexer index, IServiceProvider services)
    { _db = db; _hub = hub; _files = files; _index = index; _services = services; }

    public async Task<List<object>> PeopleAsync(long companyId, CancellationToken ct)
    {
        // the provider's support account is not a colleague: never offered in pickers or mentions
        // AI agents are colleagues too; other integrations are not offered
        var agents = await _db.AgentProfiles.Where(a => a.CompanyId == companyId && a.Enabled).Select(a => a.UserId).ToListAsync(ct);
        var users = await _db.Users.Where(u => u.CompanyId == companyId && u.Kind != "support" && (u.Kind != "service" || (agents.Contains(u.Id) && u.Status == "active"))).OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, u.Email }).ToListAsync(ct);
        var boxes = await _db.CollabMailboxes.Where(b => b.CompanyId == companyId).ToDictionaryAsync(b => b.UserId, b => b.Address, ct);
        return users.Select(u => (object)new { id = u.Id, name = u.Name ?? u.Email, email = u.Email, mailbox = boxes.GetValueOrDefault(u.Id), online = CollabHub.IsOnline(u.Id) }).ToList();
    }

    /// <summary>
    /// Active AI agents, offered only when starting a new message (never added to channels or "everyone" for you),
    /// with what they are for and who answers for them.
    /// </summary>
    public async Task<List<object>> AgentsAsync(long companyId, CancellationToken ct)
    {
        var agents = await Auth.AgentRules.Agents(_db, companyId).AsNoTracking().Where(u => u.Status == "active").OrderBy(u => u.Name).ToListAsync(ct);
        var ids = agents.Select(a => a.Id).ToList();
        var profiles = await _services.GetRequiredService<Auth.IAgentProfileStore>().ForCompanyAsync(companyId);
        var owners = await _db.ServicePrincipals.AsNoTracking().Where(p => p.CompanyId == companyId && ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, p => p.OwnerUserId, ct);
        var ownerIds = owners.Values.OfType<long>().Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && ownerIds.Contains(u.Id) && u.Kind != "service" && u.Kind != "support" && u.Status == "active")
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        return agents.Select(a =>
        {
            var profile = profiles.GetValueOrDefault(a.Id);
            var owner = owners.GetValueOrDefault(a.Id);
            return (object)new
            {
                id = a.Id, name = a.Name, team = roles.GetValueOrDefault(a.RoleId), title = profile?.Title ?? "",
                responsibilities = profile?.Responsibilities ?? "",
                responsible = owner is long o && people.TryGetValue(o, out var n) ? new { id = o, name = n } : null,
            };
        }).ToList();
    }

    /// <summary>Channels the user can see (public ones, and ones they belong to), with unread and mention counts.</summary>
    public async Task<List<object>> ChannelsAsync(long companyId, long userId, CancellationToken ct)
    {
        await EnsureGeneralAsync(companyId, userId, ct);
        var mine = await _db.CollabChannelMembers.Where(m => m.UserId == userId).ToDictionaryAsync(m => m.ChannelId, m => m.LastReadAt, ct);
        var ids = mine.Keys.ToList();
        var channels = await _db.CollabChannels.Where(c => c.CompanyId == companyId && (ids.Contains(c.Id) || (c.Kind == "channel" && !c.Private)))
            .OrderByDescending(c => c.LastMessageAt).ToListAsync(ct);
        var dmIds = channels.Where(c => c.Kind == "dm").Select(c => c.Id).ToList();
        var dmMembers = await _db.CollabChannelMembers.Where(m => dmIds.Contains(m.ChannelId) && m.UserId != userId).ToListAsync(ct);
        var names = await NamesAsync(dmMembers.Select(m => m.UserId), ct);
        var tag = $",{userId},";
        var counts = new Dictionary<Guid, (int Unread, int Mentions)>();
        foreach (var c in channels.Where(c => mine.ContainsKey(c.Id)))
        {
            var since = mine[c.Id];
            if (c.LastMessageAt <= since) continue;
            var q = _db.CollabMessages.Where(m => m.ChannelId == c.Id && m.CreatedAt > since && m.UserId != userId && !m.Deleted);
            counts[c.Id] = (await q.CountAsync(m => m.ParentId == null, ct),
                await q.CountAsync(m => m.MentionsAll || (m.MentionIds != null && m.MentionIds.Contains(tag)), ct));
        }
        return channels.Select(c =>
        {
            var others = dmMembers.Where(m => m.ChannelId == c.Id).Select(m => m.UserId).ToList();
            var (unread, mentions) = counts.GetValueOrDefault(c.Id);
            return (object)new
            {
                id = c.Id, kind = c.Kind,
                name = c.Kind == "dm" ? (others.Count == 0 ? "Just you" : string.Join(", ", others.Select(o => names.GetValueOrDefault(o) ?? "Someone"))) : c.Name,
                topic = c.Topic, @private = c.Private, meetingId = c.MeetingId, member = mine.ContainsKey(c.Id),
                // a direct message counts every new message as a mention
                unread, mentions = c.Kind == "dm" ? unread : mentions, lastMessageAt = Utc(c.LastMessageAt),
                people = c.Kind == "dm" ? others : null,
            };
        }).ToList();
    }

    /// <summary>Every company has a #general channel everyone can read.</summary>
    private async Task EnsureGeneralAsync(long companyId, long userId, CancellationToken ct)
    {
        if (await _db.CollabChannels.AnyAsync(c => c.CompanyId == companyId && c.Kind == "channel" && c.Name == "general", ct)) return;
        _db.CollabChannels.Add(new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = companyId, Kind = "channel", Name = "general", Topic = "Company-wide announcements and chat", CreatedBy = userId });
        await _db.SaveChangesAsync(ct);
    }

    public async Task<object> CreateChannelAsync(long companyId, long userId, CollabChannelInput input, CancellationToken ct)
    {
        var name = Regex.Replace((input.Name ?? "").Trim().ToLowerInvariant().TrimStart('#'), @"[^a-z0-9_-]+", "-").Trim('-');
        if (name.Length == 0) throw new CollabException(400, "Give the channel a name.");
        if (name.Length > 80) name = name[..80];
        if (await _db.CollabChannels.AnyAsync(c => c.CompanyId == companyId && c.Kind == "channel" && c.Name == name, ct))
            throw new CollabException(409, $"#{name} already exists.");
        var c = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = companyId, Kind = "channel", Name = name, Topic = CleanTopic(input.Topic), Private = input.Private, CreatedBy = userId };
        _db.CollabChannels.Add(c);
        await AddMembersAsync(companyId, c.Id, input.Members.Append(userId), ct);
        await _db.SaveChangesAsync(ct);
        return new { id = c.Id };
    }

    /// <summary>Leave a channel (not a direct message or the meeting thread you organized).</summary>
    public async Task<object> LeaveAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        if (c.Kind == "dm") throw new CollabException(400, "You can't leave a direct message.");
        if (c.Kind == "meeting" && c.CreatedBy == userId) throw new CollabException(400, "You can't leave the chat of a meeting you organize.");
        var me = await _db.CollabChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == channelId && m.UserId == userId, ct);
        if (me != null)
        {
            _db.CollabChannelMembers.Remove(me);
            // access that came with the channel goes in the same save
            if (c.Kind == "channel" && c.Private) await CeremonyAccess.RevokeAsync(_db, companyId, channelId, userId, ct);
            await _db.SaveChangesAsync(ct);
        }
        return new { ok = true };
    }

    public async Task<object> UpdateChannelAsync(long companyId, long userId, Guid channelId, CollabChannelInput input, CancellationToken ct)
    {
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        if (c.Kind != "channel") throw new CollabException(400, "Only channels have a topic.");
        c.Topic = CleanTopic(input.Topic);
        if (input.Members.Count > 0) await AddMembersAsync(companyId, c.Id, input.Members, ct);
        await _db.SaveChangesAsync(ct);
        return new { ok = true };
    }

    /// <summary>The direct conversation between the user and these people (one-to-one or a group), created once.</summary>
    public async Task<object> DirectAsync(long companyId, long userId, List<long> people, CancellationToken ct)
    {
        var set = people.Append(userId).Distinct().OrderBy(x => x).ToList();
        var valid = await _db.Users.Where(u => u.CompanyId == companyId && set.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        if (valid.Count != set.Count) throw new CollabException(400, "Pick people from your company.");
        var candidates = await _db.CollabChannels.Where(c => c.CompanyId == companyId && c.Kind == "dm")
            .Where(c => _db.CollabChannelMembers.Any(m => m.ChannelId == c.Id && m.UserId == userId)).Select(c => c.Id).ToListAsync(ct);
        foreach (var id in candidates)
        {
            var members = await _db.CollabChannelMembers.Where(m => m.ChannelId == id).Select(m => m.UserId).OrderBy(x => x).ToListAsync(ct);
            if (members.SequenceEqual(set)) return new { id };
        }
        var c = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = companyId, Kind = "dm", Private = true, CreatedBy = userId };
        _db.CollabChannels.Add(c);
        await AddMembersAsync(companyId, c.Id, set, ct);
        await _db.SaveChangesAsync(ct);
        return new { id = c.Id };
    }

    /// <summary>A meeting's chat thread: organizer and invited ValuePulse users are members.</summary>
    public async Task<Guid> MeetingThreadAsync(long companyId, Guid meetingId, CancellationToken ct)
    {
        var existing = await _db.CollabChannels.Where(c => c.CompanyId == companyId && c.MeetingId == meetingId).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        if (existing is Guid id) return id;
        var m = await _db.CollabMeetings.FirstOrDefaultAsync(x => x.Id == meetingId && x.CompanyId == companyId, ct) ?? throw new CollabException(404, "Meeting not found.");
        var emails = m.Attendees.Select(a => a.Email).ToList();
        var byLogin = await _db.Users.Where(u => u.CompanyId == companyId && emails.Contains(u.Email.ToLower())).Select(u => u.Id).ToListAsync(ct);
        var byBox = await _db.CollabMailboxes.Where(b => b.CompanyId == companyId && emails.Contains(b.Address)).Select(b => b.UserId).ToListAsync(ct);
        var c = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = companyId, Kind = "meeting", Name = m.Title, Private = true, MeetingId = m.Id, CreatedBy = m.OrganizerUserId };
        _db.CollabChannels.Add(c);
        await AddMembersAsync(companyId, c.Id, byLogin.Concat(byBox).Append(m.OrganizerUserId), ct);
        await _db.SaveChangesAsync(ct);
        return c.Id;
    }

    private async Task AddMembersAsync(long companyId, Guid channelId, IEnumerable<long> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        var valid = await _db.Users.Where(u => u.CompanyId == companyId && ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        var have = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId).Select(m => m.UserId).ToListAsync(ct);
        var added = _db.ChangeTracker.Entries<CollabChannelMemberDb>().Where(e => e.State == EntityState.Added && e.Entity.ChannelId == channelId).Select(e => e.Entity.UserId);
        foreach (var u in valid.Except(have).Except(added).ToList()) _db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = channelId, UserId = u });
    }

    private async Task<CollabChannelDb> VisibleAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var c = await _db.CollabChannels.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new CollabException(404, "Conversation not found.");
        var member = await _db.CollabChannelMembers.AnyAsync(m => m.ChannelId == id && m.UserId == userId, ct);
        if (!member && (c.Kind != "channel" || c.Private)) throw new CollabException(403, "You're not in this conversation.");
        return c;
    }

    /// <summary>Channel ids the user may read: members, plus public channels of the company (for search filtering).</summary>
    public async Task<HashSet<Guid>> VisibleChannelIdsAsync(long companyId, long userId, CancellationToken ct)
    {
        var mine = await _db.CollabChannelMembers.Where(m => m.UserId == userId).Select(m => m.ChannelId).ToListAsync(ct);
        var ids = await _db.CollabChannels.Where(c => c.CompanyId == companyId && (mine.Contains(c.Id) || (c.Kind == "channel" && !c.Private))).Select(c => c.Id).ToListAsync(ct);
        return ids.ToHashSet();
    }

    // ---- messages ----

    /// <summary>The conversation's messages (thread replies are shown in their thread, not here).</summary>
    /// <summary>"Catch me up" on a channel: what you missed since you last read it (or the last 50 messages),
    /// threads included — summary, key points, what's asked of you, decisions.</summary>
    public async Task<object> CatchUpAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        var lastRead = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId && m.UserId == userId).Select(m => (DateTime?)m.LastReadAt).FirstOrDefaultAsync(ct);
        var q = _db.CollabMessages.Where(m => m.ChannelId == channelId && !m.Deleted);
        var fresh = lastRead is DateTime lr ? await q.Where(m => m.CreatedAt > lr && m.UserId != userId).CountAsync(ct) : 0;
        var rows = await (fresh >= 3 && lastRead is DateTime since ? q.Where(m => m.CreatedAt > since) : q).OrderByDescending(m => m.Id).Take(80).ToListAsync(ct);
        rows.Reverse();
        if (rows.Count == 0) return new { brief = (object?)null, count = 0, fresh };
        var names = await NamesAsync(rows.Select(r => r.UserId).Append(userId).Distinct(), ct);
        var me = names.GetValueOrDefault(userId) ?? "me";
        var sb = new System.Text.StringBuilder(CollabAi.Voice);
        sb.AppendLine($"\nCatch {me} up on the {(c.Kind == "dm" ? "conversation" : $"channel #{c.Name}")}{(fresh >= 3 ? " — the messages since they last read it" : "")}.");
        sb.AppendLine("Shape: {\"summary\": \"2-3 sentences\", \"points\": [\"key points\"], \"forYou\": [\"what is asked of " + me + ", with who asked\"], \"decisions\": [\"…\"]}");
        sb.AppendLine("Mentions look like @[Name](user:id) or @[Product](product:id); write them as plain names.");
        foreach (var r in rows)
            sb.AppendLine($"{r.CreatedAt:MMM d HH:mm} {(r.ParentId != null ? "  ↳ (thread reply) " : "")}{names.GetValueOrDefault(r.UserId) ?? "someone"}: {CollabAi.Clip(r.Body, 600)}");
        var json = await CollabAi.JsonAsync(_services, companyId, userId, sb.ToString(), 1000, ct);
        return new { brief = json, count = rows.Count, fresh };
    }

    public async Task<object> MessagesAsync(long companyId, long userId, Guid channelId, long? before, CancellationToken ct)
    {
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        var q = _db.CollabMessages.Where(m => m.ChannelId == channelId && !m.Deleted && m.ParentId == null);
        if (before is long b) q = q.Where(m => m.Id < b);
        var rows = await q.OrderByDescending(m => m.Id).Take(60).ToListAsync(ct);
        rows.Reverse();
        var members = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId).Select(m => m.UserId).ToListAsync(ct);
        var memberNames = await NamesAsync(members, ct);
        var memberImages = await ImagesAsync(members, ct);
        var lastRead = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId && m.UserId == userId).Select(m => (DateTime?)m.LastReadAt).FirstOrDefaultAsync(ct);
        return new
        {
            channel = new { id = c.Id, kind = c.Kind, name = c.Name, topic = c.Topic, @private = c.Private, meetingId = c.MeetingId },
            members = members.Select(u => new { id = u, name = memberNames.GetValueOrDefault(u), image = memberImages.GetValueOrDefault(u), online = CollabHub.IsOnline(u) }).ToList(),
            items = await DtosAsync(rows, userId, ct),
            more = rows.Count == 60,
            lastReadAt = lastRead == null ? (DateTime?)null : Utc(lastRead.Value),
        };
    }

    /// <summary>A thread: the message and its replies.</summary>
    public async Task<object> ThreadAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var parent = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == id, ct) ?? throw new CollabException(404, "Message not found.");
        await VisibleAsync(companyId, userId, parent.ChannelId, ct);
        var replies = await _db.CollabMessages.Where(m => m.ParentId == id && !m.Deleted).OrderBy(m => m.Id).ToListAsync(ct);
        var all = await DtosAsync(new[] { parent }.Concat(replies).ToList(), userId, ct);
        return new { parent = all[0], replies = all.Skip(1).ToList(), channelId = parent.ChannelId };
    }

    private const int MaxBody = 8000;
    private const int MaxTopic = 250;

    /// <summary>The one message-length rule for posting, editing and file captions: trimmed text, at most 8,000 characters.</summary>
    private static string CleanBody(string? body)
    {
        var b = (body ?? "").Trim();
        if (b.Length > MaxBody) throw new CollabException(400, "Messages are limited to 8,000 characters.");
        return b;
    }

    public static string CleanBodyPublic(string? body) => CleanBody(body);

    /// <summary>Throws 404/403 unless the person may read (and so post in) the conversation.</summary>
    public async Task EnsureVisibleAsync(long companyId, long userId, Guid channelId, CancellationToken ct) => await VisibleAsync(companyId, userId, channelId, ct);

    public Task<List<object>> MessageDtosAsync(List<CollabMessageDb> rows, long me, CancellationToken ct) => DtosAsync(rows, me, ct);

    private static string? CleanTopic(string? topic)
    {
        var t = string.IsNullOrWhiteSpace(topic) ? null : topic.Trim();
        if (t != null && t.Length > MaxTopic) throw new CollabException(400, "Topics are limited to 250 characters.");
        return t;
    }

    public async Task<object> PostAsync(long companyId, long userId, Guid channelId, CollabPostInput input, CancellationToken ct)
    {
        var body = CleanBody(input.Body);
        if (body.Length == 0) throw new CollabException(400, "Write a message.");
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        await AddMembersAsync(companyId, channelId, new[] { userId }, ct); // posting in a public channel joins it
        return await AddAsync(c, userId, body, input.ParentId, null, ct);
    }

    /// <summary>A message with link cards (e.g. a recording clip) from a person who may read the conversation.</summary>
    public async Task<(object Dto, long Id)> PostWithLinksAsync(long companyId, long userId, Guid channelId, string body, List<CollabLink> links, CancellationToken ct)
    {
        body = CleanBody(body);
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        await AddMembersAsync(companyId, channelId, new[] { userId }, ct);
        var dto = await AddAsync(c, userId, body, null, links, ct);
        var id = await _db.CollabMessages.Where(m => m.ChannelId == channelId && m.UserId == userId).OrderByDescending(m => m.Id).Select(m => m.Id).FirstAsync(ct);
        return (dto, id);
    }

    /// <summary>Files (and an optional message) posted to a conversation; the files are saved in the sender's WorkIQ.</summary>
    public async Task<object> PostFilesAsync(long companyId, long userId, Guid channelId, string? body, long? parentId, IReadOnlyList<IFormFile> files, CancellationToken ct)
    {
        if (files.Count == 0) throw new CollabException(400, "Pick a file.");
        if (files.Count > 10) throw new CollabException(400, "Ten files at a time at most.");
        var caption = CleanBody(body); // before anything is saved
        var c = await VisibleAsync(companyId, userId, channelId, ct);
        await AddMembersAsync(companyId, channelId, new[] { userId }, ct);
        var folder = await CollabFolders.GetAsync(_db, _files, companyId, userId, CollabFolders.Chat, ct);
        var links = new List<CollabLink>();
        foreach (var file in files)
        {
            if (file.Length > MaxFileBytes) throw new CollabException(413, $"{file.FileName} is over 100 MB.");
            await using var s = file.OpenReadStream();
            var type = string.IsNullOrWhiteSpace(file.ContentType) ? null : file.ContentType;
            var saved = await _files.CreateFileAsync(companyId, userId, folder, file.FileName, s, ct, MaxFileBytes, type);
            links.Add(new CollabLink("upload", saved.Id.ToString(), file.FileName, type, file.Length));
        }
        return await AddAsync(c, userId, caption, parentId, links, ct);
    }

    /// <summary>A file attached to a message, for anyone who can read the conversation.</summary>
    public async Task<(Stream Content, string Name, string Type)> FileAsync(long companyId, long userId, long messageId, Guid fileId, CancellationToken ct)
    {
        var msg = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == messageId && !m.Deleted, ct) ?? throw new CollabException(404, "Message not found.");
        await VisibleAsync(companyId, userId, msg.ChannelId, ct);
        var links = msg.Links == null ? new() : JsonSerializer.Deserialize<List<CollabLink>>(msg.Links, Json) ?? new();
        var link = links.FirstOrDefault(l => l.Kind == "upload" && l.Id == fileId.ToString()) ?? throw new CollabException(404, "File not found.");
        // read as the sender, who owns the file in WorkIQ
        var (content, name, type) = await _files.ReadAsync(companyId, msg.UserId, fileId, ct);
        return (content, name, link.ContentType ?? type);
    }

    /// <summary>A message from CollabIQ itself (user 0), e.g. "Recording ready" with links.</summary>
    public async Task PostSystemAsync(long companyId, Guid channelId, string body, List<CollabLink> links, CancellationToken ct)
    {
        var c = await _db.CollabChannels.FirstAsync(x => x.Id == channelId && x.CompanyId == companyId, ct);
        await AddAsync(c, 0, body, null, links, ct);
    }

    /// <summary>Like <see cref="PostSystemAsync"/>, and returns the new message's id.</summary>
    public async Task<long> PostSystemWithIdAsync(long companyId, Guid channelId, string body, List<CollabLink> links, CancellationToken ct)
    {
        await PostSystemAsync(companyId, channelId, body, links, ct);
        return await _db.CollabMessages.Where(m => m.ChannelId == channelId && m.UserId == 0).OrderByDescending(m => m.Id).Select(m => m.Id).FirstAsync(ct);
    }

    /// <summary>A message posted by an AI agent (its own account) into a conversation it was invited to (a meeting's chat).</summary>
    /// <param name="saved">runs once the message is saved (with anything else pending on the context), before the live update</param>
    public async Task<object> PostAsAgentAsync(long companyId, Guid channelId, long agentUserId, string body, CancellationToken ct, Func<Task>? saved = null)
    {
        var c = await _db.CollabChannels.FirstOrDefaultAsync(x => x.Id == channelId && x.CompanyId == companyId && x.Kind == "meeting", ct)
            ?? throw new CollabException(404, "Meeting chat not found.");
        await AddMembersAsync(companyId, channelId, new[] { agentUserId }, ct);
        return await AddAsync(c, agentUserId, body.Length > 8000 ? body[..8000] : body, null, null, ct, saved);
    }

    /// <summary>What an agent is told after posting. The same words whoever is on Do not disturb or has the conversation
    /// muted, so an agent can never learn a person's settings from it.</summary>
    public const string AgentDeliveryNote = "Delivered. Each person's own notification settings apply, so it may have been delivered silently.";

    /// <summary>An agent's post and what it is told about delivery. Notifications follow each person's own settings
    /// (Do not disturb, level): the live message carries no sound of its own, so it reaches a person silently when they
    /// asked for that, and it never moves the launcher count (see <see cref="UnreadTotalAsync"/>).</summary>
    public async Task<object> PostAsAgentReportedAsync(long companyId, Guid channelId, long agentUserId, string body, CancellationToken ct, Func<Task>? saved = null)
    {
        var message = await PostAsAgentAsync(companyId, channelId, agentUserId, body, ct, saved);
        return new { message, delivery = "silent-aware", note = AgentDeliveryNote };
    }

    private async Task<object> AddAsync(CollabChannelDb c, long userId, string body, long? parentId, List<CollabLink>? links, CancellationToken ct, Func<Task>? saved = null)
    {
        CollabMessageDb? parent = null;
        if (parentId is long pid)
        {
            parent = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == pid && m.ChannelId == c.Id && !m.Deleted, ct)
                ?? throw new CollabException(404, "The message you replied to is gone.");
            if (parent.ParentId != null) parent = await _db.CollabMessages.FirstAsync(m => m.Id == parent.ParentId, ct); // replies to replies go to the thread
        }
        // an agent can't bring anyone into a meeting chat: what it writes there (often quoted text) mentions nobody
        if (await IsAgentInMeetingAsync(c, userId, ct)) body = WithoutMentions(body);
        var (ids, all) = Mentions(body);
        var msg = new CollabMessageDb
        {
            ChannelId = c.Id, UserId = userId, Body = body, ParentId = parent?.Id,
            Links = links == null ? null : JsonSerializer.Serialize(links, Json),
            MentionIds = ids.Count == 0 ? null : "," + string.Join(",", ids) + ",", MentionsAll = all,
        };
        _db.CollabMessages.Add(msg);
        if (parent != null) { parent.ReplyCount++; parent.LastReplyAt = msg.CreatedAt; }
        else c.LastMessageAt = msg.CreatedAt;
        var me = await _db.CollabChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == c.Id && m.UserId == userId, ct);
        if (me != null && parent == null) me.LastReadAt = msg.CreatedAt;
        // people @mentioned in a channel they can see join it, so they get the message
        // agents are the exception: a mention never adds one, so it is only woken where someone put it
        // and what an agent writes never changes who can read: its text may come from someone's injected instructions
        var agentIds = ids.Count == 0 ? new List<long>() : await _db.AgentProfiles.Where(a => a.CompanyId == c.CompanyId).Select(a => a.UserId).ToListAsync(ct);
        if (ids.Count > 0 && !agentIds.Contains(userId) && (c.Kind != "channel" || !c.Private)) await AddMembersAsync(c.CompanyId, c.Id, ids.Except(agentIds), ct);
        await _db.SaveChangesAsync(ct);
        if (saved != null) await saved();
        // people mentioned by name get an item in the notification centre (agents are woken by their own events instead)
        if (userId != 0 && ids.Count > 0 && _services?.GetService<Notifications.NotificationEmitter>() is { } centre)
        {
            var who = (await NamesAsync(new[] { userId }, ct)).GetValueOrDefault(userId) ?? "Someone";
            await centre.EmitAsync(new Notifications.NotifyEvent(c.CompanyId, "mention", "message", msg.Id.ToString(), "mention", userId,
                $"{who} mentioned you", c.Kind == "dm" ? "Direct message" : c.Name, ids.Except(agentIds).ToList()));
        }
        if (userId != 0 && _services?.GetService<Agents.AgentEventService>() is { } agentEvents) await agentEvents.OnChatAsync(c, msg);
        var dto = (await DtosAsync(new List<CollabMessageDb> { msg }, userId, ct))[0];
        await BroadcastAsync(c.Id, dto, false, parent == null ? null : (await DtosAsync(new List<CollabMessageDb> { parent }, userId, ct))[0], ct);
        _index.Queue(msg.Id);
        return dto;
    }

    /// <summary>The message, if the user can see its conversation; otherwise 404 (its existence isn't revealed).</summary>
    public async Task<CollabMessageDb> LinkTargetAsync(long companyId, long userId, long messageId, CancellationToken ct)
    {
        var msg = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == messageId && !m.Deleted, ct);
        if (msg == null || !(await VisibleChannelIdsAsync(companyId, userId, ct)).Contains(msg.ChannelId))
            throw new CollabException(404, "Work item not found.");
        return msg;
    }

    /// <summary>Adds a link card under a message (once per target); the message text is left as it is.</summary>
    public async Task<bool> AddLinkAsync(long companyId, long userId, long messageId, CollabLink link, CancellationToken ct)
    {
        var msg = await LinkTargetAsync(companyId, userId, messageId, ct);
        // All cards share one column, so calls that run together must not save over each other: read what is stored now
        // (not the copy this request loaded earlier) and write only if it is still that, else read again. A failed
        // attempt means another card got in, so the limit is only reached on a very busy message.
        for (var attempt = 1; ; attempt++)
        {
            var stored = await _db.CollabMessages.AsNoTracking().Where(m => m.Id == messageId).Select(m => m.Links).FirstAsync(ct);
            var links = stored == null ? new() : JsonSerializer.Deserialize<List<CollabLink>>(stored, Json) ?? new();
            if (links.Any(l => l.Kind == link.Kind && l.Id == link.Id)) return false;
            links.Add(link);
            if (await ReplaceLinksAsync(messageId, stored, JsonSerializer.Serialize(links, Json), ct)) break;
            if (attempt == 20) throw new CollabException(409, "The work item is busy. Try again.");
        }
        await _db.Entry(msg).ReloadAsync(ct);
        var dto = (await DtosAsync(new List<CollabMessageDb> { msg }, userId, ct))[0];
        await BroadcastAsync(msg.ChannelId, dto, true, null, ct);
        return true;
    }

    /// <summary>
    /// Writes a message's links only if they are still <paramref name="expected"/>, in one statement; false when another
    /// save got there first. Virtual so a test can hold two writers here.
    /// </summary>
    protected virtual async Task<bool> ReplaceLinksAsync(long messageId, string? expected, string links, CancellationToken ct)
    {
        var message = _db.CollabMessages.Where(m => m.Id == messageId && m.Links == expected);
        if (_db.Database.IsRelational())
            return await message.ExecuteUpdateAsync(u => u.SetProperty(m => m.Links, links), ct) == 1;
        // the in-memory database of the tests has no bulk update
        if (!await message.AsNoTracking().AnyAsync(ct)) return false;
        var row = await _db.CollabMessages.FirstAsync(m => m.Id == messageId, ct);
        row.Links = links;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private static (List<long> Ids, bool All) Mentions(string body) =>
        (MentionRx.Matches(body).Where(m => m.Groups[2].Value == "user").Select(m => long.Parse(m.Groups[3].Value)).Distinct().ToList(), AllRx.IsMatch(body));

    private async Task<bool> IsAgentInMeetingAsync(CollabChannelDb c, long userId, CancellationToken ct) =>
        c.Kind == "meeting" && await _db.Users.AnyAsync(u => u.Id == userId && u.Kind == "service" && u.Name != null && u.Name.EndsWith(CollabAgentService.Suffix), ct);

    /// <summary>The text with its mentions as plain words: nobody is added, pinged or notified by it.</summary>
    public static string WithoutMentions(string body) => LiveAtRx.Replace(PlainText(body), "");

    private async Task BroadcastAsync(Guid channelId, object dto, bool changed, object? parent, CancellationToken ct)
    {
        var to = await _db.CollabChannelMembers.Where(m => m.ChannelId == channelId).Select(m => m.UserId.ToString()).ToListAsync(ct);
        await _hub.Clients.Users(to).SendAsync("collabMessage", new { channelId, message = dto, changed, parent }, ct);
    }

    public async Task<object> EditAsync(long companyId, long userId, long id, string? body, bool delete, CancellationToken ct)
    {
        var msg = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == id, ct) ?? throw new CollabException(404, "Message not found.");
        await VisibleAsync(companyId, userId, msg.ChannelId, ct);
        if (msg.UserId != userId) throw new CollabException(403, "You can only change your own messages.");
        if (delete)
        {
            msg.Deleted = true;
            if (msg.ParentId is long p && await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == p, ct) is { } parent)
                parent.ReplyCount = Math.Max(0, parent.ReplyCount - 1);
        }
        else
        {
            var b = CleanBody(body);
            if (b.Length == 0) throw new CollabException(400, "Write a message.");
            var channel = await _db.CollabChannels.FirstAsync(x => x.Id == msg.ChannelId, ct);
            if (await IsAgentInMeetingAsync(channel, userId, ct)) b = WithoutMentions(b);
            msg.Body = b; msg.EditedAt = DateTime.UtcNow;
            var (ids, all) = Mentions(b);
            msg.MentionIds = ids.Count == 0 ? null : "," + string.Join(",", ids) + ",";
            msg.MentionsAll = all;
        }
        await _db.SaveChangesAsync(ct);
        if (_services?.GetService<Agents.AgentEventService>() is { } agentEvents)
        {
            if (delete) await agentEvents.OnSourceRemovedAsync(companyId, "chat", msg.Id.ToString());
            else await agentEvents.OnSourceEditedAsync(companyId, "chat", msg.Id.ToString(), msg.Body);
        }
        var dto = (await DtosAsync(new List<CollabMessageDb> { msg }, userId, ct))[0];
        await BroadcastAsync(msg.ChannelId, dto, true, null, ct);
        if (delete) _index.QueueRemove(msg.Id); else _index.Queue(msg.Id);
        return dto;
    }

    /// <summary>Add the emoji reaction, or take it back if it's already there.</summary>
    public async Task<object> ReactAsync(long companyId, long userId, long id, string emoji, CancellationToken ct)
    {
        emoji = (emoji ?? "").Trim();
        if (emoji.Length == 0 || emoji.Length > 32) throw new CollabException(400, "Pick an emoji.");
        var msg = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == id && !m.Deleted, ct) ?? throw new CollabException(404, "Message not found.");
        await VisibleAsync(companyId, userId, msg.ChannelId, ct);
        var have = await _db.CollabReactions.FirstOrDefaultAsync(r => r.MessageId == id && r.UserId == userId && r.Emoji == emoji, ct);
        if (have != null) _db.CollabReactions.Remove(have);
        else _db.CollabReactions.Add(new CollabReactionDb { MessageId = id, UserId = userId, Emoji = emoji });
        await _db.SaveChangesAsync(ct);
        var dto = (await DtosAsync(new List<CollabMessageDb> { msg }, userId, ct))[0];
        await BroadcastAsync(msg.ChannelId, dto, true, null, ct);
        return dto;
    }

    public async Task<object> ReadAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        await VisibleAsync(companyId, userId, channelId, ct);
        var me = await _db.CollabChannelMembers.FirstOrDefaultAsync(m => m.ChannelId == channelId && m.UserId == userId, ct);
        if (me != null) { me.LastReadAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct); }
        return new { ok = true };
    }

    public async Task<int> UnreadTotalAsync(long companyId, long userId, CancellationToken ct)
    {
        // the launcher count follows the person's own focus settings: nothing on Do not disturb; on a muted or
        // mentions-only conversation only what mentions them (a direct message counts every message)
        var mine = await _db.CollabChannelMembers.Where(m => m.UserId == userId).ToListAsync(ct);
        var f = await _db.CollabFocus.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (f != null && FocusRules.DndActive(f.Dnd, f.DndUntil, DateTime.UtcNow)) return 0;
        var levels = await _db.CollabChannelLevels.AsNoTracking().Where(l => l.UserId == userId).ToDictionaryAsync(l => l.ChannelId, l => l.Level, ct);
        var dms = await _db.CollabChannels.Where(c => c.Kind == "dm" && mine.Select(m => m.ChannelId).Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
        var tag = $",{userId},";
        var n = 0;
        foreach (var m in mine)
        {
            var q = _db.CollabMessages.Where(x => x.ChannelId == m.ChannelId && x.CreatedAt > m.LastReadAt && x.UserId != userId && !x.Deleted && x.ParentId == null);
            var level = levels.GetValueOrDefault(m.ChannelId, "all");
            if (level == "all" || dms.Contains(m.ChannelId) && level != "muted") n += await q.CountAsync(ct);
            else n += await q.CountAsync(x => x.MentionsAll || (x.MentionIds != null && x.MentionIds.Contains(tag)), ct);
        }
        return n;
    }

    /// <summary>Pin or unpin a message in its conversation.</summary>
    public async Task<object> PinAsync(long companyId, long userId, long id, CancellationToken ct)
    {
        var msg = await _db.CollabMessages.FirstOrDefaultAsync(m => m.Id == id && !m.Deleted, ct) ?? throw new CollabException(404, "Message not found.");
        await VisibleAsync(companyId, userId, msg.ChannelId, ct);
        if (msg.PinnedAt == null) { msg.PinnedAt = DateTime.UtcNow; msg.PinnedBy = userId; }
        else { msg.PinnedAt = null; msg.PinnedBy = null; }
        await _db.SaveChangesAsync(ct);
        var dto = (await DtosAsync(new List<CollabMessageDb> { msg }, userId, ct))[0];
        await BroadcastAsync(msg.ChannelId, dto, true, null, ct);
        return dto;
    }

    public async Task<List<object>> PinsAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        await VisibleAsync(companyId, userId, channelId, ct);
        var rows = await _db.CollabMessages.Where(m => m.ChannelId == channelId && m.PinnedAt != null && !m.Deleted).OrderByDescending(m => m.PinnedAt).Take(100).ToListAsync(ct);
        return await DtosAsync(rows, userId, ct);
    }

    /// <summary>Files and images shared in the conversation (Files tab), newest first.</summary>
    public async Task<List<object>> FilesAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        await VisibleAsync(companyId, userId, channelId, ct);
        var rows = await _db.CollabMessages.Where(m => m.ChannelId == channelId && m.Links != null && m.Links.Contains("\"upload\"") && !m.Deleted).OrderByDescending(m => m.Id).Take(200).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(r => r.UserId), ct);
        return rows.SelectMany(m => (JsonSerializer.Deserialize<List<CollabLink>>(m.Links!, Json) ?? new()).Where(l => l.Kind == "upload")
            .Select(l => (object)new { messageId = m.Id, author = names.GetValueOrDefault(m.UserId), createdAt = Utc(m.CreatedAt), file = l })).ToList();
    }

    /// <summary>Activity: mentions of me, replies in threads I'm part of, and reactions to my messages.</summary>
    public async Task<List<object>> ActivityAsync(long companyId, long userId, CancellationToken ct)
    {
        var visible = (await VisibleChannelIdsAsync(companyId, userId, ct)).ToList();
        var tag = $",{userId},";
        var since = DateTime.UtcNow.AddDays(-30);
        var mentions = await _db.CollabMessages.Where(m => visible.Contains(m.ChannelId) && !m.Deleted && m.UserId != userId && m.CreatedAt > since
            && (m.MentionsAll || (m.MentionIds != null && m.MentionIds.Contains(tag)))).OrderByDescending(m => m.Id).Take(50).ToListAsync(ct);
        var myThreads = await _db.CollabMessages.Where(m => visible.Contains(m.ChannelId) && m.UserId == userId && !m.Deleted)
            .Select(m => m.ParentId ?? m.Id).Distinct().ToListAsync(ct);
        var replies = await _db.CollabMessages.Where(m => m.ParentId != null && myThreads.Contains(m.ParentId.Value) && m.UserId != userId && !m.Deleted && m.CreatedAt > since)
            .OrderByDescending(m => m.Id).Take(50).ToListAsync(ct);
        var mine = await _db.CollabMessages.Where(m => m.UserId == userId && !m.Deleted && visible.Contains(m.ChannelId)).Select(m => m.Id).ToListAsync(ct);
        var reactions = await _db.CollabReactions.Where(r => mine.Contains(r.MessageId) && r.UserId != userId && r.CreatedAt > since).OrderByDescending(r => r.Id).Take(50).ToListAsync(ct);
        var reacted = await _db.CollabMessages.Where(m => reactions.Select(r => r.MessageId).Contains(m.Id)).ToListAsync(ct);
        var all = mentions.Concat(replies).Concat(reacted).DistinctBy(m => m.Id).ToList();
        var dtos = (await DtosAsync(all, userId, ct)).Zip(all).ToDictionary(x => x.Second.Id, x => x.First);
        var channels = await _db.CollabChannels.Where(c => all.Select(m => m.ChannelId).Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var names = await NamesAsync(reactions.Select(r => r.UserId), ct);
        string Where(Guid id) => channels.TryGetValue(id, out var c) ? (c.Kind == "channel" ? "#" + c.Name : c.Kind == "dm" ? "Direct message" : c.Name ?? "") : "";
        var items = new List<(DateTime At, object Item)>();
        foreach (var m in mentions) items.Add((m.CreatedAt, new { kind = "mention", at = Utc(m.CreatedAt), channelId = m.ChannelId, where = Where(m.ChannelId), message = dtos[m.Id] }));
        foreach (var m in replies) items.Add((m.CreatedAt, new { kind = "reply", at = Utc(m.CreatedAt), channelId = m.ChannelId, where = Where(m.ChannelId), message = dtos[m.Id] }));
        foreach (var g in reactions.GroupBy(r => (r.MessageId, r.Emoji)))
        {
            var m = reacted.First(x => x.Id == g.Key.MessageId);
            items.Add((g.Max(r => r.CreatedAt), new { kind = "reaction", at = Utc(g.Max(r => r.CreatedAt)), channelId = m.ChannelId, where = Where(m.ChannelId), message = dtos[m.Id], emoji = g.Key.Emoji, by = g.Select(r => names.GetValueOrDefault(r.UserId)).Distinct().ToList() }));
        }
        return items.OrderByDescending(x => x.At).Take(60).Select(x => x.Item).ToList();
    }

    /// <summary>Threads I started or replied to, latest activity first.</summary>
    public async Task<List<object>> ThreadsAsync(long companyId, long userId, CancellationToken ct)
    {
        var tag = $",{userId},";
        var visible = (await VisibleChannelIdsAsync(companyId, userId, ct)).ToList();
        var parents = await _db.CollabMessages.Where(m => visible.Contains(m.ChannelId) && !m.Deleted && m.ReplyCount > 0
            && (m.UserId == userId || m.MentionsAll || (m.MentionIds != null && m.MentionIds.Contains(tag))
                || _db.CollabMessages.Any(r => r.ParentId == m.Id && (r.UserId == userId || (r.MentionIds != null && r.MentionIds.Contains(tag))))))
            .OrderByDescending(m => m.LastReplyAt).Take(40).ToListAsync(ct);
        var dtos = await DtosAsync(parents, userId, ct);
        var channels = await _db.CollabChannels.Where(c => parents.Select(m => m.ChannelId).Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var lastReplies = new List<object?>();
        foreach (var p in parents)
        {
            var last = await _db.CollabMessages.Where(r => r.ParentId == p.Id && !r.Deleted).OrderByDescending(r => r.Id).Take(2).ToListAsync(ct);
            lastReplies.Add(last.Count == 0 ? null : await DtosAsync(last.OrderBy(x => x.Id).ToList(), userId, ct));
        }
        return parents.Select((p, i) => (object)new
        {
            channelId = p.ChannelId, where = channels[p.ChannelId].Kind == "channel" ? "#" + channels[p.ChannelId].Name : channels[p.ChannelId].Kind == "dm" ? "Direct message" : channels[p.ChannelId].Name,
            parent = dtos[i], latest = lastReplies[i],
        }).ToList();
    }

    /// <summary>Messages matching the words, in conversations the user can read, newest first.</summary>
    public async Task<List<object>> SearchAsync(long companyId, long userId, string q, CancellationToken ct)
    {
        q = (q ?? "").Trim();
        if (q.Length < 2) return new();
        var visible = await VisibleChannelIdsAsync(companyId, userId, ct);
        var ids = visible.ToList();
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6).ToList();
        var query = _db.CollabMessages.Where(m => ids.Contains(m.ChannelId) && !m.Deleted);
        foreach (var w in words)
        {
            var like = "%" + w.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(m => EF.Functions.ILike(m.Body, like));
        }
        var rows = await query.OrderByDescending(m => m.Id).Take(50).ToListAsync(ct);
        var channelIds = rows.Select(r => r.ChannelId).Distinct().ToList();
        var channels = await _db.CollabChannels.Where(c => channelIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var dtos = await DtosAsync(rows, userId, ct);
        return rows.Select((r, i) => (object)new
        {
            message = dtos[i], channelId = r.ChannelId, channelKind = channels[r.ChannelId].Kind,
            channelName = channels[r.ChannelId].Kind == "dm" ? "Direct message" : channels[r.ChannelId].Name,
        }).ToList();
    }

    // ---- shaping ----

    private async Task<List<object>> DtosAsync(List<CollabMessageDb> rows, long me, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var reactions = await _db.CollabReactions.Where(r => ids.Contains(r.MessageId)).OrderBy(r => r.Id).ToListAsync(ct);
        var mentioned = rows.SelectMany(r => MentionRx.Matches(r.Body).Where(m => m.Groups[2].Value == "user").Select(m => long.Parse(m.Groups[3].Value)));
        var names = await NamesAsync(rows.Select(r => r.UserId).Concat(reactions.Select(r => r.UserId)).Concat(mentioned), ct);
        var images = await ImagesAsync(rows.Select(r => r.UserId), ct);
        var replyIds = rows.Where(r => r.ReplyCount > 0).Select(r => r.Id).ToList();
        var repliers = replyIds.Count == 0 ? new Dictionary<long, List<long>>()
            : (await _db.CollabMessages.Where(m => m.ParentId != null && replyIds.Contains(m.ParentId.Value) && !m.Deleted).Select(m => new { m.ParentId, m.UserId }).ToListAsync(ct))
                .GroupBy(x => x.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.UserId).Distinct().Take(4).ToList());
        return rows.Select(m => (object)new
        {
            id = m.Id, userId = m.UserId, author = names.GetValueOrDefault(m.UserId) ?? "Someone", image = images.GetValueOrDefault(m.UserId), body = m.Deleted ? "" : m.Body,
            parentId = m.ParentId, createdAt = Utc(m.CreatedAt), editedAt = m.EditedAt == null ? (DateTime?)null : Utc(m.EditedAt.Value),
            deleted = m.Deleted, links = m.Links == null ? null : JsonSerializer.Deserialize<List<CollabLink>>(m.Links, Json),
            replyCount = m.ReplyCount, lastReplyAt = m.LastReplyAt == null ? (DateTime?)null : Utc(m.LastReplyAt.Value),
            replyUsers = repliers.GetValueOrDefault(m.Id)?.Select(u => names.GetValueOrDefault(u) ?? "").ToList(),
            mentionsMe = m.MentionsAll || (m.MentionIds?.Contains($",{me},") ?? false),
            pinned = m.PinnedAt != null,
            reactions = reactions.Where(r => r.MessageId == m.Id).GroupBy(r => r.Emoji).Select(g => new
            {
                emoji = g.Key, count = g.Count(), mine = g.Any(r => r.UserId == me), names = g.Select(r => names.GetValueOrDefault(r.UserId) ?? "").ToList(),
            }).ToList(),
        }).ToList();
    }

    /// <summary>Profile picture addresses (people and integrations share Users.Image); users without one are left out.</summary>
    private async Task<Dictionary<long, string?>> ImagesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        var files = await _db.Users.Where(u => set.Contains(u.Id) && u.Image != null && u.Image != "").Select(u => new { u.Id, u.Image }).ToListAsync(ct);
        var blob = new ValuePulse.Backend.Shared.AzureBlobStorage(ValuePulse.Backend.Shared.ContainerNames.maincontainer);
        return files.ToDictionary(f => f.Id, f => ValuePulse.Backend.API.Services.Auth.AvatarImage.Url(blob, f.Image));
    }

    private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        var d = await _db.Users.Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
        d[0] = "CollabIQ";
        return d;
    }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    /// <summary>A message as plain text for search: mentions become their names.</summary>
    public static string PlainText(string body) => MentionRx.Replace(body, m => "@" + m.Groups[1].Value);
}

/// <summary>
/// Puts chat messages into PulseIQ enterprise search (the same Qdrant collection as files and products), one point per
/// message. Search keeps only messages from conversations the asker can read (payload collab_channel_id).
/// </summary>
public sealed class CollabChatIndexer
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CollabChatIndexer> _log;
    public CollabChatIndexer(IServiceScopeFactory scopes, ILogger<CollabChatIndexer> log) { _scopes = scopes; _log = log; }

    public void Queue(long messageId) => _ = Task.Run(async () =>
    {
        try { await IndexAsync(messageId); }
        catch (Exception ex) { _log.LogWarning(ex, "CollabIQ chat index failed for {Message}", messageId); }
    });

    public void QueueRemove(long messageId) => _ = Task.Run(async () =>
    {
        try
        {
            using var scope = _scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<QdrantVectorService>().DeleteByPayloadAsync(WorkIqIndexer.Collection, "collab_message_id", messageId.ToString());
        }
        catch (Exception ex) { _log.LogWarning(ex, "CollabIQ chat unindex failed for {Message}", messageId); }
    });

    private async Task IndexAsync(long messageId)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var qdrant = scope.ServiceProvider.GetRequiredService<QdrantVectorService>();
        var m = await db.CollabMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == messageId);
        await qdrant.DeleteByPayloadAsync(WorkIqIndexer.Collection, "collab_message_id", messageId.ToString());
        if (m == null || m.Deleted) return;
        var text = CollabChatService.PlainText(m.Body).Trim();
        var links = m.Links == null ? new List<CollabLink>() : JsonSerializer.Deserialize<List<CollabLink>>(m.Links, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new();
        if (links.Count > 0) text += "\n" + string.Join(", ", links.Select(l => l.Title));
        if (text.Length < 3) return;
        var c = await db.CollabChannels.AsNoTracking().FirstAsync(x => x.Id == m.ChannelId);
        var author = m.UserId == 0 ? "CollabIQ" : await db.Users.AsNoTracking().Where(u => u.Id == m.UserId).Select(u => u.Name).FirstOrDefaultAsync() ?? "";
        var where = c.Kind == "channel" ? $"#{c.Name}" : c.Kind == "meeting" ? $"Meeting chat: {c.Name}" : "Direct message";
        var embed = scope.ServiceProvider.GetRequiredService<AzureOpenAIEmbeddingService>();
        var vector = await embed.GetEmbeddingAsync($"Chat message in {where} from {author}: {text}");
        await qdrant.UpsertUniversalDocumentsAsync(WorkIqIndexer.Collection, new List<UniversalSearchDocument>
        {
            new()
            {
                Id = $"CollabMessage/{m.Id}", Type = "Chat", SubType = "CollabIQ", Name = $"{where} · {author}",
                Description = text.Length > 1600 ? text[..1600] : text,
                Route = $"/collab/chat?c={c.Id}&m={(m.ParentId ?? m.Id)}" + (m.ParentId != null ? $"&t={m.ParentId}" : ""),
                DenseVector = vector.ToArray(), SparseVector = qdrant.GenerateSparseVector($"{where} {author} {text}"),
                TenantId = c.CompanyId, Owner = author,
                AdditionalPayload = new Dictionary<string, object>
                {
                    { "collab_message_id", m.Id.ToString() }, { "collab_channel_id", c.Id.ToString() },
                    { "updated", (m.EditedAt ?? m.CreatedAt).ToString("o") }, { "text", text },
                },
            },
        });
    }
}
