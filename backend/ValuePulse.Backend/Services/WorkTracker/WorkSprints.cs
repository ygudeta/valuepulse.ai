using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record SprintInput(string? Name, string? Goal, string? StartDate, string? EndDate);
/// <summary>Where the unfinished items go: "sprint" (NextSprintId, or NewSprint to make one) or "backlog".</summary>
public sealed record CompleteInput(string? Unfinished, long? NextSprintId, SprintInput? NewSprint);
public sealed record MoveInput(List<long>? ItemIds, long? SprintId);
public sealed record RankInput(long? ItemId, int? Position);

/// <summary>
/// Sprints, the ranked backlog and story points. One place for REST and MCP, so people and agents follow the same rules,
/// and every change is in history and can be undone with Work's own Undo.
/// </summary>
public sealed partial class WorkTrackerService
{
    public static readonly int[] PointValues = { 0, 1, 2, 3, 5, 8, 13, 21 };
    private const string PointsField = "story points", SprintField = "sprint", SprintStatePrefix = "sprint state:";
    private const double Unranked = 1e9;

    // ------------------------------------------------------------------ story points

    private static int? CheckPoints(decimal? value)
    {
        if (value == null) return null;
        if (value != Math.Truncate(value.Value) || !PointValues.Contains((int)Math.Clamp(value.Value, -1, 1000)))
            throw new WorkTrackerException(400, $"Story points are one of {string.Join(", ", PointValues)}, or empty for not estimated.");
        return (int)value.Value;
    }

    private async Task<Dictionary<long, int>> PointsAsync(long company, IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        return await _db.WorkItemPoints.AsNoTracking().Where(p => p.CompanyId == company && set.Contains(p.ItemId)).ToDictionaryAsync(p => p.ItemId, p => p.Points, ct);
    }

    /// <summary>Puts an item's points row where the new value says (no row = not estimated).</summary>
    private async Task SetPointsAsync(long company, long itemId, int? points, CancellationToken ct)
    {
        var row = await _db.WorkItemPoints.FirstOrDefaultAsync(p => p.ItemId == itemId && p.CompanyId == company, ct);
        if (points == null) { if (row != null) _db.WorkItemPoints.Remove(row); }
        else if (row == null) _db.WorkItemPoints.Add(new WorkItemPointsDb { CompanyId = company, ItemId = itemId, Points = points.Value });
        else row.Points = points.Value;
    }

    // ------------------------------------------------------------------ placement of an item: a sprint, or a place in the backlog

    /// <summary>"S12" (in sprint 12), "B1.5" (backlog, ranked) or "B" (backlog, not ranked yet).</summary>
    private sealed record Placement(string Before, string After, string BeforeName, string AfterName);

    /// <summary>The ranks handed to items that enter the backlog, so they land at the top in the order they were given.</summary>
    private sealed class Top(double start) { private double _next = start; public double Next() => _next++; }

    private static string R(double rank) => rank.ToString("R", CultureInfo.InvariantCulture);

    private async Task<Top> TopAsync(long projectId, int count, CancellationToken ct)
    {
        var min = await _db.WorkBacklogRanks.Where(r => r.ProjectId == projectId).Select(r => (double?)r.Rank).MinAsync(ct);
        return new Top((min ?? 0) - count);
    }

    private async Task<string> KeyOfAsync(WorkItemDb item, CancellationToken ct) =>
        $"{await _db.WorkProjects.AsNoTracking().Where(p => p.Id == item.ProjectId).Select(p => p.Key).FirstOrDefaultAsync(ct)}-{item.Number}";

