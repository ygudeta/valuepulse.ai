using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record DependencyInput(string? Blocker);
public sealed record ProjectMembershipInput(long ProjectId);
/// <summary>One line of a date shift: what the person saw, sent back to confirm exactly that.</summary>
public sealed record ShiftLine(string Id, string? OldStart, string? OldDue, string? NewStart, string? NewDue);
public sealed record ShiftInput(List<ShiftLine>? Items);

/// <summary>
/// How items hang together: start, effort and repeat, subtasks, dependencies and the date shift that follows them,
/// and showing one item in more than one project.
/// </summary>
public sealed partial class WorkTrackerService
{
    public const string MilestoneType = "Milestone";
    public const string AttachmentKind = "Attachment";
    public const int MaxLevels = 5;
    public static readonly string[] Repeats = { "None", "Daily", "Weekly", "Monthly" };

    // ------------------------------------------------------------------ start, effort, repeat

    private static decimal? Effort(decimal? hours) =>
        hours is < 0 or > 1000 ? throw new WorkTrackerException(400, "Give the effort in hours, from 0 to 1000.")
        : hours is decimal v ? Math.Round(v, 2) : null;

    private static string? Hours(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture);

    private static string? Repeating(string value)
    {
        var repeat = OneOf(value, Repeats, "repeat");
        return repeat == "None" ? null : repeat;
    }

    private static void CheckSchedule(string type, DateTime? start, DateTime? due, decimal? effort, string? repeat)
    {
        if (type == MilestoneType && (start != null || effort != null))
            throw new WorkTrackerException(400, "A milestone has only a due date: take off its start date and effort.");
        if (start > due) throw new WorkTrackerException(400, "Start date must be on or before the due date.");
        if (repeat != null && due == null) throw new WorkTrackerException(400, "An item that repeats needs a due date. Set one, or turn Repeat off.");
    }

    private Task<WorkItemScheduleDb?> ScheduleAsync(long company, long itemId, CancellationToken ct) =>
        _db.WorkItemSchedules.FirstOrDefaultAsync(s => s.CompanyId == company && s.ItemId == itemId, ct);

    private WorkItemScheduleDb NewSchedule(long company, long itemId)
    {
        var row = new WorkItemScheduleDb { CompanyId = company, ItemId = itemId };
        _db.WorkItemSchedules.Add(row);
        return row;
    }

    private sealed record Plan(DateTime? Start, decimal? Effort, string? Repeat, long? ParentId);

    /// <summary>The start, effort, repeat and parent an item will have, checked. Nothing is changed.</summary>
    private async Task<Plan> PlanAsync(WorkActor a, WorkItemScheduleDb? current, ItemInput input, string type, DateTime? due, long projectId, long? itemId, CancellationToken ct)
    {
        var start = input.StartDate == null ? current?.StartDate : Date(input.StartDate, "start date");
        var effort = input.ClearEffort == true ? null : input.EffortHours != null ? Effort(input.EffortHours) : current?.EffortHours;
        var repeat = input.Repeat == null ? current?.Repeat : Repeating(input.Repeat);
        var parent = current?.ParentId;
        if (input.ParentId != null && (input.ParentId > 0 ? input.ParentId : null) != current?.ParentId)
        {
            parent = null;
            if (input.ParentId > 0)
            {
                var row = await ParentAsync(a, input.ParentId.Value, projectId, itemId, ct);
                await NeedChangeAsync(a, row, "item.subtask", ct);
                parent = row.Id;
            }
        }
        CheckSchedule(type, start, due, effort, repeat);
        return new(start, effort, repeat, parent);
    }

    private void ApplyPlan(WorkActor a, long itemId, WorkItemScheduleDb? current, Plan plan)
    {
        var row = current ?? NewSchedule(a.CompanyId, itemId);
        (row.StartDate, row.EffortHours, row.Repeat, row.ParentId) = (plan.Start, plan.Effort, plan.Repeat, plan.ParentId);
    }

