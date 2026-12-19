using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record BlockInput(string? Reason, long? UnblockerId);

/// <summary>
/// The board's side of the tracker: the one query behind the project search, the quick filters, global search and the
/// work answers; blocked state, epics and a person's or agent's work profile.
/// </summary>
public sealed partial class WorkTrackerService
{
    /// <summary>Search words and quick filters. "Needs me" means the same here and in the answers.</summary>
    private async Task<IQueryable<WorkItemDb>> NarrowAsync(WorkActor a, IQueryable<WorkItemDb> q, ItemFilter f, CancellationToken ct)
    {
        var me = a.UserId;
        if (f.Mine) q = q.Where(i => i.AssigneeId == me);
        if (f.NeedsMe)
            q = q.Where(i => i.Status != "Done" && (i.AssigneeId == me || (i.Status == "InReview" && i.CreatedBy == me)
                                                    || _db.WorkItemBlocks.Any(b => b.CompanyId == a.CompanyId && b.ItemId == i.Id && b.UnblockerId == me)));
        if (f.Agents)
        {
            var services = await Assignable(a.CompanyId).Where(u => u.Kind == "service").Select(u => u.Id).ToListAsync(ct);
            q = q.Where(i => i.AssigneeId != null && services.Contains(i.AssigneeId.Value));
        }
        if (f.Blocked) q = q.Where(i => _db.WorkItemBlocks.Any(b => b.CompanyId == a.CompanyId && b.ItemId == i.Id));
        if (f.Recent)
        {
            var since = DateTime.UtcNow.AddHours(-24);
            q = q.Where(i => i.UpdatedAt >= since);
        }
        if (!string.IsNullOrWhiteSpace(f.Sprint)) q = await BySprintAsync(a, q, f.Sprint, ct);
        if (!string.IsNullOrWhiteSpace(f.Q)) q = await MatchingAsync(a, q, f.Q, ct);
        return q;
    }

