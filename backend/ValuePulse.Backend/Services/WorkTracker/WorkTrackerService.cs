using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed class WorkTrackerException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;

    /// <summary>A failed save or query the caller can act on, in their words; null for a fault of ours (still a 500).</summary>
    public static WorkTrackerException? From(Exception error)
    {
        if (error is DbUpdateConcurrencyException) return new(409, "Someone else changed this at the same time. Reload and try again.");
        var state = error is DbException own ? own.SqlState : (error.InnerException as DbException)?.SqlState;
        if (state == "23505") return new(409, "That already exists. Reload and try again."); // unique violation
        // class 22: a value the database can't hold
        return state?.StartsWith("22", StringComparison.Ordinal) == true ? new(400, "One of the values can't be saved. Check it and try again.") : null;
    }
}

/// <summary>Who is acting: a person, an AI agent or another integration, and the credential they came with.</summary>
public sealed record WorkActor(long CompanyId, long UserId, string Name, string Kind, string Credential,
    bool IsService, bool CanRead, bool CanWrite, bool CanAdmin, ClaimsPrincipal Principal);

public sealed record ProjectInput(string? Name, string? Key, string? Description, bool? Archived);
public sealed record LinkInput(string? Kind, string? Title, string? Url, string? TargetId);
/// <summary>Sets the merge date of a pull request link, named by its id or address. Date "" clears it.</summary>
public sealed record MergeInput(string? LinkId = null, string? Url = null, string? Date = null);
/// <summary>For an update, only the fields that are present change. AssigneeId 0 unassigns; DueDate "" clears it.</summary>
public sealed record ItemInput(long? ProjectId = null, string? Title = null, string? Description = null, string? Type = null,
    string? Status = null, string? Priority = null, long? AssigneeId = null, List<string>? Labels = null, string? DueDate = null,
    double? Rank = null, List<LinkInput>? AddLinks = null, decimal? CostUsd = null, bool? ClearCost = null, List<MergeInput>? Merged = null, long? EpicId = null,
    string? StartDate = null, decimal? EffortHours = null, bool? ClearEffort = null, string? Repeat = null, long? ParentId = null,
    decimal? Points = null, bool? ClearPoints = null, long? SprintId = null, double? BacklogRank = null, bool? ClearBacklogRank = null);
public sealed record ItemFilter(long? Project = null, string? Status = null, long? Assignee = null, string? Label = null,
    string? Type = null, string? ActorKind = null, int Page = 1, int PageSize = 100,
    string? Q = null, bool Mine = false, bool NeedsMe = false, bool Agents = false, bool Blocked = false, bool Recent = false, string? Sprint = null);

/// <summary>Checks that a CollabIQ thread or WorkIQ document exists and that this caller can see it.</summary>
public interface IWorkLinkTargets
{
    /// <returns>Its name, or null when it doesn't exist or the caller can't see it.</returns>
    Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct);
}

/// <summary>
/// The work tracker: the one place REST and MCP go through, so people and agents get the same validation, permission
/// checks, history and audit.
/// </summary>
public sealed partial class WorkTrackerService
{
    public static readonly string[] Types = { "Task", "Bug", "Feature", "Chore", "Epic", ApprovalType, MilestoneType };
    public static readonly string[] Statuses = { "Backlog", "InProgress", "InReview", "Done" };
    public static readonly string[] Priorities = { "Low", "Medium", "High", "Urgent" };
    public static readonly string[] LinkKinds = { "PullRequest", "Commit", "Evidence", "CollabThread", "WorkDocument", "Cover", AttachmentKind };
    public static readonly string[] ActorKinds = { "person", "agent", "integration" };

    private readonly AppDbContext _db;
    private readonly AccessEventLog _audit;
    private readonly IWorkLinkTargets _targets;

    public WorkTrackerService(AppDbContext db, AccessEventLog audit, IWorkLinkTargets targets, Notifications.NotificationEmitter? centre = null)
    {
        _centre = centre;
        _db = db;
        _audit = audit;
        _targets = targets;
    }

    /// <summary>Drops what a failed save left pending, so a later write on this request (the audit's) doesn't retry it.</summary>
    public WorkTrackerException Refuse(Exception error)
    {
        _db.ChangeTracker.Clear();
        return WorkTrackerException.From(error)!;
    }

    // ------------------------------------------------------------------ who is acting

