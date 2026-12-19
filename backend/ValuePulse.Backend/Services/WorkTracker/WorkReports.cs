using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>
/// Burndown and velocity reports. Every figure is replayed from Work's history (sprint changes, status changes, points
/// changes), never read from today's state for a day that has ended, so a past day gives the same figure on every read.
/// </summary>
public sealed partial class WorkTrackerService
{
    public const int VelocitySprints = 6;

    /// <summary>
    /// The items the actor may not see, among the candidates. Work has one visibility rule today (work:read sees every item of
    /// the company), so this is empty; reports and release notes both go through here, so a narrower rule changes one place
    /// and never leaks a key or title.
    /// </summary>
    private Task<HashSet<long>> HiddenFromAsync(WorkActor a, IEnumerable<long> itemIds, CancellationToken ct) => Task.FromResult(new HashSet<long>());

    private static long? SprintIdOf(string? value) =>
        value is { Length: > 1 } && value[0] == 'S' && long.TryParse(value[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>The items that were ever in the sprint, with their sprint, status and points rebuilt from history.</summary>
    private async Task<(List<BurnItem> Items, int Hidden)> BurnItemsAsync(WorkActor a, long sprintId, CancellationToken ct)
    {
        var company = a.CompanyId;
        var tag = "S" + sprintId.ToString(CultureInfo.InvariantCulture);
        var touched = await _db.WorkChanges.AsNoTracking().Where(c => c.CompanyId == company && c.Field == SprintField && (c.OldValue == tag || c.NewValue == tag)).Select(c => c.ItemId).Distinct().ToListAsync(ct);
        var current = await _db.WorkSprintItems.AsNoTracking().Where(m => m.CompanyId == company && m.SprintId == sprintId).Select(m => m.ItemId).ToListAsync(ct);
        var ids = touched.Concat(current).Where(i => i > 0).Distinct().ToList();
        var hidden = await HiddenFromAsync(a, ids, ct);
        var rows = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null && ids.Contains(i.Id)).Select(i => new { i.Id, i.Status }).ToListAsync(ct);
        rows = rows.Where(r => !hidden.Contains(r.Id)).ToList();
        var keep = rows.Select(r => r.Id).ToList();
        var places = await _db.WorkChanges.AsNoTracking().Include(c => c.Event).Where(c => c.CompanyId == company && c.Field == SprintField && keep.Contains(c.ItemId)).ToListAsync(ct);
        var events = await _db.WorkItemEvents.AsNoTracking()
            .Where(e => e.CompanyId == company && e.ItemId != null && keep.Contains(e.ItemId.Value) && (e.Type == "status" || (e.Type == "field" && e.Field == PointsField)))
            .OrderBy(e => e.Id).ToListAsync(ct);
        var membership = await _db.WorkSprintItems.AsNoTracking().Where(m => m.CompanyId == company && keep.Contains(m.ItemId)).ToDictionaryAsync(m => m.ItemId, m => m.SprintId, ct);
        var points = await PointsAsync(company, keep, ct);

        var items = new List<BurnItem>();
        foreach (var r in rows)
        {
            var moves = places.Where(c => c.ItemId == r.Id && c.Event != null).OrderBy(c => c.Event!.AtUtc).ThenBy(c => c.Id).ToList();
            var sprint = new Timeline<long?>(moves.Count > 0 ? SprintIdOf(moves[0].OldValue) : membership.TryGetValue(r.Id, out var m) ? m : null,
                moves.Select(c => (c.Event!.AtUtc, SprintIdOf(c.NewValue))));
            var moved = events.Where(e => e.ItemId == r.Id && e.Type == "status").ToList();
            var status = new Timeline<string>(moved.Count > 0 ? moved[0].OldValue ?? "Backlog" : r.Status, moved.Select(e => (e.AtUtc, e.NewValue ?? "Backlog")));
            var changed = events.Where(e => e.ItemId == r.Id && e.Type == "field").ToList();
            static int? Parse(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
            var pts = new Timeline<int?>(changed.Count > 0 ? Parse(changed[0].OldValue) : points.TryGetValue(r.Id, out var p) ? p : null, changed.Select(e => (e.AtUtc, Parse(e.NewValue))));
            items.Add(new BurnItem(r.Id, sprint, status, pts));
        }
        return (items, hidden.Count);
    }

    private sealed record ItemFacts(string Key, string Title, string Type, string Status, long? AssigneeId);

    private async Task<Dictionary<long, ItemFacts>> FactsAsync(long company, IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        var rows = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && set.Contains(i.Id)).Select(i => new { i.Id, i.ProjectId, i.Number, i.Title, i.Type, i.Status, i.AssigneeId }).ToListAsync(ct);
        var keys = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == company).ToDictionaryAsync(p => p.Id, p => p.Key, ct);
        return rows.ToDictionary(r => r.Id, r => new ItemFacts($"{keys.GetValueOrDefault(r.ProjectId)}-{r.Number}", r.Title, r.Type, r.Status, r.AssigneeId));
    }