    /// <summary>A new item's schedule, with the history lines of what it was made with. The caller saves.</summary>
    private async Task CreatedPlanAsync(WorkActor a, WorkItemDb item, Plan plan, CancellationToken ct)
    {
        if (plan.Start == null && plan.Effort == null && plan.Repeat == null && plan.ParentId == null) return;
        ApplyPlan(a, item.Id, null, plan);
        if (plan.Start != null) Event(a, "field", item.Id, item.ProjectId, "start date", null, Day(plan.Start));
        if (plan.Effort != null) Event(a, "field", item.Id, item.ProjectId, "effort", null, Hours(plan.Effort));
        if (plan.Repeat != null) Event(a, "field", item.Id, item.ProjectId, "repeat", null, plan.Repeat);
        if (plan.ParentId is long parentId && await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == parentId, ct) is { } parent)
        {
            Event(a, "field", item.Id, item.ProjectId, "parent", null, await KeyAsync(parent, ct));
            Event(a, "field", parent.Id, parent.ProjectId, "subtask", null, item.Title);
        }
    }

    /// <summary>History and undo records for what an update changed in the schedule. The caller saves.</summary>
    private async Task RecordPlanAsync(WorkActor a, WorkItemDb item, WorkItemScheduleDb? current, Plan plan,
        Action<WorkItemEventDb?, string, string?, string?> undoable, Func<string, string, string?, string?, WorkItemEventDb?> changed, CancellationToken ct)
    {
        undoable(changed("field", "start date", Day(current?.StartDate), Day(plan.Start)), "start date", Day(current?.StartDate), Day(plan.Start));
        undoable(changed("field", "effort", Hours(current?.EffortHours), Hours(plan.Effort)), "effort", Hours(current?.EffortHours), Hours(plan.Effort));
        undoable(changed("field", "repeat", current?.Repeat ?? "None", plan.Repeat ?? "None"), "repeat", current?.Repeat ?? "None", plan.Repeat ?? "None");
        if (plan.ParentId == current?.ParentId) return;
        async Task<string?> Key(long? id) => id is long v && await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == v, ct) is { } row ? await KeyAsync(row, ct) : null;
        undoable(changed("field", "parent", await Key(current?.ParentId), await Key(plan.ParentId)), "parent",
            current?.ParentId?.ToString(CultureInfo.InvariantCulture), plan.ParentId?.ToString(CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------ subtasks

    /// <summary>Child to parent, for items that still exist: deleting a parent leaves its subtasks on their own.</summary>
    private async Task<Dictionary<long, long>> ParentsAsync(long company, CancellationToken ct) =>
        await (from s in _db.WorkItemSchedules.AsNoTracking()
               join child in _db.WorkItems.AsNoTracking() on s.ItemId equals child.Id
               join parent in _db.WorkItems.AsNoTracking() on s.ParentId equals (long?)parent.Id
               where s.CompanyId == company && child.DeletedAt == null && parent.DeletedAt == null && parent.CompanyId == company
               select new { s.ItemId, parent.Id }).ToDictionaryAsync(x => x.ItemId, x => x.Id, ct);

    /// <summary>The parent, if the item (null for a new one) may be its subtask.</summary>
    private async Task<WorkItemDb> ParentAsync(WorkActor a, long parentId, long projectId, long? itemId, CancellationToken ct)
    {
        var parent = await ItemAsync(a, parentId, ct);
        if (parent.ProjectId != projectId) throw new WorkTrackerException(400, "A subtask belongs to the same project as its parent.");
        var parents = await ParentsAsync(a.CompanyId, ct);
        var level = 1; // the parent's level: the top item is level 1
        for (var at = parent.Id; ; level++)
        {
            if (at == itemId) throw new WorkTrackerException(400, "An item can't be a subtask of itself or of its own subtask.");
            if (!parents.TryGetValue(at, out var up) || level > MaxLevels) break;
            at = up;
        }
        var children = parents.ToLookup(p => p.Value, p => p.Key);
        int Height(long id, int seen) => seen > MaxLevels ? 0 : 1 + children[id].Select(c => Height(c, seen + 1)).DefaultIfEmpty(0).Max();
        if (level + (itemId is long own ? Height(own, 0) : 1) > MaxLevels)
            throw new WorkTrackerException(400, $"Subtasks go {MaxLevels} levels deep at most.");
        return parent;
    }

    // ------------------------------------------------------------------ what a view shows

    private sealed record Structure(
        Dictionary<long, WorkItemScheduleDb> Schedules,
        Dictionary<long, object> Parents,
        Dictionary<long, object> Subtasks,
        Dictionary<long, object> Waiting,
        ILookup<long, long> Extra);

    private async Task<Structure> StructureAsync(long company, List<WorkItemDb> items, Dictionary<long, WorkProjectDb> projects, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var schedules = await _db.WorkItemSchedules.AsNoTracking()
            .Where(s => s.CompanyId == company && (ids.Contains(s.ItemId) || (s.ParentId != null && ids.Contains(s.ParentId.Value)))).ToListAsync(ct);
        var own = schedules.Where(s => ids.Contains(s.ItemId)).ToDictionary(s => s.ItemId);
        var edges = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == company && ids.Contains(d.ItemId)).ToListAsync(ct);
        var wanted = schedules.Select(s => s.ItemId).Concat(own.Values.Select(s => s.ParentId ?? 0)).Concat(edges.Select(e => e.BlockerId)).Distinct().ToList();
        var others = await Items(company).Where(i => wanted.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var rejected = await RejectedAsync(company, others.Values, ct);
        string Key(WorkItemDb i) => $"{projects.GetValueOrDefault(i.ProjectId)?.Key}-{i.Number}";

        var parents = new Dictionary<long, object>();
        var subtasks = new Dictionary<long, object>();
        var waiting = new Dictionary<long, object>();
        foreach (var item in items)
        {
            if (own.GetValueOrDefault(item.Id)?.ParentId is long p && others.TryGetValue(p, out var parent))
                parents[item.Id] = new { id = parent.Id.ToString(), key = Key(parent), title = parent.Title };
            var children = schedules.Where(s => s.ParentId == item.Id && others.ContainsKey(s.ItemId)).Select(s => others[s.ItemId]).ToList();
            if (children.Count > 0) subtasks[item.Id] = new { done = children.Count(c => c.Status == "Done"), total = children.Count };
            if (item.Status == "Done") continue;
            var blockers = edges.Where(e => e.ItemId == item.Id && others.ContainsKey(e.BlockerId)).Select(e => others[e.BlockerId]).OrderBy(b => b.Id).ToList();
            var open = blockers.Where(b => b.Status != "Done").Select(Key).ToList();
            var refused = blockers.Where(b => b.Status == "Done" && rejected.Contains(b.Id)).Select(Key).ToList();
            if (open.Count + refused.Count > 0) waiting[item.Id] = new { on = open, rejected = refused };
        }
        var extra = (await _db.WorkItemProjects.AsNoTracking().Where(m => m.CompanyId == company && ids.Contains(m.ItemId)).OrderBy(m => m.Id).ToListAsync(ct))
            .ToLookup(m => m.ItemId, m => m.ProjectId);
        return new(own, parents, subtasks, waiting, extra);
    }

    /// <summary>A rejected approval is finished but not agreed, so what waits on it keeps waiting.</summary>
    private async Task<HashSet<long>> RejectedAsync(long company, IEnumerable<WorkItemDb> items, CancellationToken ct)
    {
        var approvals = items.Where(i => i.Type == ApprovalType && i.Status == "Done").Select(i => i.Id).ToList();
        return (await DecisionsAsync(company, approvals, ct)).Where(d => d.Value == "Rejected").Select(d => d.Key).ToHashSet();
    }

    /// <summary>The panel's extra parts: subtasks, both sides of the dependencies, date clashes and who decided.</summary>
    private async Task<(List<object> Subtasks, List<object> BlockedBy, List<object> Blocking, List<object> Clashes, object? Decided)> PanelAsync(
        WorkActor a, WorkItemDb item, CancellationToken ct)
    {
        var company = a.CompanyId;
        var childIds = await _db.WorkItemSchedules.AsNoTracking().Where(s => s.CompanyId == company && s.ParentId == item.Id).Select(s => s.ItemId).ToListAsync(ct);
        var edges = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == company && (d.ItemId == item.Id || d.BlockerId == item.Id)).ToListAsync(ct);
        var before = edges.Where(e => e.ItemId == item.Id).Select(e => e.BlockerId).ToList();
        var after = edges.Where(e => e.BlockerId == item.Id).Select(e => e.ItemId).ToList();

        async Task<(List<WorkItemDb> Rows, List<object> Views)> Load(List<long> ids)
        {
            var rows = await Items(company).Where(i => ids.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync(ct);
            return (rows, await ViewsAsync(a, rows, ct));
        }
        var children = await Load(childIds);
        var blockers = await Load(before);
        var dependents = await Load(after);

        var clashes = new List<object>();
        var pairs = blockers.Rows.Select(b => (Blocker: b, Dependent: item)).Concat(dependents.Rows.Select(d => (Blocker: item, Dependent: d))).ToList();
        var starts = await StartsAsync(company, pairs.Select(p => p.Dependent).ToList(), ct);
        var keys = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == company).ToDictionaryAsync(p => p.Id, p => p.Key, ct);
        foreach (var (blocker, dependent) in pairs)
            if (blocker.Status != "Done" && dependent.Status != "Done" && starts.GetValueOrDefault(dependent.Id) is DateTime start && blocker.DueDate > start)
                clashes.Add(new
                {
                    blockerId = blocker.Id.ToString(), blockerKey = $"{keys.GetValueOrDefault(blocker.ProjectId)}-{blocker.Number}", blockerDue = Day(blocker.DueDate),
                    dependentKey = $"{keys.GetValueOrDefault(dependent.ProjectId)}-{dependent.Number}", dependentStart = Day(start),
                });

        object? decided = null;
        if (item.Type == ApprovalType && item.Status is "Done" or "InProgress")
        {
            var last = await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == company && e.ItemId == item.Id && e.Type == "decision")
                .OrderByDescending(e => e.Id).FirstOrDefaultAsync(ct);
            if (last != null) decided = new { by = Who(await PeopleAsync(company, new[] { last.ActorId }, ct), last.ActorId), at = Utc(last.AtUtc) };
        }
        return (children.Views, blockers.Views, dependents.Views, clashes, decided);
    }

    /// <summary>When each item starts, if it says so. A milestone starts and ends on its due date.</summary>
    private async Task<Dictionary<long, DateTime?>> StartsAsync(long company, List<WorkItemDb> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var starts = await _db.WorkItemSchedules.AsNoTracking().Where(s => s.CompanyId == company && ids.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => s.StartDate, ct);
        return items.DistinctBy(i => i.Id).ToDictionary(i => i.Id, i => i.Type == MilestoneType ? i.DueDate : starts.GetValueOrDefault(i.Id));
    }

    // ------------------------------------------------------------------ dependencies

    public async Task<object> AddBlockerAsync(WorkActor a, long id, string? blocker, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "dependency.add", ct);
        if (string.IsNullOrWhiteSpace(blocker)) throw new WorkTrackerException(400, "Give the key of the item it waits on, for example AIF-3.");
        var blockerId = await ResolveItemAsync(a, blocker, ct);
        await AtomicAsync(async () =>
        {
            var row = await ItemAsync(a, id, ct);
            var first = await ItemAsync(a, blockerId, ct);
            var edges = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == a.CompanyId).ToListAsync(ct);
            var waitsOn = edges.ToLookup(e => e.ItemId, e => e.BlockerId);
            var seen = new HashSet<long>();
            for (var next = new Stack<long>(new[] { first.Id }); next.Count > 0;)
            {
                var at = next.Pop();
                if (at == row.Id) throw new WorkTrackerException(400, "That would make a circle: the items would wait on each other.");
                if (seen.Add(at)) foreach (var up in waitsOn[at]) next.Push(up);
            }
            if (edges.Any(e => e.ItemId == row.Id && e.BlockerId == first.Id)) return true;
            _db.WorkDependencies.Add(new WorkDependencyDb { CompanyId = a.CompanyId, ItemId = row.Id, BlockerId = first.Id });
            var (own, other) = (await KeyAsync(row, ct), await KeyAsync(first, ct));
            Event(a, "dependency.added", row.Id, row.ProjectId, "blocked by", newValue: other);
            Event(a, "dependency.added", first.Id, first.ProjectId, "blocking", newValue: own);
            (row.UpdatedBy, row.UpdatedAt) = (a.UserId, DateTime.UtcNow);
            await _db.SaveChangesAsync(ct);
            await NotifyClashesAsync(a, new() { (first, row) }, ct);
            await _db.SaveChangesAsync(ct);
            return true;
        }, ct, serializable: true);
        await AuditAsync(a, "workitem", id, "work.item.dependency", true, null, ct);
        return await GetAsync(a, id, ct);
    }

    public async Task<object> RemoveBlockerAsync(WorkActor a, long id, long blockerId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "dependency.remove", ct);
        var edge = await _db.WorkDependencies.FirstOrDefaultAsync(d => d.CompanyId == a.CompanyId && d.ItemId == id && d.BlockerId == blockerId, ct)
                   ?? throw new WorkTrackerException(404, "That dependency wasn't found.");
        _db.WorkDependencies.Remove(edge);
        var blocker = await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.CompanyId == a.CompanyId && i.Id == blockerId, ct);
        if (blocker != null)
        {
            Event(a, "dependency.removed", item.Id, item.ProjectId, "blocked by", oldValue: await KeyAsync(blocker, ct));
            Event(a, "dependency.removed", blocker.Id, blocker.ProjectId, "blocking", oldValue: await KeyAsync(item, ct));
        }
        (item.UpdatedBy, item.UpdatedAt) = (a.UserId, DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", id, "work.item.dependency", true, null, ct);
        return await GetAsync(a, id, ct);
    }

    private async Task<string> KeyAsync(WorkItemDb item, CancellationToken ct) =>
        $"{await _db.WorkProjects.AsNoTracking().Where(p => p.Id == item.ProjectId).Select(p => p.Key).FirstOrDefaultAsync(ct)}-{item.Number}";

    /// <summary>Tells each dependent's owner that what it waits on now ends after it starts. The caller saves.</summary>
    private async Task NotifyClashesAsync(WorkActor a, List<(WorkItemDb Blocker, WorkItemDb Dependent)> pairs, CancellationToken ct)
    {
        var starts = await StartsAsync(a.CompanyId, pairs.Select(p => p.Dependent).ToList(), ct);
        foreach (var (blocker, dependent) in pairs)
        {
            if (blocker.Status == "Done" || dependent.Status == "Done" || dependent.AssigneeId is not long owner) continue;
            if (starts.GetValueOrDefault(dependent.Id) is not DateTime start || !(blocker.DueDate > start)) continue;
            await NotifyAsync(a, dependent, "dates", $"starts {Day(start)}, but {await KeyAsync(blocker, ct)} is now due {Day(blocker.DueDate)}", new[] { owner }, ct);
        }
    }

    private async Task<List<WorkItemDb>> DependentsAsync(long company, long blockerId, CancellationToken ct)
    {
        var ids = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == company && d.BlockerId == blockerId).Select(d => d.ItemId).ToListAsync(ct);
        return await Items(company).Where(i => ids.Contains(i.Id)).ToListAsync(ct);
    }

    /// <summary>One entry to the owner of each item whose last blocker has just finished. The caller saves.</summary>
    private async Task NotifyReadyAsync(WorkActor a, WorkItemDb blocker, CancellationToken ct)
    {
        foreach (var dependent in await DependentsAsync(a.CompanyId, blocker.Id, ct))
        {
            if (dependent.Status == "Done" || dependent.AssigneeId is not long owner || owner == a.UserId) continue;
            var blockerIds = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == a.CompanyId && d.ItemId == dependent.Id).Select(d => d.BlockerId).ToListAsync(ct);
            var blockers = await Items(a.CompanyId).Where(i => blockerIds.Contains(i.Id)).ToListAsync(ct);
            if (blockers.Any(b => b.Status != "Done") || (await RejectedAsync(a.CompanyId, blockers, ct)).Count > 0) continue;
            var dedup = $"ready:{dependent.Id}:{blocker.Id}";
            if (await _db.WorkNotifications.AnyAsync(n => n.UserId == owner && n.DedupKey == dedup, ct)) continue;
            var due = dependent.DueDate == null ? "" : $" It is due {Day(dependent.DueDate)}.";
            _db.WorkNotifications.Add(new WorkNotificationDb
            {
                CompanyId = a.CompanyId, UserId = owner, ItemId = dependent.Id, ActorId = a.UserId, Kind = "unblocked", DedupKey = dedup,
                Text = Cut($"finished {await KeyAsync(blocker, ct)} {blocker.Title}, so this can start.{due}", 300),
            });
        }
    }

    // ------------------------------------------------------------------ shifting what waits

    private sealed record Move(WorkItemDb Item, DateTime? OldStart, DateTime? OldDue, DateTime? NewStart, DateTime? NewDue);

    /// <summary>Every item down the chain that would have to start later, earliest first. Done items stay where they are.</summary>
    private async Task<List<Move>> ShiftsAsync(long company, long blockerId, CancellationToken ct)
    {
        var edges = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == company).ToListAsync(ct);
        var after = edges.ToLookup(e => e.BlockerId, e => e.ItemId);
        var before = edges.ToLookup(e => e.ItemId, e => e.BlockerId);

        // the chain below the blocker, each item after everything in the chain it waits on
        var order = new List<long>();
        var seen = new HashSet<long>();
        void Visit(long id)
        {
            if (!seen.Add(id)) return;
            foreach (var next in after[id]) Visit(next);
            order.Add(id);
        }
        Visit(blockerId);
        order.Reverse();

        var ids = order.Concat(order.SelectMany(i => before[i])).Distinct().ToList();
        var items = await Items(company).Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var starts = await StartsAsync(company, items.Values.ToList(), ct);
        var due = items.ToDictionary(i => i.Key, i => i.Value.DueDate);
        var moves = new List<Move>();
        foreach (var id in order.Where(i => i != blockerId))
        {
            if (!items.TryGetValue(id, out var item) || item.Status == "Done" || starts.GetValueOrDefault(id) is not DateTime start) continue;
            var needed = before[id].Where(b => items.TryGetValue(b, out var x) && x.Status != "Done").Select(b => due[b]).Max();
            if (needed is not DateTime from || from <= start) continue;
            var end = item.DueDate?.Add(from - start);
            due[id] = end;
            var milestone = item.Type == MilestoneType;
            moves.Add(new(item, milestone ? null : start, item.DueDate, milestone ? null : from, end));
        }
        return moves;
    }

    private async Task<bool> MayChangeAsync(WorkActor a, WorkItemDb item, CancellationToken ct) =>
        a.CanWrite && (!a.IsService || ((item.CreatedBy == a.UserId || item.AssigneeId == a.UserId)
            && !(item.Type == ApprovalType && (await DecisionsAsync(a.CompanyId, new() { item.Id }, ct)).GetValueOrDefault(item.Id) is "Approved" or "Rejected")));

    public async Task<object> ShiftPreviewAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var blocker = await ItemAsync(a, id, ct);
        var moves = await ShiftsAsync(a.CompanyId, blocker.Id, ct);
        var people = await PeopleAsync(a.CompanyId, moves.Select(x => x.Item.AssigneeId ?? 0), ct);
        var lines = new List<object>();
        foreach (var x in moves)
            lines.Add(new
            {
                id = x.Item.Id.ToString(), key = await KeyAsync(x.Item, ct), title = x.Item.Title, owner = Who(people, x.Item.AssigneeId),
                oldStart = Day(x.OldStart), oldDue = Day(x.OldDue), newStart = Day(x.NewStart), newDue = Day(x.NewDue),
                canChange = await MayChangeAsync(a, x.Item, ct),
            });
        return new { items = lines };
    }

    /// <summary>Moves exactly what was previewed, all of it or none of it, as one change that one undo reverses.</summary>
    public async Task<object> ShiftAsync(WorkActor a, long id, ShiftInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var blocker = await ItemAsync(a, id, ct);
        await NeedWriteAsync(a, "item.shift", blocker.Id, blocker.ProjectId, ct);
        foreach (var x in await ShiftsAsync(a.CompanyId, blocker.Id, ct))
            if (!await MayChangeAsync(a, x.Item, ct))
                await DenyAsync(a, "item.shift", $"You can't change {await KeyAsync(x.Item, ct)}, so nothing was moved.", x.Item.Id, x.Item.ProjectId, ct);
        var batch = Guid.NewGuid().ToString("N");
        var count = await AtomicAsync(async () =>
        {
            var moves = await ShiftsAsync(a.CompanyId, id, ct);
            var seen = (input.Items ?? new()).Select(l => l with { OldStart = Blank(l.OldStart), OldDue = Blank(l.OldDue), NewStart = Blank(l.NewStart), NewDue = Blank(l.NewDue) }).ToHashSet();
            var now = moves.Select(x => new ShiftLine(x.Item.Id.ToString(), Day(x.OldStart), Day(x.OldDue), Day(x.NewStart), Day(x.NewDue))).ToList();
            var differs = now.Where(l => !seen.Contains(l)).Select(l => l.Id).Concat(seen.Where(l => !now.Contains(l)).Select(l => l.Id)).FirstOrDefault();
            if (differs != null)
            {
                var changed = long.TryParse(differs, out var other) ? await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.CompanyId == a.CompanyId && i.Id == other, ct) : null;
                throw new WorkTrackerException(409, $"Dates changed since you looked{(changed == null ? "" : $" ({await KeyAsync(changed, ct)})")}, so nothing was moved. Open the list again.");
            }
            foreach (var x in moves)
            {
                var item = await ItemAsync(a, x.Item.Id, ct);
                void Moved(string field, DateTime? from, DateTime? to)
                {
                    if (from == to) return;
                    var e = Event(a, "field", item.Id, item.ProjectId, field, Day(from), Day(to));
                    Record(a, item.Id, e, batch, field, Day(from), Day(to));
                }
                if (x.NewStart != null)
                {
                    var schedule = await ScheduleAsync(a.CompanyId, item.Id, ct) ?? NewSchedule(a.CompanyId, item.Id);
                    Moved("start date", schedule.StartDate, x.NewStart);
                    schedule.StartDate = x.NewStart;
                }
                Moved("due date", item.DueDate, x.NewDue);
                var dueWas = item.DueDate;
                (item.DueDate, item.UpdatedBy, item.UpdatedAt) = (x.NewDue, a.UserId, DateTime.UtcNow);
                await NotifyUpdateAsync(a, item, item.AssigneeId, item.Status, dueWas, ct);
            }
            await _db.SaveChangesAsync(ct);
            return moves.Count;
        }, ct, serializable: true);
        await AuditAsync(a, "workitem", id, "work.item.shift", true, $"{count} items", ct);
        return new { moved = count, undoBatch = count == 0 ? null : batch };
    }

    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    // ------------------------------------------------------------------ repeat

    private static DateTime? Later(DateTime? date, string repeat) =>
        date == null ? null : repeat switch { "Daily" => date.Value.AddDays(1), "Weekly" => date.Value.AddDays(7), _ => date.Value.AddMonths(1) };

    /// <summary>
    /// The first time a repeating item is done, makes the next one, with its subtasks. The source remembers it (a
    /// concurrency token), so reopening, finishing again or two people at once never make a second.
    /// </summary>
    private async Task RepeatAsync(WorkActor a, WorkItemDb source, CancellationToken ct)
    {
        var schedule = await ScheduleAsync(a.CompanyId, source.Id, ct);
        if (schedule?.Repeat is not string repeat || schedule.RepeatedAsId != null) return;
        var project = await ProjectAsync(a, source.ProjectId, ct);
        if (project.Archived) return;

        // the whole step from the due date, so a subtask keeps its distance to it
        var step = Later(source.DueDate, repeat) - source.DueDate ?? TimeSpan.Zero;
        var parents = await ParentsAsync(a.CompanyId, ct);
        var children = parents.ToLookup(p => p.Value, p => p.Key);
        var next = await CopyAsync(a, project, source, schedule, schedule.ParentId, d => Later(d, repeat), ct);
        schedule.RepeatedAsId = next.Id;
        var (was, now) = (await KeyAsync(source, ct), await KeyAsync(next, ct));
        Event(a, "repeat", source.Id, source.ProjectId, "next", newValue: now);
        Event(a, "repeat", next.Id, next.ProjectId, "previous", newValue: was);
        if (next.AssigneeId is long owner) await NotifyAsync(a, next, "assigned", "assigned the next repeat to you", new[] { owner }, ct);

        async Task CopyChildren(long from, long to, int level)
        {
            if (level > MaxLevels) return;
            var ids = children[from].ToList();
            foreach (var child in await Items(a.CompanyId).Where(i => ids.Contains(i.Id)).OrderBy(i => i.Number).ToListAsync(ct))
            {
                var own = await ScheduleAsync(a.CompanyId, child.Id, ct);
                if (own?.RepeatedAsId != null) continue; // its own next one is already here, and is copied instead
                var copy = await CopyAsync(a, project, child, own, to, d => d?.Add(step), ct);
                await CopyChildren(child.Id, copy.Id, level + 1);
            }
        }
        await CopyChildren(source.Id, next.Id, 1);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>A not-started copy: fields, projects, epic and attachments; no comments, links to evidence or dependencies.</summary>
    private async Task<WorkItemDb> CopyAsync(WorkActor a, WorkProjectDb project, WorkItemDb source, WorkItemScheduleDb? schedule, long? parentId,
        Func<DateTime?, DateTime?> moved, CancellationToken ct)
    {
        var copy = new WorkItemDb
        {
            CompanyId = a.CompanyId, ProjectId = project.Id, Title = source.Title, Description = source.Description, Type = source.Type,
            Priority = source.Priority, Labels = source.Labels.ToList(), DueDate = moved(source.DueDate), AssigneeId = source.AssigneeId,
            CreatedBy = source.CreatedBy, UpdatedBy = a.UserId,
        };
        await AddNumberedAsync(project, copy, null, ct);
        Event(a, "created", copy.Id, project.Id, newValue: copy.Title);
        var row = NewSchedule(a.CompanyId, copy.Id);
        (row.StartDate, row.EffortHours, row.ParentId, row.Repeat) = (moved(schedule?.StartDate), schedule?.EffortHours, parentId, schedule?.Repeat);
        foreach (var m in await _db.WorkItemProjects.AsNoTracking().Where(m => m.CompanyId == a.CompanyId && m.ItemId == source.Id).ToListAsync(ct))
            _db.WorkItemProjects.Add(new WorkItemProjectDb { CompanyId = a.CompanyId, ItemId = copy.Id, ProjectId = m.ProjectId });
        foreach (var l in await _db.WorkItemLinks.AsNoTracking().Where(l => l.CompanyId == a.CompanyId && l.ItemId == source.Id && (l.Kind == AttachmentKind || l.Kind == "Cover")).ToListAsync(ct))
            _db.WorkItemLinks.Add(new WorkItemLinkDb { CompanyId = a.CompanyId, ItemId = copy.Id, Kind = l.Kind, Title = l.Title, TargetId = l.TargetId, CreatedBy = l.CreatedBy });
        if (await _db.WorkItemEpics.AsNoTracking().FirstOrDefaultAsync(e => e.CompanyId == a.CompanyId && e.ItemId == source.Id, ct) is { } epic)
            _db.WorkItemEpics.Add(new WorkItemEpicDb { CompanyId = a.CompanyId, ItemId = copy.Id, EpicId = epic.EpicId });
        await _db.SaveChangesAsync(ct);
        return copy;
    }

    /// <summary>What follows a saved change of status or dates: the next repeat, hand-offs and date warnings.</summary>
    private async Task AfterChangeAsync(WorkActor a, WorkItemDb item, string statusWas, DateTime? dueWas, DateTime? startWas, DateTime? startNow, CancellationToken ct)
    {
        var finished = item.Status == "Done" && statusWas != "Done";
        if (finished)
        {
            // in one transaction: if two people finish it at once, the loser's copy is rolled back
            await AtomicAsync(async () =>
            {
                await RepeatAsync(a, await ItemAsync(a, item.Id, ct), ct);
                return true;
            }, ct);
            await NotifyReadyAsync(a, item, ct);
        }
        var clashes = new List<(WorkItemDb, WorkItemDb)>();
        if (item.DueDate != dueWas) clashes.AddRange((await DependentsAsync(a.CompanyId, item.Id, ct)).Select(d => (item, d)));
        if (startNow != startWas)
        {
            var ids = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == a.CompanyId && d.ItemId == item.Id).Select(d => d.BlockerId).ToListAsync(ct);
            clashes.AddRange((await Items(a.CompanyId).Where(i => ids.Contains(i.Id)).ToListAsync(ct)).Select(b => (b, item)));
        }
        if (clashes.Count > 0) await NotifyClashesAsync(a, clashes, ct);
        if (finished || clashes.Count > 0) await _db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ more than one project

    public async Task<object> AddProjectAsync(WorkActor a, long id, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "item.project.add", ct);
        var project = await ProjectAsync(a, projectId, ct);
        if (project.Archived) throw new WorkTrackerException(400, "That project is archived.");
        if (project.Id != item.ProjectId && !await _db.WorkItemProjects.AnyAsync(m => m.CompanyId == a.CompanyId && m.ItemId == id && m.ProjectId == project.Id, ct))
        {
            _db.WorkItemProjects.Add(new WorkItemProjectDb { CompanyId = a.CompanyId, ItemId = id, ProjectId = project.Id });
            Event(a, "project.added", item.Id, item.ProjectId, "project", newValue: project.Name);
            (item.UpdatedBy, item.UpdatedAt) = (a.UserId, DateTime.UtcNow);
            await _db.SaveChangesAsync(ct);
            await AuditAsync(a, "workitem", id, "work.item.project", true, project.Key, ct);
        }
        return await GetAsync(a, id, ct);
    }

    public async Task<object> RemoveProjectAsync(WorkActor a, long id, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "item.project.remove", ct);
        if (projectId == item.ProjectId) throw new WorkTrackerException(400, "An item can't be removed from its home project.");
        var row = await _db.WorkItemProjects.FirstOrDefaultAsync(m => m.CompanyId == a.CompanyId && m.ItemId == id && m.ProjectId == projectId, ct)
                  ?? throw new WorkTrackerException(404, "The item isn't in that project.");
        var project = await ProjectAsync(a, projectId, ct);
        _db.WorkItemProjects.Remove(row);
        Event(a, "project.removed", item.Id, item.ProjectId, "project", oldValue: project.Name);
        (item.UpdatedBy, item.UpdatedAt) = (a.UserId, DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", id, "work.item.project", true, project.Key, ct);
        return await GetAsync(a, id, ct);
    }
}