    public async Task<WorkActor> ActorAsync(ClaimsPrincipal principal, long companyId, long userId, bool bearer, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.CompanyId == companyId, ct)
                   ?? throw new WorkTrackerException(403, "This account can't use the work tracker.");
        var service = user.Kind == "service";
        var kind = !service ? "person" : AgentRoles.IsAiAgent(user.Name) ? "agent" : "integration";
        var credential = service ? "agent-credential" : bearer ? "token" : "session";
        bool Has(string p) => JwtScopeClaims.HasScope(principal, "work", p);
        var read = Has("read");
        // integrations never administer the tracker, whatever their role says
        return new WorkActor(companyId, userId, user.Name, kind, credential, service, read, read && Has("write"), read && !service && Has("admin"), principal);
    }

    private WorkItemEventDb Event(WorkActor a, string type, long? itemId, long? projectId, string? field = null, string? oldValue = null, string? newValue = null)
    {
        var e = new WorkItemEventDb
        {
            CompanyId = a.CompanyId, ItemId = itemId, ProjectId = projectId, ActorId = a.UserId, ActorKind = a.Kind, AuthMethod = a.Credential,
            Type = type, Field = field, OldValue = Short(oldValue), NewValue = Short(newValue), AtUtc = DateTime.UtcNow,
        };
        _db.WorkItemEvents.Add(e);
        return e;
    }

    private static string? Short(string? s) => s is { Length: > 500 } ? Cut(s, 499) + "…" : s;

    /// <summary>At most <paramref name="max"/> characters, never half of one (an emoji takes two).</summary>
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];

    /// <summary>
    /// Runs writes that need more than one save (a new row's id goes into its history) in one transaction. The delegate
    /// may run again after a transient database error, so it must add its own rows and load what it changes.
    /// </summary>
    private async Task<T> AtomicAsync<T>(Func<Task<T>> write, CancellationToken ct, bool serializable = false)
    {
        if (!_db.Database.IsRelational()) return await write(); // the in-memory test database has no transactions
        return await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = serializable
                ? await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
                : await _db.Database.BeginTransactionAsync(ct);
            var result = await write();
            await tx.CommitAsync(ct);
            return result;
        });
    }

    /// <summary>Gives a new item the project's next number and saves it, retrying if someone else took that number.</summary>
    private async Task AddNumberedAsync(WorkProjectDb project, WorkItemDb item, double? rank, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            item.Number = ++project.LastNumber;
            item.Rank = rank ?? item.Number;
            _db.WorkItems.Add(item);
            try { await _db.SaveChangesAsync(ct); return; }
            catch (DbUpdateConcurrencyException) when (attempt < 4)
            {
                _db.Entry(item).State = EntityState.Detached;
                await _db.Entry(project).ReloadAsync(ct);
            }
        }
    }

    /// <summary>The access audit entry: ids and field names only, never comment text, descriptions or credentials.</summary>
    private Task AuditAsync(WorkActor a, string resource, long? id, string action, bool allowed, string? detail, CancellationToken ct) =>
        _audit.WriteAsync(a.CompanyId, resource, id?.ToString() ?? "-", a.UserId, action, allowed, $"{a.Kind}/{a.Credential}", detail: detail, collapse: false, ct: ct);

    private async Task DenyAsync(WorkActor a, string action, string message, long? itemId, long? projectId, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        Event(a, "denied", itemId, projectId, field: action);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, itemId != null ? "workitem" : "workproject", itemId ?? projectId, $"work.{action}", false, message, ct);
        throw new WorkTrackerException(403, message);
    }

    private async Task NeedReadAsync(WorkActor a, CancellationToken ct)
    {
        if (!a.CanRead) await DenyAsync(a, "read", "You don't have access to the work tracker.", null, null, ct);
    }

    /// <summary>For the read views built on the tracker: refused callers are recorded like everywhere else.</summary>
    public Task RequireReadAsync(WorkActor a, CancellationToken ct = default) => NeedReadAsync(a, ct);

    /// <summary>For the routes that make items from a source: a refused caller is recorded like everywhere else.</summary>
    public async Task RequireWriteAsync(WorkActor a, string action, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        await NeedWriteAsync(a, action, null, null, ct);
    }

    private async Task NeedWriteAsync(WorkActor a, string action, long? itemId, long? projectId, CancellationToken ct)
    {
        if (!a.CanWrite) await DenyAsync(a, action, "You can read work items but not change them.", itemId, projectId, ct);
    }

    /// <summary>An integration changes only what it created or is assigned.</summary>
    private async Task NeedChangeAsync(WorkActor a, WorkItemDb item, string action, CancellationToken ct)
    {
        await NeedWriteAsync(a, action, item.Id, item.ProjectId, ct);
        if (a.IsService && item.CreatedBy != a.UserId && item.AssigneeId != a.UserId)
            await DenyAsync(a, action, "Agents can change only items they created or are assigned.", item.Id, item.ProjectId, ct);
        // what a person approved or rejected stays as they saw it, even if a person has reopened it since
        if (a.IsService && item.Type == ApprovalType && (await DecisionsAsync(a.CompanyId, new() { item.Id }, ct)).GetValueOrDefault(item.Id) is "Approved" or "Rejected")
            await DenyAsync(a, action, "A person has decided this approval, so an agent can't change it. Ask for a new approval.", item.Id, item.ProjectId, ct);
    }

    // ------------------------------------------------------------------ projects

    public static object ProjectView(WorkProjectDb p) => new { id = p.Id.ToString(), name = p.Name, key = p.Key, description = p.Description, archived = p.Archived };

    public async Task<object> ProjectsAsync(WorkActor a, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var rows = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId).OrderBy(p => p.Name).ToListAsync(ct);
        var planning = (await _db.WorkProjectSprints.AsNoTracking().Where(s => s.CompanyId == a.CompanyId).Select(s => s.ProjectId).ToListAsync(ct)).ToHashSet();
        return new { projects = rows.Select(p => new { id = p.Id.ToString(), name = p.Name, key = p.Key, description = p.Description, archived = p.Archived, sprints = planning.Contains(p.Id) }).ToList(), canWrite = a.CanWrite, canAdmin = a.CanAdmin, me = a.UserId.ToString() };
    }

    public async Task<object> CreateProjectAsync(WorkActor a, ProjectInput input, CancellationToken ct = default)
    {
        if (!a.CanAdmin) await DenyAsync(a, "project.create", "Only people who administer the work tracker can create projects.", null, null, ct);
        var name = Required(input.Name, "Give the project a name.", 120);
        var key = (input.Key ?? "").Trim().ToUpperInvariant();
        if (key.Length is < 2 or > 10 || !key.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiLetter(key[0]))
            throw new WorkTrackerException(400, "The key is 2 to 10 letters or digits, starting with a letter (for example AIF).");
        if (await _db.WorkProjects.AnyAsync(p => p.CompanyId == a.CompanyId && p.Key == key, ct))
            throw new WorkTrackerException(409, $"A project with the key {key} already exists.");
        var description = Optional(input.Description, 2000);
        var project = await AtomicAsync(async () =>
        {
            var row = new WorkProjectDb { CompanyId = a.CompanyId, Name = name, Key = key, Description = description, CreatedBy = a.UserId };
            _db.WorkProjects.Add(row);
            await _db.SaveChangesAsync(ct);
            Event(a, "created", null, row.Id, newValue: $"{key} {name}");
            await _db.SaveChangesAsync(ct);
            return row;
        }, ct);
        await AuditAsync(a, "workproject", project.Id, "work.project.create", true, key, ct);
        return ProjectView(project);
    }

    public async Task<object> UpdateProjectAsync(WorkActor a, long id, ProjectInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, id, ct);
        if (!a.CanAdmin) await DenyAsync(a, "project.update", "Only people who administer the work tracker can change projects.", null, id, ct);
        // item keys (AIF-12) are built from the project key, so it stays as it was created
        if (input.Key != null && !string.Equals(input.Key.Trim(), project.Key, StringComparison.OrdinalIgnoreCase))
            throw new WorkTrackerException(400, "A project's key can't be changed.");

        // validate everything before changing anything
        var name = input.Name == null ? project.Name : Required(input.Name, "Give the project a name.", 120);
        var description = input.Description == null ? project.Description : Optional(input.Description, 2000);
        var archived = input.Archived ?? project.Archived;

        var changed = new List<string>();
        void Changed(string field, string? before, string? after)
        {
            Event(a, "field", null, project.Id, field, before, after);
            changed.Add(field);
        }
        if (name != project.Name) Changed("project name", project.Name, name);
        if (description != project.Description) Changed("description", "", "changed"); // as for items: the text stays out of history
        if (archived != project.Archived) Changed("archived", project.Archived ? "yes" : "no", archived ? "yes" : "no");
        if (changed.Count == 0) Event(a, "field", null, project.Id, "none");

        (project.Name, project.Description, project.Archived) = (name, description, archived);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workproject", project.Id, "work.project.update", true, changed.Count == 0 ? "no changes" : string.Join(",", changed), ct);
        return ProjectView(project);
    }

    private async Task<WorkProjectDb> ProjectAsync(WorkActor a, long id, CancellationToken ct) =>
        await _db.WorkProjects.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == a.CompanyId, ct)
        ?? throw new WorkTrackerException(404, "Project not found.");

    // ------------------------------------------------------------------ people and agents

    private IQueryable<UserDB> Assignable(long companyId) =>
        _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Status == "active" && u.Kind != "support"
                                            && (u.Kind != "service" || u.Name.ToLower().EndsWith("(ai agent)")));

    /// <summary>The most people one assignee call returns (a missing or huge limit gets this many).</summary>
    public const int MaxAssignees = 500;

    public async Task<List<object>> AssigneesAsync(WorkActor a, CancellationToken ct = default, int limit = MaxAssignees)
    {
        await NeedReadAsync(a, ct);
        var users = await Assignable(a.CompanyId).OrderBy(u => u.Name).Take(Math.Clamp(limit, 1, MaxAssignees)).Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync(ct);
        return users.Select(u => (object)new { id = u.Id.ToString(), name = u.Name, kind = u.Kind == "service" ? "agent" : "person" }).ToList();
    }

    private async Task<Dictionary<long, (string Name, string Kind)>> PeopleAsync(long companyId, IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        var rows = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && set.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Kind }).ToListAsync(ct);
        return rows.ToDictionary(u => u.Id, u => (u.Name, u.Kind != "service" ? "person" : AgentRoles.IsAiAgent(u.Name) ? "agent" : "integration"));
    }

    private static object? Who(Dictionary<long, (string Name, string Kind)> people, long? id) =>
        id is long v && people.TryGetValue(v, out var p) ? new { id = v.ToString(), name = p.Name, kind = p.Kind } : null;

    // ------------------------------------------------------------------ items

    private async Task<WorkItemDb> ItemAsync(WorkActor a, long id, CancellationToken ct) =>
        await _db.WorkItems.FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == a.CompanyId && i.DeletedAt == null, ct)
        ?? throw new WorkTrackerException(404, "Work item not found.");

    /// <summary>An item by its id or its key (AIF-12), within the caller's company.</summary>
    public async Task<long> ResolveItemAsync(WorkActor a, string? idOrKey, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        if (long.TryParse(idOrKey, out var id)) return id;
        var parts = (idOrKey ?? "").Trim().ToUpperInvariant().Split('-');
        if (parts.Length == 2 && int.TryParse(parts[1], out var number))
        {
            var project = await _db.WorkProjects.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == a.CompanyId && p.Key == parts[0], ct);
            var item = project == null ? null : await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.ProjectId == project.Id && i.Number == number && i.DeletedAt == null, ct);
            if (item != null) return item.Id;
        }
        throw new WorkTrackerException(404, "Work item not found.");
    }

    public async Task<long> ResolveProjectAsync(WorkActor a, string? idOrKey, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        if (long.TryParse(idOrKey, out var id)) return id;
        var key = (idOrKey ?? "").Trim().ToUpperInvariant();
        var project = await _db.WorkProjects.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == a.CompanyId && p.Key == key, ct);
        return project?.Id ?? throw new WorkTrackerException(404, "Project not found.");
    }

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    public async Task<object> ListAsync(WorkActor a, ItemFilter f, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var q = _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null);
        if (f.Project is long p) q = q.Where(i => i.ProjectId == p || _db.WorkItemProjects.Any(m => m.CompanyId == a.CompanyId && m.ItemId == i.Id && m.ProjectId == p));
        if (!string.IsNullOrEmpty(f.Status)) { var s = OneOf(f.Status, Statuses, "status"); q = q.Where(i => i.Status == s); }
        if (!string.IsNullOrEmpty(f.Type)) { var t = OneOf(f.Type, Types, "type"); q = q.Where(i => i.Type == t); }
        if (f.Assignee is long who) q = q.Where(i => i.AssigneeId == who);
        if (!string.IsNullOrEmpty(f.Label)) { var label = Storable(f.Label); q = q.Where(i => i.Labels.Contains(label)); }
        if (!string.IsNullOrEmpty(f.ActorKind))
        {
            var by = OneOf(f.ActorKind, ActorKinds, "actor kind");
            var touched = _db.WorkItemEvents.Where(e => e.CompanyId == a.CompanyId && e.ActorKind == by && e.Type != "denied").Select(e => e.ItemId);
            q = q.Where(i => touched.Contains(i.Id));
        }
        q = await NarrowAsync(a, q, f, ct);
        var size = f.PageSize <= 0 ? 100 : Math.Min(f.PageSize, 100);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(i => i.Rank).ThenBy(i => i.Id).Skip((int)Math.Min(int.MaxValue, (Math.Max(1, f.Page) - 1L) * size)).Take(size).ToListAsync(ct);
        return new { total, items = await ViewsAsync(a, rows, ct), me = a.UserId.ToString() };
    }

    public async Task<object> GetAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        var links = await _db.WorkItemLinks.AsNoTracking().Where(l => l.ItemId == id && l.CompanyId == a.CompanyId).OrderBy(l => l.Id).ToListAsync(ct);
        var comments = await _db.WorkItemComments.AsNoTracking().Where(c => c.ItemId == id && c.CompanyId == a.CompanyId).OrderBy(c => c.Id).ToListAsync(ct);
        var people = await PeopleAsync(a.CompanyId, comments.Select(c => c.AuthorId).Concat(links.Select(l => l.CreatedBy)), ct);
        var merges = await WorkRecorded.MergesAsync(_db, a.CompanyId, new() { id }, ct);
        var shownLinks = new List<object>();
        foreach (var l in links)
        {
            // a thread's or document's name is shown only to someone who can see it
            var name = l.TargetId is Guid target ? await _targets.VisibleNameAsync(l.Kind is "Cover" or AttachmentKind ? "WorkDocument" : l.Kind, target, a, ct) : l.Title;
            shownLinks.Add(new
            {
                id = l.Id.ToString(), kind = l.Kind, title = name ?? (l.Kind == AttachmentKind ? "Restricted file" : "Not shared with you"), url = l.Url,
                targetId = name == null ? null : l.TargetId?.ToString(), mergedDate = merges.TryGetValue(l.Id, out var merged) ? merged.Date : null, addedBy = Who(people, l.CreatedBy), createdAt = Utc(l.CreatedAt),
            });
        }
        var reactions = await ReactionsAsync(a, comments.Select(c => c.Id).ToList(), ct);
        var panel = await PanelAsync(a, item, ct);
        return new
        {
            item = (await ViewsAsync(a, new() { item }, ct))[0],
            following = (await FollowersAsync(a.CompanyId, new() { item }, ct))[item.Id].Contains(a.UserId),
            canDecide = CanDecide(a, item),
            links = shownLinks,
            subtasks = panel.Subtasks, blockedBy = panel.BlockedBy, blocking = panel.Blocking, clashes = panel.Clashes, decided = panel.Decided,
            comments = comments.Select(c => new { id = c.Id.ToString(), author = Who(people, c.AuthorId), text = c.Text, createdAt = Utc(c.CreatedAt), reactions = reactions.GetValueOrDefault(c.Id) ?? new() }).ToList(),
            canEdit = a.CanWrite && (!a.IsService || item.CreatedBy == a.UserId || item.AssigneeId == a.UserId),
            canComment = a.CanWrite,
            canDelete = a.CanAdmin,
        };
    }

    public async Task<object> CreateAsync(WorkActor a, ItemInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var projectId = input.ProjectId ?? throw new WorkTrackerException(400, "Pick a project.");
        var project = await ProjectAsync(a, projectId, ct);
        await NeedWriteAsync(a, "item.create", null, project.Id, ct);
        if (project.Archived) throw new WorkTrackerException(400, "That project is archived.");
        var item = new WorkItemDb
        {
            CompanyId = a.CompanyId, ProjectId = project.Id,
            Title = Required(input.Title, "Give the work item a title.", 200), Description = Optional(input.Description, 8000),
            Type = OneOf(input.Type ?? "Task", Types, "type"), Status = OneOf(input.Status ?? "Backlog", Statuses, "status"),
            Priority = OneOf(input.Priority ?? "Medium", Priorities, "priority"), Labels = CleanLabels(input.Labels),
            DueDate = Date(input.DueDate), CreatedBy = a.UserId, UpdatedBy = a.UserId,
        };
        if (a.IsService && item.Type == ApprovalType && item.Status == "Done") throw new WorkTrackerException(403, "Only a person can decide an approval.");
        var assignee = input.AssigneeId is > 0 ? await AssigneeAsync(a, input.AssigneeId.Value, ct) : null;
        item.AssigneeId = assignee?.Id;
        var links = await LinksAsync(a, input.AddLinks, ct);
        var epic = input.EpicId is > 0 ? await EpicAsync(a, input.EpicId.Value, project.Id, null, item.Type, ct) : null;
        var newCost = Cost(input.CostUsd);
        var plan = await PlanAsync(a, null, input, item.Type, item.DueDate, project.Id, null, ct);
        var points = input.ClearPoints == true ? null : CheckPoints(input.Points);

        // the item and its first history events are written together, or not at all
        await AtomicAsync(async () =>
        {
            item.Id = 0; // a retried transaction inserts it again
            project = await ProjectAsync(a, projectId, ct);
            for (var attempt = 0; ; attempt++)
            {
                item.Number = ++project.LastNumber;
                item.Rank = input.Rank ?? item.Number;
                _db.WorkItems.Add(item);
                try { await _db.SaveChangesAsync(ct); break; }
                catch (DbUpdateConcurrencyException) when (attempt < 4)
                {
                    _db.Entry(item).State = EntityState.Detached;
                    await _db.Entry(project).ReloadAsync(ct);
                }
            }
            var created = Event(a, "created", item.Id, project.Id, newValue: item.Title);
            // the same time marks it as the assignment the item was created with, not a later change
            if (assignee != null) Event(a, "assignee", item.Id, project.Id, newValue: assignee.Name).AtUtc = created.AtUtc;
            if (newCost != null) Event(a, "field", item.Id, project.Id, WorkRecorded.CostField, newValue: Money(newCost));
            AddLinks(a, item, links);
            await CreatedPlanAsync(a, item, plan, ct);
            if (assignee != null) await NotifyAsync(a, item, "assigned", "assigned it to you", new[] { assignee.Id }, ct);
            if (points != null)
            {
                await SetPointsAsync(a.CompanyId, item.Id, points, ct);
                Event(a, "field", item.Id, project.Id, PointsField, null, points.Value.ToString(CultureInfo.InvariantCulture));
            }
            if (epic != null)
            {
                _db.WorkItemEpics.Add(new WorkItemEpicDb { CompanyId = a.CompanyId, ItemId = item.Id, EpicId = epic.Id });
                Event(a, "field", item.Id, project.Id, "epic", null, epic.Title);
            }
            await _db.SaveChangesAsync(ct);
            return item;
        }, ct);
        // after the transaction is committed: the centre reads the item from its own connection
        await FlushCentreAsync();
        await AuditAsync(a, "workitem", item.Id, "work.item.create", true, $"{project.Key}-{item.Number}", ct);
        if (links.Count > 0) await AuditAsync(a, "workitem", item.Id, "work.link.add", true, string.Join(",", links.Select(l => l.Kind)), ct);
        return (await ViewsAsync(a, new() { item }, ct))[0];
    }

    public async Task<object> UpdateAsync(WorkActor a, long id, ItemInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "item.update", ct);
        var changed = new List<string>();
        WorkItemEventDb? Changed(string type, string field, string? before, string? after)
        {
            if (before == after) return null;
            var e = Event(a, type, item.Id, item.ProjectId, field, before, after);
            changed.Add(field);
            return e;
        }
        // the exact old and new values, so this change can be undone
        var batch = Guid.NewGuid().ToString("N");
        var undoable = false;
        void Undoable(WorkItemEventDb? e, string field, string? before, string? after)
        {
            if (e == null) return;
            undoable = true;
            Record(a, item.Id, e, batch, field, before, after);
        }

        // validate everything before changing anything
        var title = input.Title == null ? item.Title : Required(input.Title, "Give the work item a title.", 200);
        var description = input.Description == null ? item.Description : Optional(input.Description, 8000);
        var type = input.Type == null ? item.Type : OneOf(input.Type, Types, "type");
        var status = input.Status == null ? item.Status : OneOf(input.Status, Statuses, "status");
        var priority = input.Priority == null ? item.Priority : OneOf(input.Priority, Priorities, "priority");
        var labels = input.Labels == null ? item.Labels : CleanLabels(input.Labels);
        var due = input.DueDate == null ? item.DueDate : Date(input.DueDate);
        var assignee = input.AssigneeId is > 0 && input.AssigneeId != item.AssigneeId ? await AssigneeAsync(a, input.AssigneeId.Value, ct) : null;
        var links = await LinksAsync(a, input.AddLinks, ct);
        var costBefore = (await WorkRecorded.CostsAsync(_db, a.CompanyId, new() { item.Id }, ct)).TryGetValue(item.Id, out var recorded) ? recorded : (decimal?)null;
        var cost = input.ClearCost == true ? null : Cost(input.CostUsd) ?? costBefore;
        var merges = await MergesAsync(item, input.Merged, ct);
        GuardApproval(a, item, type, status);
        var was = (item.Status, item.AssigneeId, item.DueDate);
        var current = await ScheduleAsync(a.CompanyId, item.Id, ct);
        var plan = await PlanAsync(a, current, input, type, due, item.ProjectId, item.Id, ct);
        var scheduleChanges = (plan.Start, plan.Effort, plan.Repeat, plan.ParentId) != (current?.StartDate, current?.EffortHours, current?.Repeat, current?.ParentId);

        int? pointsWas = (await _db.WorkItemPoints.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == a.CompanyId && p.ItemId == item.Id, ct))?.Points;
        var pointsNow = input.ClearPoints == true ? null : input.Points != null ? CheckPoints(input.Points) : pointsWas;
        var placement = input.SprintId != null || input.BacklogRank != null || input.ClearBacklogRank == true
            ? await PlaceAsync(a, item, input.SprintId, input.BacklogRank, input.ClearBacklogRank == true, await TopAsync(item.ProjectId, 1, ct), ct) : null;

        var membership = await _db.WorkItemEpics.FirstOrDefaultAsync(e => e.CompanyId == a.CompanyId && e.ItemId == item.Id, ct);
        var epicChanges = input.EpicId != null && (input.EpicId > 0 ? input.EpicId : null) != membership?.EpicId;
        var newEpic = epicChanges && input.EpicId > 0 ? await EpicAsync(a, input.EpicId!.Value, item.ProjectId, item.Id, type, ct) : null;
        if (type != item.Type && type == "Epic" && membership != null && !(epicChanges && newEpic == null))
            throw new WorkTrackerException(400, "Take the item out of its epic before making it an epic.");
        if (type != item.Type && item.Type == "Epic" && await _db.WorkItemEpics.AnyAsync(e => e.CompanyId == a.CompanyId && e.EpicId == item.Id, ct))
            throw new WorkTrackerException(400, "This epic has items. Move them out before changing its type.");

        // an update that changes nothing is still recorded, but does not count as the item's last change
        if (links.Count == 0 && merges.Count == 0 && cost == costBefore && pointsNow == pointsWas && placement == null && !epicChanges && !scheduleChanges && (title,description, type, status, priority, due) == (item.Title, item.Description, item.Type, item.Status, item.Priority, item.DueDate)
            && labels.SequenceEqual(item.Labels) && (input.AssigneeId == null || (input.AssigneeId > 0 ? input.AssigneeId : null) == item.AssigneeId)
            && (input.Rank == null || input.Rank == item.Rank))
        {
            Event(a, "field", item.Id, item.ProjectId, "none");
            await _db.SaveChangesAsync(ct);
            await AuditAsync(a, "workitem", item.Id, "work.item.update", true, "no changes", ct);
            return (await ViewsAsync(a, new() { item }, ct))[0];
        }

        Undoable(Changed("field", "title", item.Title, title), "title", item.Title, title);
        // the history line never holds the description's text; the undo record does
        if (description != item.Description) Undoable(Changed("field", "description", "", "changed"), "description", item.Description, description);
        Undoable(Changed("field", "type", item.Type, type), "type", item.Type, type);
        Undoable(Changed("field", "priority", item.Priority, priority), "priority", item.Priority, priority);
        Undoable(Changed("field", "labels", string.Join(", ", item.Labels), string.Join(", ", labels)), "labels", Joined(item.Labels), Joined(labels));
        Undoable(Changed("field", "due date", Day(item.DueDate), Day(due)), "due date", Day(item.DueDate), Day(due));
        if (scheduleChanges) await RecordPlanAsync(a, item, current, plan, Undoable, Changed, ct);
        if (input.AssigneeId != null)
        {
            var next = input.AssigneeId > 0 ? input.AssigneeId : null;
            if (next != item.AssigneeId)
            {
                var people = await PeopleAsync(a.CompanyId, new[] { item.AssigneeId ?? 0 }, ct);
                Undoable(Changed("assignee", "assignee", item.AssigneeId is long old && people.TryGetValue(old, out var o) ? o.Name : null, assignee?.Name),
                    "assignee", item.AssigneeId?.ToString(CultureInfo.InvariantCulture), next?.ToString(CultureInfo.InvariantCulture));
                item.AssigneeId = next;
            }
        }
        // after the assignee: a later assignee event always means a change made after this move
        Undoable(Changed("status", "status", item.Status, status), "status", item.Status, status);
        Undoable(Changed("field", WorkRecorded.CostField, Money(costBefore), Money(cost)), WorkRecorded.CostField, Money(costBefore), Money(cost));
        if (pointsNow != pointsWas)
        {
            string? Pts(int? v) => v?.ToString(CultureInfo.InvariantCulture);
            Undoable(Changed("field", PointsField, Pts(pointsWas), Pts(pointsNow)), PointsField, Pts(pointsWas), Pts(pointsNow));
            await SetPointsAsync(a.CompanyId, item.Id, pointsNow, ct);
        }
        if (placement != null)
        {
            await ApplyPlacementAsync(a, item, placement, batch, ct);
            undoable = true;
            changed.Add("sprint");
        }
        foreach (var (link, before, date) in merges)
        {
            var mergedLink = link.ToString(CultureInfo.InvariantCulture);
            Undoable(Event(a, WorkRecorded.MergedType, item.Id, item.ProjectId, mergedLink, before, date), MergedField + mergedLink, before, date);
            changed.Add("merged date");
        }
        (item.Title, item.Description, item.Type, item.Status, item.Priority, item.Labels, item.DueDate) = (title, description, type, status, priority, labels, due);
        if (input.Rank is double rank)
        {
            Changed("field", "rank", item.Rank.ToString(CultureInfo.InvariantCulture), rank.ToString(CultureInfo.InvariantCulture));
            item.Rank = rank;
        }
        foreach (var (e, row) in AddLinks(a, item, links)) Undoable(e, LinkField, null, LinkValue(row));
        if (epicChanges)
        {
            var before = membership == null ? null
                : await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.Id == membership.EpicId).Select(i => i.Title).FirstOrDefaultAsync(ct);
            Undoable(Changed("field", "epic", before, newEpic?.Title), "epic",
                membership?.EpicId.ToString(CultureInfo.InvariantCulture), newEpic?.Id.ToString(CultureInfo.InvariantCulture));
            if (newEpic == null) _db.WorkItemEpics.Remove(membership!);
            else if (membership != null) membership.EpicId = newEpic.Id;
            else _db.WorkItemEpics.Add(new WorkItemEpicDb { CompanyId = a.CompanyId, ItemId = item.Id, EpicId = newEpic.Id });
        }
        if (status == "Done") await ClearBlockAsync(a, item, ct);
        if (scheduleChanges) ApplyPlan(a, item.Id, current, plan);
        item.UpdatedBy = a.UserId;
        item.UpdatedAt = DateTime.UtcNow;
        await NotifyUpdateAsync(a, item, was.AssigneeId, was.Status, was.DueDate, ct);
        await _db.SaveChangesAsync(ct);
        await FlushCentreAsync();
        await AfterChangeAsync(a, item, was.Status, was.DueDate, current?.StartDate, plan.Start, ct);
        if (changed.Count > 0) await AuditAsync(a, "workitem", item.Id, "work.item.update", true, string.Join(",", changed), ct);
        if (links.Count > 0) await AuditAsync(a, "workitem", item.Id, "work.link.add", true, string.Join(",", links.Select(l => l.Kind)), ct);
        return (await ViewsAsync(a, new() { item }, ct, undoable ? batch : null))[0];
    }

    public async Task DeleteAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        if (!a.CanAdmin) await DenyAsync(a, "item.delete", "Only people who administer the work tracker can delete items.", item.Id, item.ProjectId, ct);
        item.DeletedAt = DateTime.UtcNow;
        Event(a, "field", item.Id, item.ProjectId, "deleted", newValue: item.Title);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", item.Id, "work.item.delete", true, null, ct);
    }

    public async Task<object> CommentAsync(WorkActor a, long id, string? text, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedWriteAsync(a, "comment", item.Id, item.ProjectId, ct);
        var comment = new WorkItemCommentDb { CompanyId = a.CompanyId, ItemId = item.Id, AuthorId = a.UserId, Text = Required(text, "Write a comment first.", 4000) };
        _db.WorkItemComments.Add(comment);
        item.UpdatedAt = DateTime.UtcNow;
        Event(a, "comment", item.Id, item.ProjectId, newValue: comment.Text.Length > 120 ? Cut(comment.Text, 120) + "…" : comment.Text);
        await NotifyCommentAsync(a, item, comment.Text, ct);
        await _db.SaveChangesAsync(ct);
        await FlushCentreAsync();
        await AuditAsync(a, "workitem", item.Id, "work.comment", true, null, ct);
        return new { id = comment.Id.ToString(), author = new { id = a.UserId.ToString(), name = a.Name, kind = a.Kind }, text = comment.Text, createdAt = Utc(comment.CreatedAt) };
    }

    public async Task<object> AddLinkAsync(WorkActor a, long id, LinkInput input, CancellationToken ct = default)
    {
        await UpdateAsync(a, id, new ItemInput(AddLinks: new() { input }), ct);
        return await GetAsync(a, id, ct);
    }

    public async Task<object> RemoveLinkAsync(WorkActor a, long id, long linkId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "link.remove", ct);
        var link = await _db.WorkItemLinks.FirstOrDefaultAsync(l => l.Id == linkId && l.ItemId == id && l.CompanyId == a.CompanyId, ct)
                   ?? throw new WorkTrackerException(404, "Link not found.");
        _db.WorkItemLinks.Remove(link);
        item.UpdatedAt = DateTime.UtcNow;
        var removed = Event(a, "link.removed", item.Id, item.ProjectId, link.Kind, oldValue: LinkText(link));
        Record(a, item.Id, removed, Guid.NewGuid().ToString("N"), LinkField, LinkValue(link), null);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", item.Id, "work.link.remove", true, link.Kind, ct);
        return await GetAsync(a, id, ct);
    }

    // ------------------------------------------------------------------ history

    public async Task<List<object>> HistoryAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        var rows = await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == a.CompanyId && e.ItemId == id).OrderBy(e => e.Id).ToListAsync(ct);
        return await EventViewsAsync(a.CompanyId, rows, ct, await UndoableEventsAsync(a, item, rows, ct));
    }

    public const int HistoryPageSize = 200;

    /// <summary>
    /// Everything that happened across the company, newest first (administrators), a page at a time:
    /// <paramref name="before"/> is the oldest event id already seen.
    /// </summary>
    public async Task<List<object>> WorkspaceHistoryAsync(WorkActor a, string? actorKind, CancellationToken ct = default, long? before = null)
    {
        await NeedReadAsync(a, ct);
        if (!a.CanAdmin) await DenyAsync(a, "history.workspace", "Only people who administer the work tracker can see all activity.", null, null, ct);
        var q = _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == a.CompanyId);
        if (!string.IsNullOrEmpty(actorKind)) { var by = OneOf(actorKind, ActorKinds, "actor kind"); q = q.Where(e => e.ActorKind == by); }
        if (before is long last) q = q.Where(e => e.Id < last);
        return await EventViewsAsync(a.CompanyId, await q.OrderByDescending(e => e.Id).Take(HistoryPageSize).ToListAsync(ct), ct);
    }

    private async Task<List<object>> EventViewsAsync(long companyId, List<WorkItemEventDb> rows, CancellationToken ct, Dictionary<long, long>? undo = null)
    {
        var people = await PeopleAsync(companyId, rows.Select(e => e.ActorId), ct);
        var itemIds = rows.Where(e => e.ItemId != null).Select(e => e.ItemId!.Value).Distinct().ToList();
        var items = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == companyId && itemIds.Contains(i.Id)).Select(i => new { i.Id, i.ProjectId, i.Number }).ToListAsync(ct);
        var keys = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == companyId).ToDictionaryAsync(p => p.Id, p => p.Key, ct);
        var itemKeys = items.ToDictionary(i => i.Id, i => $"{keys.GetValueOrDefault(i.ProjectId)}-{i.Number}");
        return rows.Select(e => (object)new
        {
            id = e.Id.ToString(), at = Utc(e.AtUtc), itemId = e.ItemId?.ToString(), itemKey = e.ItemId is long i ? itemKeys.GetValueOrDefault(i) : null,
            actor = new { id = e.ActorId.ToString(), name = people.TryGetValue(e.ActorId, out var p) ? p.Name : "Removed account", kind = e.ActorKind },
            credential = e.AuthMethod, type = e.Type, field = e.Field, oldValue = e.OldValue, newValue = e.NewValue,
            undoChangeId = undo != null && undo.TryGetValue(e.Id, out var change) ? change.ToString(CultureInfo.InvariantCulture) : null,
        }).ToList();
    }

    // ------------------------------------------------------------------ validation

    private async Task<UserDB> AssigneeAsync(WorkActor a, long userId, CancellationToken ct) =>
        await Assignable(a.CompanyId).FirstOrDefaultAsync(u => u.Id == userId, ct)
        ?? throw new WorkTrackerException(404, "Assignee not found: pick a person or an AI agent of your company.");

    private sealed record Link(string Kind, string Title, string? Url, Guid? TargetId);

    private async Task<List<Link>> LinksAsync(WorkActor a, List<LinkInput>? inputs, CancellationToken ct)
    {
        var links = new List<Link>();
        if (inputs == null) return links;
        if (inputs.Count > 20) throw new WorkTrackerException(400, "Add at most 20 links at a time.");
        foreach (var l in inputs)
        {
            if (l == null) throw new WorkTrackerException(400, "Each link needs a kind and an address or id.");
            var kind = OneOf(l.Kind, LinkKinds, "link kind");
            if (kind is "CollabThread" or "WorkDocument" or "Cover" or AttachmentKind)
            {
                if (!Guid.TryParse(l.TargetId, out var target)) throw new WorkTrackerException(400, "Pick the thread or document to link.");
                var name = await _targets.VisibleNameAsync(kind is "Cover" or AttachmentKind ? "WorkDocument" : kind, target, a, ct)
                           ?? throw new WorkTrackerException(404, kind == "CollabThread" ? "That CollabIQ thread wasn't found." : "That WorkIQ document wasn't found.");
                if (kind == "Cover" && !IsImage(name)) throw new WorkTrackerException(400, "A cover is a picture: pick a PNG, JPEG, GIF or WebP file.");
                // the stored title is generic: the real name is resolved per viewer
                links.Add(new Link(kind, kind == "CollabThread" ? "CollabIQ thread" : kind == "Cover" ? "Cover picture" : kind == AttachmentKind ? "WorkIQ file" : "WorkIQ document", null, target));
            }
            else
            {
                var url = Storable((l.Url ?? "").Trim());
                if (url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0
                    || u.AbsoluteUri.Length > 2000) // encoding can make it longer than what was typed
                    throw new WorkTrackerException(400, "Use a full web address that starts with https://, up to 2,000 characters, without a user name or password in it.");
                var title = Optional(l.Title, 300) ?? (u.Host + u.AbsolutePath);
                links.Add(new Link(kind, Cut(title, 300), u.AbsoluteUri, null));
            }
        }
        return links;
    }

    private static string LinkText(WorkItemLinkDb l) => l.Url == null ? l.Title : $"{l.Title} ({l.Url})";

    private List<(WorkItemEventDb Event, WorkItemLinkDb Row)> AddLinks(WorkActor a, WorkItemDb item, List<Link> links) =>
        links.Select(l =>
        {
            var row = new WorkItemLinkDb { CompanyId = a.CompanyId, ItemId = item.Id, Kind = l.Kind, Title = l.Title, Url = l.Url, TargetId = l.TargetId, CreatedBy = a.UserId };
            _db.WorkItemLinks.Add(row);
            return (Event(a, "link.added", item.Id, item.ProjectId, l.Kind, newValue: LinkText(row)), row);
        }).ToList();

    private async Task<List<(long Link, string? Before, string? Date)>> MergesAsync(WorkItemDb item, List<MergeInput>? inputs, CancellationToken ct)
    {
        var changes = new List<(long, string?, string?)>();
        if (inputs == null) return changes;
        if (inputs.Count > 20) throw new WorkTrackerException(400, "Change at most 20 links at a time.");
        var rows = await _db.WorkItemLinks.Where(l => l.ItemId == item.Id && l.CompanyId == item.CompanyId && l.Kind == "PullRequest").ToListAsync(ct);
        var current = await WorkRecorded.MergesAsync(_db, item.CompanyId, new() { item.Id }, ct);
        foreach (var m in inputs)
        {
            var row = rows.FirstOrDefault(l => l.Id.ToString(CultureInfo.InvariantCulture) == m?.LinkId || (m?.Url != null && l.Url == m.Url))
                      ?? throw new WorkTrackerException(404, "That pull request link isn't on this item.");
            // a missing date is a mistake, not a request to clear the recorded one
            if (m!.Date != "" && string.IsNullOrWhiteSpace(m.Date))
                throw new WorkTrackerException(400, "Give the merged date as YYYY-MM-DD, or \"\" to clear it.");
            var date = Day(Merged(m.Date));
            var before = current.TryGetValue(row.Id, out var was) ? was.Date : null;
            if (before != date) changes.Add((row.Id, before, date));
        }
        return changes;
    }

    private static DateTime? Merged(string? value)
    {
        var date = Date(value, "merged date");
        return date > DateTime.UtcNow.Date.AddDays(1) ? throw new WorkTrackerException(400, "The merged date can't be in the future.") : date;
    }

    private static decimal? Cost(decimal? value) =>
        value is < 0 or > 1_000_000_000 ? throw new WorkTrackerException(400, "Give the cost in US dollars, zero or more.")
        : value is decimal v ? Math.Round(v, 2) : null;

    private static string? Money(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture);
    private static string? Day(DateTime? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Required(string? value, string message, int max)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s)) throw new WorkTrackerException(400, message);
        if (s.Length > max) throw new WorkTrackerException(400, $"Keep it under {max} characters.");
        return Storable(s);
    }

    private static string? Optional(string? value, int max)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.Length > max) throw new WorkTrackerException(400, $"Keep it under {max} characters.");
        return Storable(s);
    }

    private static string OneOf(string? value, string[] allowed, string what) =>
        allowed.FirstOrDefault(x => string.Equals(x, value?.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
        ?? throw new WorkTrackerException(400, $"Unknown {what}. Use one of: {string.Join(", ", allowed)}.");

    private static List<string> CleanLabels(List<string>? labels)
    {
        var list = (labels ?? new()).Select(l => l?.Trim() ?? "").Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count > 10 || list.Any(l => l.Length > 40)) throw new WorkTrackerException(400, "Use up to 10 labels of up to 40 characters each.");
        list.ForEach(l => Storable(l));
        return list;
    }

    /// <summary>The database can't hold the NUL character in text.</summary>
    private static string Storable(string s) =>
        s.Contains('\0') ? throw new WorkTrackerException(400, "Remove the unreadable (null) character from the text.") : s;

    private static DateTime? Date(string? value, string what = "due date") =>
        string.IsNullOrWhiteSpace(value) ? null
        : DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
        : throw new WorkTrackerException(400, $"Give the {what} as YYYY-MM-DD.");
}