    private async Task<Dictionary<string, object>> ItemCardsAsync(long company, IEnumerable<long> ids, CancellationToken ct)
    {
        var facts = await FactsAsync(company, ids, ct);
        var people = await PeopleAsync(company, facts.Values.Select(f => f.AssigneeId ?? 0), ct);
        return facts.ToDictionary(f => f.Key.ToString(CultureInfo.InvariantCulture),
            f => (object)new { id = f.Key.ToString(CultureInfo.InvariantCulture), key = f.Value.Key, title = f.Value.Title, type = f.Value.Type, assignee = Who(people, f.Value.AssigneeId) });
    }

    private static object Entry(BurnEntry e) => new { id = e.ItemId.ToString(CultureInfo.InvariantCulture), points = e.Points, status = e.Status };
    private static object MoveOf(BurnMove m) => new { id = m.ItemId.ToString(CultureInfo.InvariantCulture), points = m.Points, at = Utc(m.At) };
    private static int Pts(IEnumerable<BurnMove> moves) => moves.Sum(m => m.Points ?? 0);

    private object SprintReportHead(WorkSprintDb s) => new
    {
        id = s.Id.ToString(CultureInfo.InvariantCulture), name = s.Name, startDate = Day(s.StartDate), endDate = Day(s.EndDate), state = s.State,
        startedAt = s.StartedAt == null ? (DateTime?)null : Utc(s.StartedAt.Value), completedAt = s.CompletedAt == null ? (DateTime?)null : Utc(s.CompletedAt.Value),
    };

    public async Task<object> BurndownAsync(WorkActor a, long sprintId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var sprint = await SprintAsync(a, sprintId, ct);
        if (sprint.State == "Planned")
        {
            var rows = await SprintRowsAsync(a.CompanyId, sprint.Id, ct);
            return new { state = "Planned", sprint = SprintReportHead(sprint), planned = new { items = rows.Count, points = rows.Sum(r => r.Points ?? 0), notEstimated = rows.Count(r => r.Points == null) } };
        }
        if (sprint.StartedAt == null) return new { state = sprint.State, sprint = SprintReportHead(sprint), unavailable = true };
        var (items, hidden) = await BurnItemsAsync(a, sprint.Id, ct);
        var now = DateTime.UtcNow;
        var result = WorkBurndown.Burndown(items, sprint.Id, sprint.StartedAt.Value, sprint.StartDate, sprint.EndDate, sprint.CompletedAt, now);
        var used = result.Days.SelectMany(d => d.RemainingItems.Select(e => e.ItemId).Concat(d.Added.Select(m => m.ItemId)).Concat(d.Removed.Select(m => m.ItemId)).Concat(d.Completed.Select(m => m.ItemId)))
            .Concat(result.StartItems.Select(e => e.ItemId)).Distinct().ToList();
        var last = result.Days.LastOrDefault(d => d.HasLine);
        var todayIndex = sprint.State == "Active" ? result.Days.FindIndex(d => d.Date == now.Date) : -1;
        return new
        {
            state = sprint.State, final = sprint.State == "Completed", sprint = SprintReportHead(sprint),
            startScope = result.StartScope, startItems = result.StartItems.Select(Entry).ToList(), notEstimated = result.NotEstimated,
            itemsNow = last?.RemainingItems.Count, today = todayIndex < 0 ? (int?)null : todayIndex + 1, dayCount = result.Days.Count, hidden,
            days = result.Days.Select((d, i) => new
            {
                n = i + 1, date = Day(d.Date), hasLine = d.HasLine, remaining = d.Remaining, ideal = Math.Round(d.Ideal, 2),
                addedPoints = Pts(d.Added), removedPoints = Pts(d.Removed), completedPoints = Pts(d.Completed),
                remainingItems = d.RemainingItems.Select(Entry).ToList(), added = d.Added.Select(MoveOf).ToList(), removed = d.Removed.Select(MoveOf).ToList(), completed = d.Completed.Select(MoveOf).ToList(),
            }).ToList(),
            items = await ItemCardsAsync(a.CompanyId, used, ct),
        };
    }

