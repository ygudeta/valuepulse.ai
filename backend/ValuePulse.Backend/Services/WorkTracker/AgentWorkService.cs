using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record AgentRecording(Guid Id, string Title, DateTime CreatedAt);

/// <summary>CollabIQ recordings an agent made that this viewer may open.</summary>
public interface IAgentRecordings
{
    Task<List<AgentRecording>> VisibleAsync(WorkActor viewer, long agentId, DateTime? since, CancellationToken ct);
}

public sealed class AgentRecordings(AppDbContext db, CollabRecordingService recordings) : IAgentRecordings
{
    public async Task<List<AgentRecording>> VisibleAsync(WorkActor viewer, long agentId, DateTime? since, CancellationToken ct)
    {
        var shown = new List<AgentRecording>();
        if (!JwtScopeClaims.HasScope(viewer.Principal, "collabiq", "collabAccess")) return shown;
        var rows = await db.CollabRecordings.AsNoTracking()
            .Where(r => r.CompanyId == viewer.CompanyId && r.UserId == agentId && (since == null || r.CreatedDate >= since))
            .OrderByDescending(r => r.CreatedDate).Take(100).Select(r => new { r.Id, r.Title, r.CreatedDate }).ToListAsync(ct);
        foreach (var r in rows)
        {
            try { await recordings.VisibleAsync(viewer.CompanyId, viewer.UserId, r.Id, ct); }
            catch (CollabException) { continue; }
            shown.Add(new AgentRecording(r.Id, r.Title, r.CreatedDate));
        }
        return shown;
    }
}

/// <summary>One completed item with what the dashboards measure.</summary>
public sealed record DoneItem(long Id, long ProjectId, string Key, string Title, DateTime CompletedAt, long AskedBy, long? DoneBy,
    long? ReviewedBy, double? CycleHours, bool WasReviewed, bool FirstPass, List<double> WaitHours, decimal? Cost);

/// <summary>The definitions of docs/features/agent-work-dashboards.md, over the tracker's history.</summary>
public static class AgentWorkMath
{
    /// <summary>Monday 00:00 UTC of the week holding <paramref name="at"/>.</summary>
    public static DateTime WeekStart(DateTime at) => DateTime.SpecifyKind(at.Date.AddDays(-(((int)at.DayOfWeek + 6) % 7)), DateTimeKind.Utc);

    public static double? Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? null : (v[(v.Count - 1) / 2] + v[v.Count / 2]) / 2;
    }

    /// <summary>Null when the item isn't completed: not Done now, or deleted.</summary>
    public static DoneItem? Complete(WorkItemDb item, string key, IReadOnlyList<WorkItemEventDb> events, Func<string?, long?> idOf, decimal? cost)
    {
        if (item.Status != "Done" || item.DeletedAt != null) return null;
        var moves = events.Where(e => e.Type == "status").OrderBy(e => e.Id).ToList();
        var done = moves.LastOrDefault(e => e.NewValue == "Done");
        var completed = done?.AtUtc ?? item.CreatedAt; // created as Done: there was never a move

        // who was assigned at that moment: the next assignee change says who it was before it. An item created as Done
        // never moved, so that is the first change other than the assignment written together with "created".
        var created = events.FirstOrDefault(e => e.Type == "created");
        bool AtCreation(WorkItemEventDb e) => e.OldValue == null && created != null && (e.AtUtc - created.AtUtc).Duration() < TimeSpan.FromMilliseconds(1);
        var next = events.Where(e => e.Type == "assignee" && (done != null ? e.Id > done.Id : !AtCreation(e))).OrderBy(e => e.Id).FirstOrDefault();
        var doneBy = next == null ? item.AssigneeId : idOf(next.OldValue);

        var first = moves.FirstOrDefault()?.OldValue ?? item.Status; // the status it was created with
        DateTime? started = first == "InProgress" ? item.CreatedAt : moves.FirstOrDefault(e => e.NewValue == "InProgress")?.AtUtc;
        var waits = new List<double>();
        DateTime? entered = first == "InReview" ? item.CreatedAt : null;
        var reviewed = entered != null;
        var sentBack = false;
        foreach (var m in moves)
        {
            if (m.OldValue == "InReview" && entered != null) { waits.Add((m.AtUtc - entered.Value).TotalHours); entered = null; }
            if (m.OldValue == "InReview" && m.NewValue is "InProgress" or "Backlog") sentBack = true;
            if (m.NewValue == "InReview") { entered = m.AtUtc; reviewed = true; }
        }
        return new DoneItem(item.Id, item.ProjectId, key, item.Title, DateTime.SpecifyKind(completed, DateTimeKind.Utc), item.CreatedBy, doneBy,
            done?.OldValue == "InReview" ? done.ActorId : null,
            started is DateTime s && s <= completed ? (completed - s).TotalHours : null,
            reviewed, reviewed && !sentBack, waits, cost);
    }

    public static object Metrics(IReadOnlyCollection<DoneItem> items)
    {
        var cycles = items.Where(i => i.CycleHours != null).Select(i => i.CycleHours!.Value).ToList();
        var reviewed = items.Count(i => i.WasReviewed);
        var costs = items.Where(i => i.Cost != null).Select(i => i.Cost!.Value).ToList();
        return new
        {
            completed = items.Count,
            medianCycleHours = Median(cycles), cycleCount = cycles.Count,
            firstPassCount = items.Count(i => i.FirstPass), reviewedCount = reviewed,
            firstPassRate = reviewed == 0 ? (double?)null : (double)items.Count(i => i.FirstPass) / reviewed,
            medianWaitHours = Median(items.SelectMany(i => i.WaitHours)),
            costPerItem = costs.Count == 0 ? (decimal?)null : Math.Round(costs.Sum() / costs.Count, 2), costCount = costs.Count,
        };
    }
}