    private async Task<WorkSprintDb> SprintAsync(WorkActor a, long id, CancellationToken ct) =>
        await _db.WorkSprints.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == a.CompanyId && s.State != "Deleted", ct)
        ?? throw new WorkTrackerException(404, "Sprint not found.");

    /// <returns>What would change, or null when the item is already there.</returns>
    private async Task<Placement?> PlaceAsync(WorkActor a, WorkItemDb item, long? sprintId, double? backlogRank, bool clearRank, Top top, CancellationToken ct)
    {
        if (sprintId == null && backlogRank == null && !clearRank) return null;
        var member = await _db.WorkSprintItems.AsNoTracking().FirstOrDefaultAsync(m => m.ItemId == item.Id && m.CompanyId == a.CompanyId, ct);
        var rankRow = await _db.WorkBacklogRanks.AsNoTracking().FirstOrDefaultAsync(r => r.ItemId == item.Id && r.CompanyId == a.CompanyId, ct);
        var before = member != null ? $"S{member.SprintId}" : rankRow != null ? "B" + R(rankRow.Rank) : "B";
        var target = sprintId == null ? member?.SprintId : sprintId > 0 ? sprintId : null;
        string after, afterName;
        if (target != null)
        {
            if (target == member?.SprintId) return null;
            var to = await SprintAsync(a, target.Value, ct);
            if (to.ProjectId != item.ProjectId) throw new WorkTrackerException(400, "That sprint belongs to another project.");
            if (to.State == "Completed") throw new WorkTrackerException(409, $"Can't move {await KeyOfAsync(item, ct)}: {to.Name} is completed.");
            (after, afterName) = ($"S{to.Id}", to.Name);
        }
        else
        {
            double? rank = clearRank ? null : backlogRank ?? (member != null ? top.Next() : rankRow?.Rank);
            (after, afterName) = ("B" + (rank == null ? "" : R(rank.Value)), "Backlog");
        }
        if (after == before) return null;
        var beforeName = "Backlog";
        if (member != null)
        {
            var from = await _db.WorkSprints.AsNoTracking().FirstOrDefaultAsync(s => s.Id == member.SprintId, ct);
            if (from?.State == "Completed" && target != member.SprintId) throw new WorkTrackerException(409, $"Can't move {await KeyOfAsync(item, ct)}: {from.Name} is completed.");
            beforeName = from?.Name ?? "Backlog";
        }
        return new Placement(before, after, beforeName, afterName);
    }

    private async Task ApplyPlacementAsync(WorkActor a, WorkItemDb item, Placement p, string batch, CancellationToken ct)
    {
        var member = await _db.WorkSprintItems.FirstOrDefaultAsync(m => m.ItemId == item.Id && m.CompanyId == a.CompanyId, ct);
        var rankRow = await _db.WorkBacklogRanks.FirstOrDefaultAsync(r => r.ItemId == item.Id && r.CompanyId == a.CompanyId, ct);
        if (p.After[0] == 'S')
        {
            var id = long.Parse(p.After[1..], CultureInfo.InvariantCulture);
            if (rankRow != null) _db.WorkBacklogRanks.Remove(rankRow);
            if (member != null) member.SprintId = id;
            else _db.WorkSprintItems.Add(new WorkSprintItemDb { CompanyId = a.CompanyId, ItemId = item.Id, SprintId = id });
        }
        else
        {
            if (member != null) _db.WorkSprintItems.Remove(member);
            if (p.After.Length == 1) { if (rankRow != null) _db.WorkBacklogRanks.Remove(rankRow); }
            else
            {
                var rank = double.Parse(p.After[1..], CultureInfo.InvariantCulture);
                if (rankRow != null) rankRow.Rank = rank;
                else _db.WorkBacklogRanks.Add(new WorkBacklogRankDb { CompanyId = a.CompanyId, ProjectId = item.ProjectId, ItemId = item.Id, Rank = rank });
            }
        }
        var reorder = p.Before[0] == 'B' && p.After[0] == 'B';
        var e = reorder ? Event(a, "field", item.Id, item.ProjectId, "backlog rank", null, "moved")
                        : Event(a, "field", item.Id, item.ProjectId, SprintField, p.BeforeName, p.AfterName);
        Record(a, item.Id, e, batch, SprintField, p.Before, p.After);
    }

    /// <summary>The input that puts an item back where an undo record says it was.</summary>
    private static ItemInput RestorePlacement(ItemInput input, string? old) =>
        old == null || old[0] == 'B' && old.Length == 1 ? input with { SprintId = 0, ClearBacklogRank = true }
        : old[0] == 'S' ? input with { SprintId = long.Parse(old[1..], CultureInfo.InvariantCulture) }
        : input with { SprintId = 0, BacklogRank = double.Parse(old[1..], CultureInfo.InvariantCulture) };

    private async Task<string?> CurrentPlacementAsync(WorkItemDb item, CancellationToken ct)
    {
        var member = await _db.WorkSprintItems.AsNoTracking().FirstOrDefaultAsync(m => m.ItemId == item.Id && m.CompanyId == item.CompanyId, ct);
        if (member != null) return $"S{member.SprintId}";
        var rank = await _db.WorkBacklogRanks.AsNoTracking().FirstOrDefaultAsync(r => r.ItemId == item.Id && r.CompanyId == item.CompanyId, ct);
        return rank == null ? "B" : "B" + R(rank.Rank);
    }

    private async Task<string?> CurrentPointsAsync(WorkItemDb item, CancellationToken ct) =>
        (await _db.WorkItemPoints.AsNoTracking().FirstOrDefaultAsync(p => p.ItemId == item.Id && p.CompanyId == item.CompanyId, ct))?.Points.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ what the views and the search say

    private async Task<Dictionary<long, object>> SprintLabelsAsync(long company, List<long> itemIds, CancellationToken ct)
    {
        var rows = await _db.WorkSprintItems.AsNoTracking().Where(m => m.CompanyId == company && itemIds.Contains(m.ItemId)).ToListAsync(ct);
        if (rows.Count == 0) return new();
        var ids = rows.Select(r => r.SprintId).Distinct().ToList();
        var sprints = await _db.WorkSprints.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        return rows.Where(r => sprints.ContainsKey(r.SprintId)).ToDictionary(r => r.ItemId,
            r => (object)new { id = r.SprintId.ToString(CultureInfo.InvariantCulture), name = sprints[r.SprintId].Name, state = sprints[r.SprintId].State });
    }

    /// <summary>"active", "none", a sprint id or a sprint name.</summary>
    private async Task<IQueryable<WorkItemDb>> BySprintAsync(WorkActor a, IQueryable<WorkItemDb> q, string sprint, CancellationToken ct)
    {
        var text = sprint.Trim();
        var mine = _db.WorkSprints.Where(s => s.CompanyId == a.CompanyId && s.State != "Deleted");
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            var on = _db.WorkProjectSprints.Where(p => p.CompanyId == a.CompanyId).Select(p => p.ProjectId);
            return q.Where(i => on.Contains(i.ProjectId) && !_db.WorkSprintItems.Any(m => m.CompanyId == a.CompanyId && m.ItemId == i.Id));
        }
        List<long> ids;
        if (text.Equals("active", StringComparison.OrdinalIgnoreCase)) ids = await mine.Where(s => s.State == "Active").Select(s => s.Id).ToListAsync(ct);
        else if (long.TryParse(text, out var id)) ids = await mine.Where(s => s.Id == id).Select(s => s.Id).ToListAsync(ct);
        else
        {
            var lower = text.ToLowerInvariant();
            ids = await mine.Where(s => s.Name.ToLower() == lower).Select(s => s.Id).ToListAsync(ct);
        }
        return q.Where(i => _db.WorkSprintItems.Any(m => m.CompanyId == a.CompanyId && m.ItemId == i.Id && ids.Contains(m.SprintId)));
    }

    // ------------------------------------------------------------------ sprints

    private async Task NeedPlanAsync(WorkActor a, string action, long? projectId, CancellationToken ct)
    {
        await NeedReadAsync(a, ct);
        await NeedWriteAsync(a, action, null, projectId, ct);
        if (a.IsService) await DenyAsync(a, action, "Only a person can plan, start or complete sprints.", null, projectId, ct);
    }

    private async Task<bool> EnabledAsync(long company, long projectId, CancellationToken ct) =>
        await _db.WorkProjectSprints.AnyAsync(p => p.CompanyId == company && p.ProjectId == projectId, ct);

    private async Task EnableCoreAsync(WorkActor a, WorkProjectDb project, CancellationToken ct)
    {
        if (await EnabledAsync(a.CompanyId, project.Id, ct)) return;
        _db.WorkProjectSprints.Add(new WorkProjectSprintsDb { CompanyId = a.CompanyId, ProjectId = project.Id, EnabledBy = a.UserId });
        Event(a, "field", null, project.Id, "sprints", "off", "on");
    }

    public async Task<object> EnableSprintsAsync(WorkActor a, long projectId, CancellationToken ct = default)
    {
        await NeedPlanAsync(a, "sprint.plan", projectId, ct);
        var project = await ProjectAsync(a, projectId, ct);
        await EnableCoreAsync(a, project, ct);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workproject", project.Id, "work.sprint.plan", true, null, ct);
        return new { enabled = true };
    }

    private (string Name, string? Goal, DateTime Start, DateTime End) CheckSprint(SprintInput input, WorkSprintDb? current = null)
    {
        var name = input.Name == null && current != null ? current.Name : Required(input.Name, "Give the sprint a name.", 80);
        var goal = input.Goal == null && current != null ? current.Goal : Optional(input.Goal, 255);
        var start = input.StartDate == null && current != null ? current.StartDate : Date(input.StartDate, "start date") ?? throw new WorkTrackerException(400, "Give the sprint a start date.");
        var end = input.EndDate == null && current != null ? current.EndDate : Date(input.EndDate, "end date") ?? throw new WorkTrackerException(400, "Give the sprint an end date.");
        if (end < start) throw new WorkTrackerException(400, "End date must be on or after the start date.");
        return (name, goal, start, end);
    }

    private async Task NeedFreeNameAsync(long projectId, string name, long? except, CancellationToken ct)
    {
        var names = await _db.WorkSprints.AsNoTracking().Where(s => s.ProjectId == projectId && s.State != "Deleted" && s.Id != (except ?? 0)).Select(s => s.Name).ToListAsync(ct);
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            throw new WorkTrackerException(400, $"A sprint named {name} already exists in this project. Pick another name.");
    }

    private object SprintView(WorkSprintDb s) => new
    {
        id = s.Id.ToString(CultureInfo.InvariantCulture), projectId = s.ProjectId.ToString(CultureInfo.InvariantCulture), name = s.Name, goal = s.Goal,
        startDate = Day(s.StartDate), endDate = Day(s.EndDate), state = s.State,
    };

    public async Task<object> CreateSprintAsync(WorkActor a, long projectId, SprintInput input, CancellationToken ct = default)
    {
        await NeedPlanAsync(a, "sprint.create", projectId, ct);
        var project = await ProjectAsync(a, projectId, ct);
        var (name, goal, start, end) = CheckSprint(input);
        await NeedFreeNameAsync(project.Id, name, null, ct);
        var sprint = new WorkSprintDb { CompanyId = a.CompanyId, ProjectId = project.Id, Name = name, Goal = goal, StartDate = start, EndDate = end, CreatedBy = a.UserId };
        await EnableCoreAsync(a, project, ct);
        _db.WorkSprints.Add(sprint);
        Event(a, "field", null, project.Id, "sprint created", null, name);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "worksprint", sprint.Id, "work.sprint.create", true, name, ct);
        return SprintView(sprint);
    }

    public async Task<object> UpdateSprintAsync(WorkActor a, long id, SprintInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var sprint = await SprintAsync(a, id, ct);
        await NeedPlanAsync(a, "sprint.update", sprint.ProjectId, ct);
        if (sprint.State == "Completed") throw new WorkTrackerException(409, $"{sprint.Name} is completed and can't be changed.");
        var (name, goal, start, end) = CheckSprint(input, sprint);
        await NeedFreeNameAsync(sprint.ProjectId, name, sprint.Id, ct);
        if (name != sprint.Name) Event(a, "field", null, sprint.ProjectId, "sprint name", sprint.Name, name);
        if (goal != sprint.Goal) Event(a, "field", null, sprint.ProjectId, "sprint goal", "", "changed");
        if (start != sprint.StartDate || end != sprint.EndDate)
            Event(a, "field", null, sprint.ProjectId, "sprint dates", $"{Day(sprint.StartDate)} to {Day(sprint.EndDate)}", $"{Day(start)} to {Day(end)}");
        (sprint.Name, sprint.Goal, sprint.StartDate, sprint.EndDate) = (name, goal, start, end);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "worksprint", sprint.Id, "work.sprint.update", true, null, ct);
        return SprintView(sprint);
    }

    /// <summary>A sprint's state change, kept so the same Undo can put it back. The item id 0 stands for "no item".</summary>
    private void RecordState(WorkActor a, WorkSprintDb sprint, string before, string after, string batch, string what)
    {
        var e = Event(a, "field", null, sprint.ProjectId, what, before, after);
        Record(a, 0, e, batch, SprintStatePrefix + sprint.Id.ToString(CultureInfo.InvariantCulture), before, after);
    }

    public async Task<object> DeleteSprintAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var sprint = await SprintAsync(a, id, ct);
        await NeedPlanAsync(a, "sprint.delete", sprint.ProjectId, ct);
        if (sprint.State != "Planned") throw new WorkTrackerException(409, $"{sprint.Name} is {sprint.State.ToLowerInvariant()}. Only a planned sprint can be deleted.");
        if (await _db.WorkSprintItems.AnyAsync(m => m.SprintId == sprint.Id, ct))
            throw new WorkTrackerException(409, $"{sprint.Name} still has items. Move them to the backlog first.");
        var batch = Guid.NewGuid().ToString("N");
        RecordState(a, sprint, "Planned", "Deleted", batch, "sprint deleted");
        sprint.State = "Deleted";
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "worksprint", sprint.Id, "work.sprint.delete", true, null, ct);
        return new { deleted = true, undoBatch = batch };
    }

    private async Task<(int Items, int Points, int Done, int NotEstimated)> TotalsOfAsync(long company, long sprintId, CancellationToken ct)
    {
        var rows = await SprintRowsAsync(company, sprintId, ct);
        return (rows.Count, rows.Sum(r => r.Points ?? 0), rows.Where(r => r.Status == "Done").Sum(r => r.Points ?? 0), rows.Count(r => r.Points == null));
    }

    private sealed record SprintRow(long Id, string Status, long? AssigneeId, int? Points);

    private async Task<List<SprintRow>> SprintRowsAsync(long company, long sprintId, CancellationToken ct)
    {
        var ids = await _db.WorkSprintItems.AsNoTracking().Where(m => m.CompanyId == company && m.SprintId == sprintId).Select(m => m.ItemId).ToListAsync(ct);
        var items = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null && ids.Contains(i.Id)).Select(i => new { i.Id, i.Status, i.AssigneeId }).ToListAsync(ct);
        var points = await PointsAsync(company, items.Select(i => i.Id), ct);
        return items.Select(i => new SprintRow(i.Id, i.Status, i.AssigneeId, points.TryGetValue(i.Id, out var p) ? p : null)).ToList();
    }

    public async Task<object> StartSprintAsync(WorkActor a, long id, SprintInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var sprint = await SprintAsync(a, id, ct);
        await NeedPlanAsync(a, "sprint.start", sprint.ProjectId, ct);
        var batch = Guid.NewGuid().ToString("N");
        await AtomicAsync(async () =>
        {
            sprint = await SprintAsync(a, id, ct);
            if (sprint.State != "Planned") throw new WorkTrackerException(409, $"{sprint.Name} is {sprint.State.ToLowerInvariant()}, so it can't be started.");
            var active = await _db.WorkSprints.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == sprint.ProjectId && s.State == "Active", ct);
            if (active != null) throw new WorkTrackerException(409, $"{active.Name} is already active. Complete it first.");
            var (name, goal, start, end) = CheckSprint(input, sprint);
            await NeedFreeNameAsync(sprint.ProjectId, name, sprint.Id, ct);
            if ((await TotalsOfAsync(a.CompanyId, sprint.Id, ct)).Items == 0) throw new WorkTrackerException(400, "Add at least one item to the sprint before starting it.");
            (sprint.Name, sprint.Goal, sprint.StartDate, sprint.EndDate) = (name, goal, start, end);
            RecordState(a, sprint, "Planned", "Active", batch, "sprint started");
            sprint.State = "Active";
            sprint.StartedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return sprint;
        }, ct);
        await AuditAsync(a, "worksprint", sprint.Id, "work.sprint.start", true, null, ct);
        return new { sprint = SprintView(sprint), undoBatch = batch };
    }

    public async Task<object> CompleteSprintAsync(WorkActor a, long id, CompleteInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var first = await SprintAsync(a, id, ct);
        await NeedPlanAsync(a, "sprint.complete", first.ProjectId, ct);
        var choice = (input.Unfinished ?? "").Trim().ToLowerInvariant();
        if (choice is not ("sprint" or "backlog")) throw new WorkTrackerException(400, "Choose where the unfinished items go: the next sprint or the backlog.");
        var batch = Guid.NewGuid().ToString("N");
        WorkSprintDb sprint = first;
        var moved = 0;
        await AtomicAsync(async () =>
        {
            moved = 0;
            sprint = await SprintAsync(a, id, ct);
            if (sprint.State != "Active") throw new WorkTrackerException(409, $"{sprint.Name} is {sprint.State.ToLowerInvariant()}. Only an active sprint can be completed.");
            var rows = await SprintRowsAsync(a.CompanyId, sprint.Id, ct);
            var unfinished = rows.Where(r => r.Status != "Done").Select(r => r.Id).ToList();
            long? next = null;
            if (unfinished.Count > 0 && choice == "sprint")
            {
                if (input.NextSprintId is > 0)
                {
                    var target = await SprintAsync(a, input.NextSprintId.Value, ct);
                    if (target.ProjectId != sprint.ProjectId || target.State != "Planned" || target.Id == sprint.Id)
                        throw new WorkTrackerException(400, "Pick a planned sprint of this project, or make a new one.");
                    next = target.Id;
                }
                else if (input.NewSprint != null)
                {
                    var (n, g, s, e) = CheckSprint(input.NewSprint);
                    await NeedFreeNameAsync(sprint.ProjectId, n, null, ct);
                    var made = new WorkSprintDb { CompanyId = a.CompanyId, ProjectId = sprint.ProjectId, Name = n, Goal = g, StartDate = s, EndDate = e, CreatedBy = a.UserId };
                    _db.WorkSprints.Add(made);
                    Event(a, "field", null, sprint.ProjectId, "sprint created", null, n);
                    await _db.SaveChangesAsync(ct);
                    next = made.Id;
                }
                else throw new WorkTrackerException(400, "Pick the next sprint, or choose the backlog.");
            }
            sprint.RecordItems = rows.Count;
            sprint.RecordPoints = rows.Sum(r => r.Points ?? 0);
            sprint.RecordDonePoints = rows.Where(r => r.Status == "Done").Sum(r => r.Points ?? 0);
            sprint.CompletedAt = DateTime.UtcNow;
            RecordState(a, sprint, "Active", "Completed", batch, "sprint completed");
            sprint.State = "Completed";
            if (unfinished.Count > 0)
            {
                var items = (await _db.WorkItems.Where(i => i.CompanyId == a.CompanyId && unfinished.Contains(i.Id)).ToListAsync(ct)).OrderBy(i => i.Rank).ThenBy(i => i.Id).ToList();
                // the items leave the old sprint after it is Completed, so the move is checked against the target only
                var top = await TopAsync(sprint.ProjectId, items.Count, ct);
                var planned = new List<(WorkItemDb, Placement)>();
                foreach (var item in items)
                {
                    await NeedChangeAsync(a, item, "item.update", ct);
                    var p = await PlaceCompletedAsync(a, item, sprint.Id, next, top, ct);
                    if (p != null) planned.Add((item, p));
                }
                foreach (var (item, p) in planned) { await ApplyPlacementAsync(a, item, p, batch, ct); moved++; }
            }
            await _db.SaveChangesAsync(ct);
            return sprint;
        }, ct);
        await AuditAsync(a, "worksprint", sprint.Id, "work.sprint.complete", true, $"{moved} moved", ct);
        return new { sprint = SprintView(sprint), moved, undoBatch = batch };
    }

    private async Task<Placement> PlaceCompletedAsync(WorkActor a, WorkItemDb item, long from, long? next, Top top, CancellationToken ct)
    {
        var name = next == null ? "Backlog" : await _db.WorkSprints.AsNoTracking().Where(s => s.Id == next).Select(s => s.Name).FirstAsync(ct);
        var before = await _db.WorkSprints.AsNoTracking().Where(s => s.Id == from).Select(s => s.Name).FirstAsync(ct);
        return new Placement($"S{from}", next != null ? $"S{next}" : "B" + R(top.Next()), before, name);
    }

    // ------------------------------------------------------------------ moving and ranking

    /// <summary>Moves items into a sprint (or the backlog when <c>SprintId</c> is empty). All of them move, or none.</summary>
    public async Task<object> MoveItemsAsync(WorkActor a, long projectId, MoveInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        await NeedWriteAsync(a, "sprint.move", null, project.Id, ct);
        var ids = (input.ItemIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) throw new WorkTrackerException(400, "Pick at least one item to move.");
        if (ids.Count > 200) throw new WorkTrackerException(400, "Move at most 200 items at a time.");
        var batch = Guid.NewGuid().ToString("N");
        var count = 0;
        await AtomicAsync(async () =>
        {
            count = 0;
            var found = await _db.WorkItems.Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null && ids.Contains(i.Id)).ToListAsync(ct);
            if (found.Count != ids.Count || found.Any(i => i.ProjectId != project.Id)) throw new WorkTrackerException(404, "Work item not found in this project.");
            var items = ids.Select(id => found.First(i => i.Id == id)).ToList();
            var top = await TopAsync(project.Id, items.Count, ct);
            var planned = new List<(WorkItemDb, Placement)>();
            foreach (var item in items)
            {
                await NeedChangeAsync(a, item, "item.update", ct);
                if (await PlaceAsync(a, item, input.SprintId ?? 0, null, false, top, ct) is { } p) planned.Add((item, p));
            }
            foreach (var (item, p) in planned) { await ApplyPlacementAsync(a, item, p, batch, ct); count++; }
            await _db.SaveChangesAsync(ct);
            return count;
        }, ct);
        await AuditAsync(a, "workproject", project.Id, "work.sprint.move", true, $"{count} items", ct);
        return new { moved = count, undoBatch = count > 0 ? batch : null };
    }

    private List<(long Id, double Rank)> Ordered(List<WorkItemDb> items, Dictionary<long, double> ranks) =>
        items.Select(i => (i.Id, Rank: ranks.TryGetValue(i.Id, out var r) ? r : Unranked + i.Number)).OrderBy(x => x.Rank).ThenBy(x => x.Id).ToList();

    /// <summary>Puts a backlog item at a place (1 is the top), changing only that item's rank.</summary>
    public async Task<object> RankAsync(WorkActor a, long projectId, RankInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        await NeedWriteAsync(a, "sprint.rank", null, project.Id, ct);
        var itemId = input.ItemId ?? throw new WorkTrackerException(400, "Pick the item to move.");
        var inSprint = _db.WorkSprintItems.Where(m => m.CompanyId == a.CompanyId).Select(m => m.ItemId);
        var backlog = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.ProjectId == project.Id && i.DeletedAt == null && !inSprint.Contains(i.Id)).ToListAsync(ct);
        if (backlog.All(i => i.Id != itemId)) throw new WorkTrackerException(400, "That item isn't in the backlog.");
        var ranks = await _db.WorkBacklogRanks.AsNoTracking().Where(r => r.ProjectId == project.Id).ToDictionaryAsync(r => r.ItemId, r => r.Rank, ct);
        var others = Ordered(backlog.Where(i => i.Id != itemId).ToList(), ranks);
        var place = Math.Clamp(input.Position ?? 1, 1, others.Count + 1);
        double? prev = place > 1 ? others[place - 2].Rank : null, next = place <= others.Count ? others[place - 1].Rank : null;
        var rank = prev == null && next == null ? 0 : prev == null ? next!.Value - 1 : next == null ? prev.Value + 1 : (prev.Value + next.Value) / 2;
        var saved = System.Text.Json.JsonSerializer.SerializeToElement(await UpdateAsync(a, itemId, new ItemInput(BacklogRank: rank), ct));
        var batch = saved.TryGetProperty("undoBatch", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.String ? b.GetString() : null;
        return new { position = place, total = others.Count + 1, undoBatch = batch };
    }

    // ------------------------------------------------------------------ the Backlog view

    private static object TotalsView(List<SprintRow> rows, Dictionary<long, (string Name, string Kind)> people)
    {
        string NameOf(long? id) => id is long v && people.TryGetValue(v, out var p) ? p.Name : "";
        var per = rows.GroupBy(r => r.AssigneeId).OrderBy(g => g.Key == null ? 1 : 0).ThenBy(g => NameOf(g.Key), StringComparer.OrdinalIgnoreCase).Select(g => new
        {
            assignee = Who(people, g.Key), items = g.Count(), points = g.Sum(r => r.Points ?? 0), donePoints = g.Where(r => r.Status == "Done").Sum(r => r.Points ?? 0),
        }).ToList();
        return new
        {
            items = rows.Count, points = rows.Sum(r => r.Points ?? 0), donePoints = rows.Where(r => r.Status == "Done").Sum(r => r.Points ?? 0),
            notEstimated = rows.Count(r => r.Points == null), perAssignee = per,
        };
    }

    /// <summary>Everything the Backlog view and the sprint filter need for one project, in one answer.</summary>
    public async Task<object> SprintsAsync(WorkActor a, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        var canPlan = a.CanWrite && !a.IsService;
        if (!await EnabledAsync(a.CompanyId, project.Id, ct)) return new { enabled = false, canPlan, canWrite = a.CanWrite, sprints = new List<object>(), backlog = new List<string>(), items = new List<object>() };
        var sprints = await _db.WorkSprints.AsNoTracking().Where(s => s.ProjectId == project.Id && s.CompanyId == a.CompanyId && s.State != "Deleted").ToListAsync(ct);
        sprints = sprints.OrderBy(s => s.State == "Active" ? 0 : s.State == "Planned" ? 1 : 2).ThenBy(s => s.State == "Completed" ? 0 : 1).ThenByDescending(s => s.CompletedAt).ThenBy(s => s.StartDate).ThenBy(s => s.Id).ToList();
        var items = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.ProjectId == project.Id && i.DeletedAt == null).OrderBy(i => i.Rank).ThenBy(i => i.Id).Take(2000).ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        var members = await _db.WorkSprintItems.AsNoTracking().Where(m => m.CompanyId == a.CompanyId && ids.Contains(m.ItemId)).ToListAsync(ct);
        var points = await PointsAsync(a.CompanyId, ids, ct);
        var ranks = await _db.WorkBacklogRanks.AsNoTracking().Where(r => r.ProjectId == project.Id).ToDictionaryAsync(r => r.ItemId, r => r.Rank, ct);
        var people = await PeopleAsync(a.CompanyId, items.Select(i => i.AssigneeId ?? 0), ct);
        var byId = items.ToDictionary(i => i.Id);
        var inSprint = members.ToDictionary(m => m.ItemId, m => m.SprintId);
        var views = new List<object>();
        foreach (var chunk in items.Chunk(200)) views.AddRange(await ViewsAsync(a, chunk.ToList(), ct));
        var sprintViews = new List<object>();
        foreach (var s in sprints)
        {
            var rows = members.Where(m => m.SprintId == s.Id && byId.ContainsKey(m.ItemId)).Select(m => byId[m.ItemId])
                .Select(i => new SprintRow(i.Id, i.Status, i.AssigneeId, points.TryGetValue(i.Id, out var p) ? p : null)).ToList();
            sprintViews.Add(new
            {
                id = s.Id.ToString(CultureInfo.InvariantCulture), name = s.Name, goal = s.Goal, startDate = Day(s.StartDate), endDate = Day(s.EndDate), state = s.State,
                itemIds = rows.Select(r => r.Id.ToString(CultureInfo.InvariantCulture)).ToList(), totals = TotalsView(rows, people),
                record = s.State == "Completed" ? new { items = s.RecordItems, points = s.RecordPoints, donePoints = s.RecordDonePoints, at = s.CompletedAt } : null,
            });
        }
        var backlog = Ordered(items.Where(i => !inSprint.ContainsKey(i.Id)).ToList(), ranks).Select(x => x.Id.ToString(CultureInfo.InvariantCulture)).ToList();
        return new { enabled = true, canPlan, canWrite = a.CanWrite, sprints = sprintViews, backlog, items = views };
    }

    // ------------------------------------------------------------------ undoing a sprint's state

    private async Task CheckSprintStatesAsync(WorkActor a, List<Change> states, CancellationToken ct)
    {
        if (states.Count == 0) return;
        if (a.IsService) await DenyAsync(a, "sprint.undo", "Only a person can undo sprint changes.", null, null, ct);
        foreach (var c in states)
        {
            var sprint = await _db.WorkSprints.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SprintOf(c) && s.CompanyId == a.CompanyId, ct)
                         ?? throw new WorkTrackerException(404, "Sprint not found.");
            if (sprint.State != c.After) throw new WorkTrackerException(409, $"{sprint.Name} changed since, so nothing was undone.");
            if (c.Before == "Active" && await _db.WorkSprints.AnyAsync(s => s.ProjectId == sprint.ProjectId && s.State == "Active" && s.Id != sprint.Id, ct))
                throw new WorkTrackerException(409, "Another sprint is active now, so nothing was undone.");
            if (c.Before == "Planned" && c.After == "Deleted") await NeedFreeNameAsync(sprint.ProjectId, sprint.Name, sprint.Id, ct);
        }
    }

    private static long SprintOf(Change c) => long.Parse(c.Field[SprintStatePrefix.Length..], CultureInfo.InvariantCulture);

    private async Task RestoreSprintStatesAsync(WorkActor a, List<Change> states, CancellationToken ct)
    {
        foreach (var c in states)
        {
            var sprint = await _db.WorkSprints.FirstAsync(s => s.Id == SprintOf(c) && s.CompanyId == a.CompanyId, ct);
            Event(a, "field", null, sprint.ProjectId, "sprint restored", c.After, c.Before);
            sprint.State = c.Before!;
            if (c.After == "Completed") (sprint.CompletedAt, sprint.RecordItems, sprint.RecordPoints, sprint.RecordDonePoints) = (null, null, null, null);
            if (c.Before == "Planned") sprint.StartedAt = null;
            foreach (var row in c.Rows) row.UndoneAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }
}