    /// <summary>Every word must be found in the item's key, title, description, labels or comments.</summary>
    private async Task<IQueryable<WorkItemDb>> MatchingAsync(WorkActor a, IQueryable<WorkItemDb> q, string text, CancellationToken ct)
    {
        // sprint:active, sprint:none, sprint:Name or sprint:"Two words" narrow by sprint; the rest are words to find
        text = Storable(text.Length > 200 ? text[..200] : text);
        foreach (Match m in Regex.Matches(text, "sprint:(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase))
            q = await BySprintAsync(a, q, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, ct);
        text = Regex.Replace(text, "sprint:(?:\"[^\"]+\"|\\S+)", " ", RegexOptions.IgnoreCase);
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8);
        foreach (var word in words)
        {
            long projectId = 0;
            var number = 0;
            if (Regex.Match(word, "^([a-z][a-z0-9]{1,9})-([0-9]{1,8})$") is { Success: true } key)
            {
                var prefix = key.Groups[1].Value.ToUpperInvariant();
                projectId = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId && p.Key == prefix).Select(p => p.Id).FirstOrDefaultAsync(ct);
                number = int.Parse(key.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            var w = word;
            q = projectId > 0
                ? q.Where(i => i.ProjectId == projectId && i.Number == number)
                : q.Where(i => i.Title.ToLower().Contains(w) || (i.Description != null && i.Description.ToLower().Contains(w))
                               || _db.WorkItemComments.Any(c => c.CompanyId == a.CompanyId && c.ItemId == i.Id && c.Text.ToLower().Contains(w)));
        }
        return q;
    }

    /// <summary>
    /// For global and WorkIQ search, which everyone uses: someone without work access simply gets nothing (no error,
    /// no count), rather than a refusal on every keystroke.
    /// </summary>
    public async Task<List<object>> SearchAsync(WorkActor a, string? text, CancellationToken ct = default)
    {
        if (!a.CanRead || string.IsNullOrWhiteSpace(text)) return new();
        var q = await MatchingAsync(a, Items(a.CompanyId), text, ct);
        return await ViewsAsync(a, await q.OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id).Take(8).ToListAsync(ct), ct);
    }

    private static bool IsImage(string name) => Regex.IsMatch(name, @"\.(png|jpe?g|gif|webp)$", RegexOptions.IgnoreCase);

    /// <param name="undoBatch">Given back by an update, so the caller can undo exactly what it just changed.</param>
    private async Task<List<object>> ViewsAsync(WorkActor a, List<WorkItemDb> items, CancellationToken ct, string? undoBatch = null)
    {
        var company = a.CompanyId;
        var projects = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == company).ToDictionaryAsync(p => p.Id, ct);
        var ids = items.Select(i => i.Id).ToList();
        var links = await _db.WorkItemLinks.AsNoTracking().Where(l => l.CompanyId == company && ids.Contains(l.ItemId))
            .Select(l => new { l.Id, l.ItemId, l.Kind, l.TargetId }).ToListAsync(ct);
        var comments = await _db.WorkItemComments.AsNoTracking().Where(c => c.CompanyId == company && ids.Contains(c.ItemId)).Select(c => c.ItemId).ToListAsync(ct);
        var blocks = await _db.WorkItemBlocks.AsNoTracking().Where(b => b.CompanyId == company && ids.Contains(b.ItemId)).ToDictionaryAsync(b => b.ItemId, ct);
        var memberships = await _db.WorkItemEpics.AsNoTracking().Where(m => m.CompanyId == company && (ids.Contains(m.ItemId) || ids.Contains(m.EpicId))).ToListAsync(ct);
        var related = memberships.SelectMany(m => new[] { m.ItemId, m.EpicId }).Distinct().ToList();
        var others = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null && related.Contains(i.Id))
            .Select(i => new { i.Id, i.ProjectId, i.Number, i.Title, i.Status, i.AssigneeId }).ToDictionaryAsync(i => i.Id, ct);
        var structure = await StructureAsync(company, items, projects, ct);
        var costs = await WorkRecorded.CostsAsync(_db, company, ids, ct);
        var storyPoints = await PointsAsync(company, ids, ct);
        var sprintOf = await SprintLabelsAsync(company, ids, ct);
        var decisions = await DecisionsAsync(company, items.Where(i => i.Type == ApprovalType).Select(i => i.Id).ToList(), ct);
        var people = await PeopleAsync(company, items.SelectMany(i => new[] { i.AssigneeId ?? 0, i.CreatedBy })
            .Concat(others.Values.Select(o => o.AssigneeId ?? 0))
            .Concat(blocks.Values.SelectMany(b => new[] { b.UnblockerId ?? 0, b.BlockedBy })), ct);
        string Key(long projectId, int number) => $"{projects.GetValueOrDefault(projectId)?.Key}-{number}";

        // a cover is shown only to someone who may open that file
        var covers = new Dictionary<long, string>();
        foreach (var l in links.Where(l => l.Kind == "Cover" && l.TargetId != null).OrderBy(l => l.Id))
            if (await _targets.VisibleNameAsync("WorkDocument", l.TargetId!.Value, a, ct) is { } name && IsImage(name))
                covers[l.ItemId] = l.TargetId!.Value.ToString();