    public async Task<object> VelocityAsync(WorkActor a, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        var all = await _db.WorkSprints.AsNoTracking().Where(s => s.CompanyId == a.CompanyId && s.ProjectId == project.Id && s.State == "Completed" && s.CompletedAt != null).ToListAsync(ct);
        var shown = all.OrderByDescending(s => s.CompletedAt).Take(VelocitySprints).OrderBy(s => s.CompletedAt).ToList();
        var rows = new List<object>();
        var used = new HashSet<long>();
        var hiddenTotal = 0;
        var done = new List<int>();
        var agents = await _db.Users.AsNoTracking().Where(u => u.CompanyId == a.CompanyId && u.Kind == "service").Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        var agentIds = agents.Where(u => ValuePulse.Backend.API.Services.Auth.AgentRoles.IsAiAgent(u.Name)).Select(u => u.Id).ToHashSet();
        foreach (var s in shown)
        {
            if (s.StartedAt == null) { rows.Add(new { sprint = SprintReportHead(s), unavailable = true }); continue; }
            var (items, hidden) = await BurnItemsAsync(a, s.Id, ct);
            hiddenTotal = Math.Max(hiddenTotal, hidden);
            var v = WorkBurndown.Velocity(items, s.Id, s.StartedAt.Value, s.CompletedAt!.Value);
            var doneIds = v.CompletedItems.Select(e => e.ItemId).ToList();
            var assignee = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && doneIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.AssigneeId, ct);
            var agentPoints = v.CompletedItems.Where(e => assignee.GetValueOrDefault(e.ItemId) is long who && agentIds.Contains(who)).Sum(e => e.Points ?? 0);
            foreach (var id in v.CommittedItems.Select(e => e.ItemId).Concat(v.CompletedItems.Select(e => e.ItemId))) used.Add(id);
            done.Add(v.Completed);
            rows.Add(new
            {
                sprint = SprintReportHead(s), committed = v.Committed, completed = v.Completed, addedPoints = Pts(v.Added), removedPoints = Pts(v.Removed),
                addedItems = v.Added.Count, removedItems = v.Removed.Count, agentShare = agentPoints,
                notEstimated = v.CommittedItems.Count(e => e.Points == null),
                committedItems = v.CommittedItems.Select(Entry).ToList(), completedItems = v.CompletedItems.Select(Entry).ToList(),
                addedList = v.Added.Select(MoveOf).ToList(), removedList = v.Removed.Select(MoveOf).ToList(),
            });
        }
        return new
        {
            sprints = rows, completedSprints = all.Count, shown = shown.Count,
            average = done.Count >= 2 ? Math.Round(done.Average(), 1) : (double?)null, averageOf = done.Count,
            hidden = hiddenTotal, items = await ItemCardsAsync(a.CompanyId, used, ct),
        };
    }
}