/// <summary>Read-only views of what agents and people produced, from the work tracker. Needs work:read; company-scoped.</summary>
public sealed class AgentWorkService(AppDbContext db, WorkTrackerService work, IWorkLinkTargets targets, IAgentRecordings recordings)
{
    private const string NoTeam = "No team";

    private sealed record Account(long Id, string Name, string Kind, string Team, bool Agent);

    private async Task<Dictionary<long, Account>> AccountsAsync(long companyId, CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().Where(u => u.CompanyId == companyId)
            .Select(u => new { u.Id, u.Name, u.Kind, u.RoleId, u.DepartmentId }).ToListAsync(ct);
        var roleIds = users.Select(u => u.RoleId).Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var departments = await db.Departments.AsNoTracking().Where(d => d.CompanyId == companyId).ToDictionaryAsync(d => d.Id.ToString(), d => d.Name, ct);
        return users.ToDictionary(u => u.Id, u =>
        {
            var service = u.Kind == "service";
            var agent = service && AgentRules.IsAgentName(u.Name);
            var role = roles.GetValueOrDefault(u.RoleId);
            var team = agent ? (AgentRules.IsAgentRole(role) ? role! : NoTeam)
                : !service && u.DepartmentId != null && departments.TryGetValue(u.DepartmentId, out var d) ? d : NoTeam;
            return new Account(u.Id, u.Name, !service ? "person" : agent ? "agent" : "integration", team, agent);
        });
    }

