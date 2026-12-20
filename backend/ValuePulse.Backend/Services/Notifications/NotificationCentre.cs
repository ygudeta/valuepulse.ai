using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Notifications;

public sealed class NotificationException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>Something that already happened, for the people it should reach. Nobody is notified about their own action.</summary>
public sealed record NotifyEvent(long CompanyId, string Type, string SourceKind, string SourceId, string EventKey, long? ActorId,
    string Title, string? Detail, IReadOnlyCollection<long> Recipients);

public sealed record NotificationView(long Id, string Type, string SourceKind, string SourceId, string Title, string? Detail,
    long? ActorId, string? Actor, bool ActorIsAgent, DateTime CreatedAt, bool Read, string Link);

public sealed record NotificationPage(List<NotificationView> Items, int Unread, bool HasMore);

/// <summary>
/// The notification centre: one list per person of what needs them. Items are written by the places that already
/// handle these events; a person only ever lists, counts and opens their own items, and an item whose source they can
/// no longer see is left out of every answer and every live push.
/// </summary>
public sealed class NotificationCentre
{
    public static readonly string[] Types = { "approval", "mention", "assigned", "agent_finished", "agent_failed", "job_failed", "agent_budget", "data_monitor" };
    public const int UnreadCap = 200, RetentionDays = 90, PageMax = 50;

    private readonly AppDbContext _db;
    private readonly IServiceProvider _services;
    private readonly IHubContext<CollabHub> _hub;

    public NotificationCentre(AppDbContext db, IServiceProvider services, IHubContext<CollabHub> hub)
    { _db = db; _services = services; _hub = hub; }

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static string Cut(string? s, int max) => string.IsNullOrWhiteSpace(s) ? "" : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

    // ------------------------------------------------------------------ write