        return items.Select(i =>
        {
            var parent = memberships.FirstOrDefault(m => m.ItemId == i.Id) is { } pm ? others.GetValueOrDefault(pm.EpicId) : null;
            var children = memberships.Where(m => i.Type == "Epic" && m.EpicId == i.Id && others.ContainsKey(m.ItemId)).Select(m => others[m.ItemId]).ToList();
            var block = blocks.GetValueOrDefault(i.Id);
            return (object)new
            {
                id = i.Id.ToString(), key = Key(i.ProjectId, i.Number), projectId = i.ProjectId.ToString(), projectName = projects.GetValueOrDefault(i.ProjectId)?.Name,
                title = i.Title, description = i.Description, type = i.Type, status = i.Status, priority = i.Priority,
                assignee = Who(people, i.AssigneeId), createdBy = Who(people, i.CreatedBy), labels = i.Labels,
                dueDate = i.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rank = i.Rank,
                linkCount = links.Count(l => l.ItemId == i.Id && l.Kind != "Cover"), evidenceCount = links.Count(l => l.ItemId == i.Id && l.Kind == "Evidence"),
                commentCount = comments.Count(c => c == i.Id),
                blocked = block == null ? null : new { reason = block.Reason, unblocker = Who(people, block.UnblockerId), by = Who(people, block.BlockedBy), at = Utc(block.BlockedAt) },
                epic = parent == null ? null : new { id = parent.Id.ToString(), key = Key(parent.ProjectId, parent.Number), title = parent.Title },
                progress = children.Count == 0 ? null : new { done = children.Count(c => c.Status == "Done"), total = children.Count },
                members = children.Count == 0 ? null : children.Select(c => c.AssigneeId).Append(i.AssigneeId).Distinct().Select(x => Who(people, x)).Where(x => x != null).ToList(),
                coverFileId = covers.GetValueOrDefault(i.Id),
                undoBatch,
                points = storyPoints.TryGetValue(i.Id, out var pts) ? pts : (int?)null,
                sprint = sprintOf.GetValueOrDefault(i.Id),
                decision = i.Status is "Done" or "InProgress" ? decisions.GetValueOrDefault(i.Id) : null,
                costUsd = costs.TryGetValue(i.Id, out var cost) ? cost : (decimal?)null,
                startDate = i.Type == MilestoneType ? null : Day(structure.Schedules.GetValueOrDefault(i.Id)?.StartDate),
                effortHours = structure.Schedules.GetValueOrDefault(i.Id)?.EffortHours,
                repeat = structure.Schedules.GetValueOrDefault(i.Id)?.Repeat,
                parent = structure.Parents.GetValueOrDefault(i.Id),
                subtasks = structure.Subtasks.GetValueOrDefault(i.Id),
                waiting = structure.Waiting.GetValueOrDefault(i.Id),
                otherProjects = structure.Extra[i.Id].Select(p => (object)new { id = p.ToString(), name = projects.GetValueOrDefault(p)?.Name, key = projects.GetValueOrDefault(p)?.Key }).ToList(),
                createdAt = Utc(i.CreatedAt), updatedAt = Utc(i.UpdatedAt),
            };
        }).ToList();
    }

    private async Task<WorkItemDb> EpicAsync(WorkActor a, long epicId, long projectId, long? itemId, string itemType, CancellationToken ct)
    {
        if (itemType == "Epic") throw new WorkTrackerException(400, "An epic can't belong to another epic.");
        var epic = await _db.WorkItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == epicId && i.CompanyId == a.CompanyId && i.DeletedAt == null, ct);
        if (epic == null || epic.Type != "Epic" || epic.ProjectId != projectId || epic.Id == itemId)
            throw new WorkTrackerException(400, "Pick an epic of the same project.");
        return epic;
    }

    // ------------------------------------------------------------------ blocked

    public async Task<object> BlockAsync(WorkActor a, long id, BlockInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "item.block", ct);
        if (item.Status == "Done") throw new WorkTrackerException(400, "A done item can't be blocked.");
        var reason = Required(input.Reason, "Say why it is blocked.", 200);
        var unblocker = input.UnblockerId is > 0 ? await AssigneeAsync(a, input.UnblockerId.Value, ct) : null;
        var block = await _db.WorkItemBlocks.FirstOrDefaultAsync(b => b.CompanyId == a.CompanyId && b.ItemId == id, ct);
        var before = block == null ? null : BlockValue(block.Reason, block.UnblockerId);
        if (block == null) _db.WorkItemBlocks.Add(block = new WorkItemBlockDb { CompanyId = a.CompanyId, ItemId = id });
        (block.Reason, block.UnblockerId, block.BlockedBy) = (reason, unblocker?.Id, a.UserId);
        var blocked = Event(a, "blocked", item.Id, item.ProjectId, oldValue: unblocker?.Name, newValue: reason);
        var after = BlockValue(reason, unblocker?.Id);
        if (before != after) Record(a, item.Id, blocked, Guid.NewGuid().ToString("N"), BlockedField, before, after);
        if (unblocker != null) await NotifyAsync(a, item, "blocked", $"needs you to unblock it: {reason}", new[] { unblocker.Id }, ct);
        (item.UpdatedBy, item.UpdatedAt) = (a.UserId, DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", item.Id, "work.item.block", true, null, ct);
        return (await ViewsAsync(a, new() { item }, ct))[0];
    }

    public async Task<object> UnblockAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await NeedChangeAsync(a, item, "item.unblock", ct);
        if (await ClearBlockAsync(a, item, ct) is { } cleared)
        {
            // only an unblock someone asked for is undoable; the one that comes with "Done" goes back with the status
            Record(a, item.Id, cleared.Event, Guid.NewGuid().ToString("N"), BlockedField, cleared.Was, null);
            (item.UpdatedBy, item.UpdatedAt) = (a.UserId, DateTime.UtcNow);
            await _db.SaveChangesAsync(ct);
            await AuditAsync(a, "workitem", item.Id, "work.item.unblock", true, null, ct);
        }
        return (await ViewsAsync(a, new() { item }, ct))[0];
    }

    /// <summary>Removes the block, if any, with its history line. The caller saves.</summary>
    private async Task<(WorkItemEventDb Event, string Was)?> ClearBlockAsync(WorkActor a, WorkItemDb item, CancellationToken ct)
    {
        var block = await _db.WorkItemBlocks.FirstOrDefaultAsync(b => b.CompanyId == a.CompanyId && b.ItemId == item.Id, ct);
        if (block == null) return null;
        _db.WorkItemBlocks.Remove(block);
        return (Event(a, "unblocked", item.Id, item.ProjectId, oldValue: block.Reason), BlockValue(block.Reason, block.UnblockerId));
    }

    // ------------------------------------------------------------------ work profile

    /// <summary>Monday 00:00 of the current week where the asker is, as UTC.</summary>
    public static DateTime WeekStartUtc(string? timeZone, DateTime nowUtc)
    {
        var zone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(timeZone))
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { }
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
        var monday = DateTime.SpecifyKind(local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)), DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(monday)) monday = monday.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(monday, zone);
    }

    private IQueryable<WorkItemDb> Items(long company) => _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null);

    private IQueryable<WorkItemDb> FinishedBy(long company, long userId, DateTime since)
    {
        var done = _db.WorkItemEvents.Where(e => e.CompanyId == company && e.Type == "status" && e.NewValue == "Done" && e.AtUtc >= since).Select(e => e.ItemId);
        return Items(company).Where(i => i.AssigneeId == userId && i.Status == "Done" && done.Contains(i.Id));
    }

    private static Task<List<WorkItemDb>> Newest(IQueryable<WorkItemDb> q, CancellationToken ct) =>
        q.OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id).Take(200).ToListAsync(ct);

    public async Task<object> ProfileAsync(WorkActor a, long userId, string? timeZone, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var user = await Assignable(a.CompanyId).FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw new WorkTrackerException(404, "No person or AI agent was found here.");
        var mine = Items(a.CompanyId).Where(i => i.AssigneeId == userId);
        var blocked = mine.Where(i => i.Status != "Done" && _db.WorkItemBlocks.Any(b => b.CompanyId == a.CompanyId && b.ItemId == i.Id));
        return new
        {
            who = new { id = user.Id.ToString(), name = user.Name, kind = user.Kind == "service" ? "agent" : "person" },
            inProgress = await ViewsAsync(a, await Newest(mine.Where(i => i.Status == "InProgress"), ct), ct),
            inReview = await ViewsAsync(a, await Newest(mine.Where(i => i.Status == "InReview"), ct), ct),
            blocked = await ViewsAsync(a, await Newest(blocked, ct), ct),
            finished = await ViewsAsync(a, await Newest(FinishedBy(a.CompanyId, userId, WeekStartUtc(timeZone, DateTime.UtcNow)), ct), ct),
        };
    }
}