    private async Task<Dictionary<long, string>> KeysAsync(long companyId, CancellationToken ct) =>
        await db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == companyId).ToDictionaryAsync(p => p.Id, p => p.Key, ct);

    private async Task<List<DoneItem>> CompletedAsync(long companyId, Dictionary<long, Account> accounts, CancellationToken ct)
    {
        var items = await db.WorkItems.AsNoTracking().Where(i => i.CompanyId == companyId && i.DeletedAt == null && i.Status == "Done").ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        var events = (await db.WorkItemEvents.AsNoTracking()
                .Where(e => e.CompanyId == companyId && e.ItemId != null && ids.Contains(e.ItemId.Value)
                            && (e.Type == "status" || e.Type == "assignee" || e.Type == "created"))
                .ToListAsync(ct))
            .ToLookup(e => e.ItemId!.Value);
        var keys = await KeysAsync(companyId, ct);
        var byName = accounts.Values.ToLookup(a => a.Name, a => a.Id);
        var costs = await WorkRecorded.CostsAsync(db, companyId, ids, ct);
        return items.Select(i => AgentWorkMath.Complete(i, $"{keys.GetValueOrDefault(i.ProjectId)}-{i.Number}", events[i.Id].ToList(),
                // history keeps the assignee's name; the current assignee wins when two accounts share it
                name => name == null ? null : byName[name].Contains(i.AssigneeId ?? 0) ? i.AssigneeId : byName[name].Select(x => (long?)x).FirstOrDefault(),
                costs.TryGetValue(i.Id, out var cost) ? cost : null))
            .Where(d => d != null).Select(d => d!).ToList();
    }

    private static object? Who(Dictionary<long, Account> accounts, long? id) =>
        id is long v && accounts.TryGetValue(v, out var a) ? new { id = v.ToString(), name = a.Name, kind = a.Kind } : null;

    private static object Row(DoneItem i, Dictionary<long, Account> accounts) => new
    {
        id = i.Id.ToString(), projectId = i.ProjectId.ToString(), key = i.Key, title = i.Title, completedAt = i.CompletedAt,
        week = AgentWorkMath.WeekStart(i.CompletedAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        team = i.DoneBy is long t && accounts.TryGetValue(t, out var a) ? a.Team : NoTeam,
        askedBy = Who(accounts, i.AskedBy), doneBy = Who(accounts, i.DoneBy), reviewedBy = Who(accounts, i.ReviewedBy),
        cycleHours = i.CycleHours, costUsd = i.Cost, reviewed = i.WasReviewed, waited = i.WaitHours.Count > 0,
    };

    public async Task<object> DashboardAsync(WorkActor viewer, int weeks, string? team, string? who, long? agent,
        CancellationToken ct = default, DateTime? now = null)
    {
        await work.RequireReadAsync(viewer, ct);
        if (weeks is not (4 or 8 or 12)) weeks = 8;
        var last = AgentWorkMath.WeekStart(now ?? DateTime.UtcNow);
        var starts = Enumerable.Range(0, weeks).Select(n => last.AddDays(-7 * (weeks - 1 - n))).ToList();
        var accounts = await AccountsAsync(viewer.CompanyId, ct);
        // there is no per-person filter: any id that isn't an agent account is ignored
        if (agent is long asked && !(accounts.TryGetValue(asked, out var account) && account.Agent)) agent = null;
        var all =(await CompletedAsync(viewer.CompanyId, accounts, ct))
            .Where(i => i.CompletedAt >= starts[0] && i.CompletedAt < last.AddDays(7)).ToList();

        Account? By(DoneItem i) => i.DoneBy is long id && accounts.TryGetValue(id, out var a) ? a : null;
        var shown = all.Where(i =>
                (string.IsNullOrEmpty(team) || (By(i)?.Team ?? NoTeam) == team)
                && (who != "agents" || By(i)?.Agent == true) && (who != "people" || By(i)?.Kind == "person")
                && (agent == null || i.DoneBy == agent))
            .OrderByDescending(i => i.CompletedAt).ToList();
        var agents = accounts.Values.Where(a => a.Agent).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new
        {
            weeks = starts.Select(s => s.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList(),
            teams = agents.Select(a => a.Team).Concat(all.Select(i => By(i)?.Team ?? NoTeam)).Distinct().OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList(),
            agents = agents.Select(a => new { id = a.Id.ToString(), name = a.Name, team = a.Team }).ToList(),
            totals = AgentWorkMath.Metrics(shown),
            byTeam = shown.GroupBy(i => By(i)?.Team ?? NoTeam).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new { team = g.Key, metrics = AgentWorkMath.Metrics(g.ToList()) }).ToList(),
            // agents only, A to Z: named people are never tabled or ranked
            byAgent = agents.Select(a => new { a, mine = shown.Where(i => i.DoneBy == a.Id).ToList() }).Where(x => x.mine.Count > 0)
                .Select(x => new { id = x.a.Id.ToString(), name = x.a.Name, team = x.a.Team, metrics = AgentWorkMath.Metrics(x.mine) }).ToList(),
            items = shown.Select(i => Row(i, accounts)).ToList(),
        };
    }

    public async Task<object> ProfileAsync(WorkActor viewer, long agentId, int days, CancellationToken ct = default, DateTime? now = null)
    {
        await work.RequireReadAsync(viewer, ct);
        var accounts = await AccountsAsync(viewer.CompanyId, ct);
        var status = await db.Users.AsNoTracking().Where(u => u.Id == agentId && u.CompanyId == viewer.CompanyId).Select(u => u.Status).FirstOrDefaultAsync(ct);
        if (!accounts.TryGetValue(agentId, out var agent) || !agent.Agent || status == "deleted")
            throw new WorkTrackerException(404, "Agent not found.");
        if (days is not (0 or 7 or 30 or 90)) days = 30;
        DateTime? since = days == 0 ? null : (now ?? DateTime.UtcNow).AddDays(-days);

        var keys = await KeysAsync(viewer.CompanyId, ct);
        var assigned = await db.WorkItems.AsNoTracking().Where(i => i.CompanyId == viewer.CompanyId && i.DeletedAt == null && i.AssigneeId == agentId).ToListAsync(ct);
        var ids = assigned.Select(i => i.Id).ToList();
        var itemKeys = assigned.ToDictionary(i => i.Id, i => $"{keys.GetValueOrDefault(i.ProjectId)}-{i.Number}");
        var completed = (await CompletedAsync(viewer.CompanyId, accounts, ct))
            .Where(i => i.DoneBy == agentId && (since == null || i.CompletedAt >= since)).OrderByDescending(i => i.CompletedAt).ToList();

        var links = await db.WorkItemLinks.AsNoTracking()
            .Where(l => l.CompanyId == viewer.CompanyId && ids.Contains(l.ItemId) && (l.Kind == "Evidence" || l.Kind == "PullRequest"))
            .OrderByDescending(l => l.Id).ToListAsync(ct);
        var merges = await WorkRecorded.MergesAsync(db, viewer.CompanyId, ids, ct);
        var sinceDay = since?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var inPeriod = links.Where(l => since == null || l.CreatedAt >= since
                                        || (merges.TryGetValue(l.Id, out var m) && string.CompareOrdinal(m.Date, sinceDay) >= 0)).ToList();
        var projectOf = assigned.ToDictionary(i => i.Id, i => i.ProjectId.ToString());

        var documents = new List<(Guid Id, string Name, DateTime At)>();
        var files = await db.WorkIqFiles.AsNoTracking()
            .Where(f => f.CompanyId == viewer.CompanyId && f.OwnerUserId == agentId && f.Kind != "folder" && f.TrashedAt == null && f.TabOfId == null
                        && (since == null || f.CreatedDate >= since))
            .OrderByDescending(f => f.CreatedDate).Take(200).Select(f => new { f.Id, f.CreatedDate }).ToListAsync(ct);
        foreach (var f in files)
            // WorkIQ decides who may open it: a hidden document is neither listed nor counted
            if (await targets.VisibleNameAsync("WorkDocument", f.Id, viewer, ct) is { } name)
                documents.Add((f.Id, name, DateTime.SpecifyKind(f.CreatedDate, DateTimeKind.Utc)));
        var meetings = await recordings.VisibleAsync(viewer, agentId, since, ct);

        // a deleted item takes its history with it: no titles, comments or links, also where the agent only acted on it
        var live = db.WorkItems.Where(i => i.CompanyId == viewer.CompanyId && i.DeletedAt == null);
        var events = await db.WorkItemEvents.AsNoTracking()
            .Where(e => e.CompanyId == viewer.CompanyId && e.Type != "denied" && live.Any(i => i.Id == e.ItemId)
                        && (e.ActorId == agentId || ids.Contains(e.ItemId!.Value)) && (since == null || e.AtUtc >= since))
            .OrderByDescending(e => e.Id).Take(20).ToListAsync(ct);
        var eventItemIds = events.Select(e => e.ItemId!.Value).Distinct().ToList();
        var eventItems = await db.WorkItems.AsNoTracking().Where(i => i.CompanyId == viewer.CompanyId && eventItemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => $"{keys.GetValueOrDefault(i.ProjectId)}-{i.Number}", ct);
        var activity = events.Select(e => (At: DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc), Entry: (object)new
            {
                at = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc), itemKey = eventItems.GetValueOrDefault(e.ItemId!.Value),
                actor = accounts.GetValueOrDefault(e.ActorId)?.Name ?? "Removed account", type = e.Type, field = e.Field,
                oldValue = e.OldValue, newValue = e.NewValue,
            }))
            .Concat(documents.Select(d => (At: d.At, Entry: (object)new { at = d.At, actor = agent.Name, type = "document", newValue = d.Name })))
            .Concat(meetings.Select(r => (At: DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc),
                Entry: (object)new { at = DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), actor = agent.Name, type = "recording", newValue = r.Title })))
            .OrderByDescending(x => x.At).Take(20).Select(x => x.Entry).ToList();

        return new
        {
            agent = new { id = agentId.ToString(), name = agent.Name, role = agent.Team },
            days,
            totals = AgentWorkMath.Metrics(completed),
            completed = completed.Select(i => Row(i, accounts)).ToList(),
            inProgress = assigned.Where(i => i.Status is "InProgress" or "InReview").OrderBy(i => i.Rank)
                .Select(i => new { id = i.Id.ToString(), projectId = i.ProjectId.ToString(), key = itemKeys[i.Id], title = i.Title, status = i.Status }).ToList(),
            documents = documents.Select(d => new { id = d.Id.ToString(), name = d.Name, createdAt = d.At }).ToList(),
            recordings = inPeriod.Where(l => l.Kind == "Evidence")
                .Select(l => new { title = l.Title, url = l.Url!, itemKey = (string?)itemKeys[l.ItemId] })
                .Concat(meetings.Select(r => new { title = r.Title, url = "/collab/recordings?r=" + r.Id, itemKey = (string?)null })).ToList(),
            pullRequests = inPeriod.Where(l => l.Kind == "PullRequest").Select(l => new
            {
                title = l.Title, url = l.Url, itemKey = itemKeys[l.ItemId], projectId = projectOf[l.ItemId], itemId = l.ItemId.ToString(),
                mergedDate = merges.TryGetValue(l.Id, out var merged) ? merged.Date : null,
                recordedBy = merges.TryGetValue(l.Id, out var by) ? accounts.GetValueOrDefault(by.By)?.Name : null,
            }).ToList(),
            activity,
        };
    }
}