    /// <summary>Adds one item per recipient (once per source event), then pushes it to the person who can see it.</summary>
    public async Task WriteAsync(NotifyEvent e, CancellationToken ct = default)
    {
        var recipients = e.Recipients.Where(r => r > 0 && r != e.ActorId).Distinct().ToList();
        if (recipients.Count == 0 || !Types.Contains(e.Type)) return;
        var off = await _db.NotificationPreferences.AsNoTracking()
            .Where(p => p.CompanyId == e.CompanyId && p.Type == e.Type && !p.Enabled && recipients.Contains(p.UserId)).Select(p => p.UserId).ToListAsync(ct);
        // only people of this company, and not the provider's support account
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == e.CompanyId && recipients.Contains(u.Id) && u.Kind != "service" && u.Kind != "support")
            .Select(u => u.Id).ToListAsync(ct);
        var created = new List<NotificationDb>();
        foreach (var user in recipients.Where(r => people.Contains(r) && !off.Contains(r)))
        {
            var same = await _db.Notifications.AsNoTracking().AnyAsync(n => n.CompanyId == e.CompanyId && n.UserId == user && n.Type == e.Type
                && n.SourceKind == e.SourceKind && n.SourceId == e.SourceId && n.EventKey == e.EventKey, ct);
            if (same) continue;
            var row = new NotificationDb
            {
                CompanyId = e.CompanyId, UserId = user, Type = e.Type, SourceKind = e.SourceKind, SourceId = e.SourceId, EventKey = Cut(e.EventKey, 100),
                ActorId = e.ActorId, Title = Cut(e.Title, 200), Detail = e.Detail == null ? null : Cut(e.Detail, 300),
            };
            _db.Notifications.Add(row);
            created.Add(row);
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                // the same event was written by another call between the check and the save
                _db.Entry(row).State = EntityState.Detached;
                created.Remove(row);
                continue;
            }
            await TrimAsync(e.CompanyId, user, ct);
        }
        foreach (var row in created) await PushAsync(row, ct);
    }

    /// <summary>Keeps at most <see cref="UnreadCap"/> unread items per person (the oldest go) and drops what is past retention.</summary>
    private async Task TrimAsync(long company, long user, CancellationToken ct)
    {
        var old = DateTime.UtcNow.AddDays(-RetentionDays);
        var drop = await _db.Notifications.Where(n => n.CompanyId == company && n.UserId == user && n.CreatedAt < old).ToListAsync(ct);
        var unread = await _db.Notifications.Where(n => n.CompanyId == company && n.UserId == user && n.ReadAt == null)
            .OrderByDescending(n => n.Id).Skip(UnreadCap).ToListAsync(ct);
        if (drop.Count + unread.Count == 0) return;
        _db.Notifications.RemoveRange(drop.Concat(unread).DistinctBy(n => n.Id));
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Live update to the target person only. The source is checked again first, so nothing hidden is ever sent.</summary>
    private async Task PushAsync(NotificationDb row, CancellationToken ct)
    {
        try
        {
            var visible = await VisibleIdsAsync(row.CompanyId, row.UserId, null, new List<NotificationDb> { row }, ct);
            if (!visible.Contains(row.Id)) return;
            var count = await CountAsync(row.CompanyId, row.UserId, null, ct);
            var view = (await ViewsAsync(row.CompanyId, new List<NotificationDb> { row }, ct))[0];
            await _hub.Clients.User(row.UserId.ToString()).SendAsync("notification", new { count, item = view }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _services.GetService<ILogger<NotificationCentre>>()?.LogWarning(ex, "Notification push failed");
        }
    }

    // ------------------------------------------------------------------ visibility

    /// <summary>
    /// Which of these items the person can still see at their source, using the source module's own rule. Without a
    /// signed-in <paramref name="principal"/> (a push from another request) jobs fall back to ownership.
    /// </summary>
    public async Task<HashSet<long>> VisibleIdsAsync(long company, long user, ClaimsPrincipal? principal, List<NotificationDb> rows, CancellationToken ct)
    {
        var ok = new HashSet<long>();
        if (rows.Count == 0) return ok;
        string[] Ids(string kind) => rows.Where(r => r.SourceKind == kind).Select(r => r.SourceId).Distinct().ToArray();
        static List<long> Longs(IEnumerable<string> ids) => ids.Select(i => long.TryParse(i, out var v) ? v : -1).Where(v => v > 0).ToList();

        if (Ids("approval").Length > 0)
        {
            try
            {
                var visible = (await _services.GetRequiredService<ApprovalService>().ListAsync(new ApprovalCaller(user, company, false, principal ?? new ClaimsPrincipal()), ct))
                    .Select(i => i.Id.ToString()).ToHashSet();
                foreach (var r in rows.Where(r => r.SourceKind == "approval" && visible.Contains(r.SourceId))) ok.Add(r.Id);
            }
            catch (ApprovalException) { }
        }

        var messages = Longs(Ids("message"));
        if (messages.Count > 0)
        {
            // the chat's own rule: members, plus public channels of the company
            var mine = await _db.CollabChannelMembers.AsNoTracking().Where(m => m.UserId == user).Select(m => m.ChannelId).ToListAsync(ct);
            var channels = (await _db.CollabChannels.AsNoTracking().Where(c => c.CompanyId == company && (mine.Contains(c.Id) || (c.Kind == "channel" && !c.Private))).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
            var live = (await _db.CollabMessages.AsNoTracking().Where(m => messages.Contains(m.Id) && !m.Deleted).Select(m => new { m.Id, m.ChannelId }).ToListAsync(ct))
                .Where(m => channels.Contains(m.ChannelId)).Select(m => m.Id.ToString()).ToHashSet();
            foreach (var r in rows.Where(r => r.SourceKind == "message" && live.Contains(r.SourceId))) ok.Add(r.Id);
        }

        var items = Longs(Ids("work_item"));
        if (items.Count > 0)
        {
            var found = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && items.Contains(i.Id) && i.DeletedAt == null)
                .Select(i => new { i.Id, i.AssigneeId }).ToListAsync(ct);
            foreach (var r in rows.Where(r => r.SourceKind == "work_item"))
                if (found.FirstOrDefault(f => f.Id.ToString() == r.SourceId) is { } f && (r.Type != "assigned" || f.AssigneeId == user)) ok.Add(r.Id);
        }

        var events = Longs(Ids("agent_event"));
        if (events.Count > 0)
        {
            var mine = (await _db.AgentEvents.AsNoTracking().Where(e => e.CompanyId == company && events.Contains(e.Id) && e.RequesterId == user).Select(e => e.Id).ToListAsync(ct))
                .Select(i => i.ToString()).ToHashSet();
            foreach (var r in rows.Where(r => r.SourceKind == "agent_event" && mine.Contains(r.SourceId))) ok.Add(r.Id);
        }

        // an agent's budget notice goes to its owner; it stays visible while the agent is in the company
        var budgets = Longs(Ids("agent_budget"));
        if (budgets.Count > 0)
        {
            var found = (await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && budgets.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).Select(i => i.ToString()).ToHashSet();
            foreach (var r in rows.Where(r => r.SourceKind == "agent_budget" && found.Contains(r.SourceId))) ok.Add(r.Id);
        }

        // a data monitor's notice goes to the monitor's owner and stays while the monitor is on
        var monitors = Longs(Ids("data_monitor"));
        if (monitors.Count > 0)
        {
            var found = (await _db.DataMonitors.AsNoTracking().Where(m => m.CompanyId == company && monitors.Contains(m.Id) && m.OwnerId == user).Select(m => m.Id).ToListAsync(ct))
                .Select(i => i.ToString()).ToHashSet();
            foreach (var r in rows.Where(r => r.SourceKind == "data_monitor" && found.Contains(r.SourceId))) ok.Add(r.Id);
        }

        // an availability poll is visible to the people on it (and its organizer)
        var polls = Ids("poll").Select(i => Guid.TryParse(i, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        if (polls.Count > 0)
        {
            var found = (await _db.CollabPolls.AsNoTracking().Where(p => p.CompanyId == company && polls.Contains(p.Id)).ToListAsync(ct))
                .Where(p => p.OrganizerUserId == user || p.People.Any(x => x.UserId == user)).Select(p => p.Id.ToString()).ToHashSet();
            foreach (var r in rows.Where(r => r.SourceKind == "poll" && found.Contains(r.SourceId))) ok.Add(r.Id);
        }

        var jobs = Longs(Ids("job"));
        if (jobs.Count > 0)
        {
            var access = principal == null ? null : _services.GetRequiredService<IResourceAccessEvaluator>();
            var found = await _db.JobExecutions.AsNoTracking().Where(j => j.CompanyId == company && jobs.Contains(j.Id))
                .Select(j => new { j.Id, Product = j.Product == null ? (long?)null : j.Product.OwnerId, Connection = j.Connection == null ? null : j.Connection.OwnerId }).ToListAsync(ct);
            foreach (var r in rows.Where(r => r.SourceKind == "job"))
            {
                if (found.FirstOrDefault(f => f.Id.ToString() == r.SourceId) is not { } f) continue;
                var allowed = access == null || principal == null ? f.Product == user || f.Connection == user : await access.HasJobPermissionAsync(f.Id, "jobDetailsRead", principal, ct);
                if (allowed) ok.Add(r.Id);
            }
        }
        return ok;
    }

    // ------------------------------------------------------------------ read

    private IQueryable<NotificationDb> Mine(long company, long user) => _db.Notifications.Where(n => n.CompanyId == company && n.UserId == user);

    /// <summary>The unread number: the same value the bell, the panel and the page show.</summary>
    public async Task<int> CountAsync(long company, long user, ClaimsPrincipal? principal, CancellationToken ct)
    {
        var unread = await Mine(company, user).AsNoTracking().Where(n => n.ReadAt == null).ToListAsync(ct);
        return (await VisibleIdsAsync(company, user, principal, unread, ct)).Count;
    }

    private static string Group(string type) => type is "agent_finished" or "agent_failed" ? "agents" : type;

    public async Task<NotificationPage> ListAsync(long company, long user, ClaimsPrincipal? principal, string? type, bool unreadOnly, int page, int size, CancellationToken ct)
    {
        size = Math.Clamp(size, 1, PageMax);
        page = Math.Max(page, 1);
        var q = Mine(company, user).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(type))
        {
            var wanted = type == "agents" ? new[] { "agent_finished", "agent_failed" } : new[] { type };
            q = q.Where(n => wanted.Contains(n.Type));
        }
        if (unreadOnly) q = q.Where(n => n.ReadAt == null);
        // read newest first in batches, dropping what the person can no longer see, until the page is full
        var need = page * size + 1;
        var found = new List<NotificationDb>();
        long? before = null;
        for (var scanned = 0; found.Count < need && scanned < 2000; scanned += 200)
        {
            var batch = await (before == null ? q : q.Where(n => n.Id < before)).OrderByDescending(n => n.Id).Take(200).ToListAsync(ct);
            if (batch.Count == 0) break;
            before = batch[^1].Id;
            var visible = await VisibleIdsAsync(company, user, principal, batch, ct);
            found.AddRange(batch.Where(n => visible.Contains(n.Id)));
            if (batch.Count < 200) break;
        }
        var slice = found.Skip((page - 1) * size).Take(size).ToList();
        return new NotificationPage(await ViewsAsync(company, slice, ct), await CountAsync(company, user, principal, ct), found.Count > page * size);
    }

    private async Task<List<NotificationView>> ViewsAsync(long company, List<NotificationDb> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.ActorId ?? 0).Distinct().ToList();
        var actors = await _db.Users.AsNoTracking().Where(u => u.CompanyId == company && ids.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Kind }).ToDictionaryAsync(u => u.Id, ct);
        var wanted = rows.Where(r => r.SourceKind == "work_item").Select(r => long.TryParse(r.SourceId, out var v) ? v : -1).ToList();
        var work = wanted.Count == 0 ? new Dictionary<string, string>()
            : (await (from i in _db.WorkItems.AsNoTracking() join p in _db.WorkProjects.AsNoTracking() on i.ProjectId equals p.Id
                      where i.CompanyId == company && wanted.Contains(i.Id) select new { i.Id, i.ProjectId, p.Key, i.Number }).ToListAsync(ct))
                .ToDictionary(x => x.Id.ToString(), x => $"/workiq/work?project={x.ProjectId}&item={x.Key}-{x.Number}");
        return rows.Select(r => new NotificationView(r.Id, r.Type, r.SourceKind, r.SourceId, r.Title, r.Detail, r.ActorId,
            r.ActorId is long a ? actors.GetValueOrDefault(a)?.Name : null, r.ActorId is long b && actors.GetValueOrDefault(b)?.Kind == "service",
            Utc(r.CreatedAt), r.ReadAt != null, LinkOf(r, work))).ToList();
    }

    /// <summary>Where "open" goes. Approvals open the request's own page: nothing is decided from here.</summary>
    public static string LinkOf(NotificationDb r, IReadOnlyDictionary<string, string>? work = null) => r.SourceKind switch
    {
        "approval" => $"/approvals/{r.SourceId}",
        "message" => "/collab/chat",
        "work_item" => work?.GetValueOrDefault(r.SourceId) ?? "/workiq/work/inbox",
        "agent_event" => r.ActorId is long a ? $"/agents/{a}" : "/bi/agent-work",
        "job" => "/jobs",
        "poll" => $"/collab/calendar?poll={r.SourceId}",
        "agent_budget" => $"/access/agents?open={r.SourceId}",
        "data_monitor" => "/notifications",
        _ => "/notifications",
    };

    // ------------------------------------------------------------------ change

    /// <summary>One of my own items that I can still see; anything else is "not found" and says nothing about it.</summary>
    private async Task<NotificationDb> OwnAsync(long company, long user, ClaimsPrincipal? principal, long id, CancellationToken ct)
    {
        var row = await Mine(company, user).FirstOrDefaultAsync(n => n.Id == id, ct) ?? throw new NotificationException(404, "Not found.");
        if (!(await VisibleIdsAsync(company, user, principal, new List<NotificationDb> { row }, ct)).Contains(id)) throw new NotificationException(404, "Not found.");
        return row;
    }

    public async Task<int> SetReadAsync(long company, long user, ClaimsPrincipal? principal, long id, bool read, CancellationToken ct)
    {
        var row = await OwnAsync(company, user, principal, id, ct);
        row.ReadAt = read ? (row.ReadAt ?? DateTime.UtcNow) : null;
        await _db.SaveChangesAsync(ct);
        return await CountAsync(company, user, principal, ct);
    }

    /// <summary>Marks every item the person can see as read (items they can't see are left alone) and returns the new count.</summary>
    public async Task<int> ReadAllAsync(long company, long user, ClaimsPrincipal? principal, CancellationToken ct)
    {
        var unread = await Mine(company, user).Where(n => n.ReadAt == null).ToListAsync(ct);
        var visible = await VisibleIdsAsync(company, user, principal, unread, ct);
        var now = DateTime.UtcNow;
        foreach (var n in unread.Where(n => visible.Contains(n.Id))) n.ReadAt = now;
        await _db.SaveChangesAsync(ct);
        return await CountAsync(company, user, principal, ct);
    }

    // ------------------------------------------------------------------ preferences

    public async Task<List<(string Type, bool Enabled)>> PreferencesAsync(long company, long user, CancellationToken ct)
    {
        var rows = await _db.NotificationPreferences.AsNoTracking().Where(p => p.CompanyId == company && p.UserId == user).ToListAsync(ct);
        return Types.Select(t => (t, rows.FirstOrDefault(r => r.Type == t)?.Enabled ?? true)).ToList();
    }

    public async Task SetPreferencesAsync(long company, long user, IEnumerable<(string Type, bool Enabled)> changes, CancellationToken ct)
    {
        var list = changes.ToList();
        if (list.Any(c => !Types.Contains(c.Type))) throw new NotificationException(400, "Unknown notification type.");
        var rows = await _db.NotificationPreferences.Where(p => p.CompanyId == company && p.UserId == user).ToListAsync(ct);
        foreach (var (type, enabled) in list)
        {
            var row = rows.FirstOrDefault(r => r.Type == type);
            if (row == null) _db.NotificationPreferences.Add(new NotificationPreferenceDb { CompanyId = company, UserId = user, Type = type, Enabled = enabled });
            else row.Enabled = enabled;
        }
        await _db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// How other modules hand an event to the centre. It runs in its own scope so it never touches what the caller has
/// pending, and it never makes the caller's action look failed: a problem is logged and the event is dropped.
/// </summary>
public sealed class NotificationEmitter(IServiceScopeFactory scopes, ILogger<NotificationEmitter> log)
{
    public async Task EmitAsync(NotifyEvent e)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<NotificationCentre>().WriteAsync(e);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Notification {Type} for {Kind} {Id} was not written", e.Type, e.SourceKind, e.SourceId);
        }
    }
}
