using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public sealed record ReleaseInput(string? Name, string? Description, string? TargetDate, bool? ClearTarget);
/// <summary>Items to add to (or take out of) a release. With <c>Move</c> an item that is in another release is moved here.</summary>
public sealed record ReleaseItemsInput(List<long>? ItemIds, bool? Move = null);
/// <summary>Marks a release Released. Open: "leave" or "move" (to MoveTo, or to a new release named NewName) when items are not Done.</summary>
public sealed record ReleaseDoneInput(string? ReleasedOn, string? Open, long? MoveTo, string? NewName);

/// <summary>Releases of a project that plans sprints: items, progress, blocked items, Released, and release notes drafted from Done items.</summary>
public sealed partial class WorkTrackerService
{
    private const string ReleaseField = "release", ReleaseEvent = "release";

    /// <summary>A release is a lead's commitment: a person with write access changes it, an agent never does.</summary>
    private async Task NeedReleaseWriteAsync(WorkActor a, string action, long? projectId, CancellationToken ct)
    {
        await NeedReadAsync(a, ct);
        await NeedWriteAsync(a, action, null, projectId, ct);
        if (a.IsService) await DenyAsync(a, action, "Only a person can create, change or release a release.", null, projectId, ct);
    }

    /// <summary>For the MCP tool that changes releases: a caller who may not is refused before anything it names is looked up.</summary>
    public Task RequireReleaseWriteAsync(WorkActor a, string action, CancellationToken ct = default) => NeedReleaseWriteAsync(a, action, null, ct);

    private async Task<WorkReleaseDb> ReleaseOfAsync(WorkActor a, long id, CancellationToken ct) =>
        await _db.WorkReleases.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == a.CompanyId && r.State != "Deleted", ct)
        ?? throw new WorkTrackerException(404, "Release not found.");

    private void ReleaseHistory(WorkActor a, WorkReleaseDb r, string before, string after) =>
        Event(a, ReleaseEvent, null, r.ProjectId, r.Id.ToString(CultureInfo.InvariantCulture), before, after);

    private async Task NeedFreeReleaseNameAsync(long projectId, string name, long? except, CancellationToken ct)
    {
        var names = await _db.WorkReleases.AsNoTracking().Where(r => r.ProjectId == projectId && r.State != "Deleted" && r.Id != (except ?? 0)).Select(r => r.Name).ToListAsync(ct);
        if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            throw new WorkTrackerException(400, $"A release named {name} already exists in this project. Pick another name.");
    }

    private async Task<Dictionary<long, List<string>>> BlockedReasonsAsync(long company, List<long> ids, CancellationToken ct)
    {
        var reasons = new Dictionary<long, List<string>>();
        var open = (await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null && ids.Contains(i.Id) && i.Status != "Done").Select(i => i.Id).ToListAsync(ct)).ToHashSet();
        List<string> For(long id) => reasons.TryGetValue(id, out var have) ? have : reasons[id] = new();
        foreach (var b in await _db.WorkItemBlocks.AsNoTracking().Where(b => b.CompanyId == company && ids.Contains(b.ItemId)).ToListAsync(ct))
            if (open.Contains(b.ItemId)) For(b.ItemId).Add(b.Reason);
        var edges = await _db.WorkDependencies.AsNoTracking().Where(d => d.CompanyId == company && ids.Contains(d.ItemId)).ToListAsync(ct);
        var blockers = await FactsAsync(company, edges.Select(e => e.BlockerId), ct);
        foreach (var e in edges)
            if (open.Contains(e.ItemId) && blockers.TryGetValue(e.BlockerId, out var f) && f.Status != "Done")
                For(e.ItemId).Add($"Waiting for {f.Key} ({f.Title})");
        return reasons;
    }

    private sealed record ReleaseRow(WorkReleaseDb Release, List<long> ItemIds);

    private object ReleaseHead(WorkReleaseDb r) => new
    {
        id = r.Id.ToString(CultureInfo.InvariantCulture), projectId = r.ProjectId.ToString(CultureInfo.InvariantCulture), name = r.Name, description = r.Description,
        targetDate = Day(r.TargetDate), state = r.State, releasedOn = Day(r.ReleasedOn), openAtRelease = r.OpenAtRelease,
        overdue = r.State == "Unreleased" && r.TargetDate != null && r.TargetDate.Value.Date < DateTime.UtcNow.Date,
    };

    private async Task<object> ProgressAsync(long company, List<long> itemIds, CancellationToken ct)
    {
        var rows = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == company && i.DeletedAt == null && itemIds.Contains(i.Id)).Select(i => new { i.Id, i.Status }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var points = await PointsAsync(company, ids, ct);
        var blocked = await BlockedReasonsAsync(company, ids, ct);
        var done = rows.Count(r => r.Status == "Done");
        return new
        {
            items = rows.Count, points = rows.Sum(r => points.GetValueOrDefault(r.Id)), donePoints = rows.Where(r => r.Status == "Done").Sum(r => points.GetValueOrDefault(r.Id)),
            done, donePercent = rows.Count == 0 ? 0 : (int)Math.Round(100.0 * done / rows.Count), blocked = blocked.Count, notEstimated = rows.Count(r => !points.ContainsKey(r.Id)),
            byStatus = Statuses.ToDictionary(s => s, s => rows.Count(r => r.Status == s)),
        };
    }

    // ------------------------------------------------------------------ the list

    public async Task<object> ReleasesAsync(WorkActor a, long projectId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var project = await ProjectAsync(a, projectId, ct);
        var canWrite = a.CanWrite && !a.IsService;
        if (!await EnabledAsync(a.CompanyId, project.Id, ct)) return new { enabled = false, canWrite, releases = new List<object>(), memberships = new Dictionary<string, string>() };
        var releases = await _db.WorkReleases.AsNoTracking().Where(r => r.CompanyId == a.CompanyId && r.ProjectId == project.Id && r.State != "Deleted").ToListAsync(ct);
        releases = releases.OrderBy(r => r.State == "Unreleased" ? 0 : 1).ThenBy(r => r.TargetDate ?? DateTime.MaxValue).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var ids = releases.Select(r => r.Id).ToList();
        var members = await _db.WorkReleaseItems.AsNoTracking().Where(m => m.CompanyId == a.CompanyId && ids.Contains(m.ReleaseId)).ToListAsync(ct);
        var views = new List<object>();
        foreach (var r in releases)
            views.Add(new { release = ReleaseHead(r), progress = await ProgressAsync(a.CompanyId, members.Where(m => m.ReleaseId == r.Id).Select(m => m.ItemId).ToList(), ct) });
        return new { enabled = true, canWrite, releases = views, memberships = members.ToDictionary(m => m.ItemId.ToString(CultureInfo.InvariantCulture), m => m.ReleaseId.ToString(CultureInfo.InvariantCulture)) };
    }

    // ------------------------------------------------------------------ one release

    public async Task<object> ReleaseAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        var memberIds = await _db.WorkReleaseItems.AsNoTracking().Where(m => m.CompanyId == a.CompanyId && m.ReleaseId == id).Select(m => m.ItemId).ToListAsync(ct);
        var hidden = await HiddenFromAsync(a, memberIds, ct);
        var seen = memberIds.Where(i => !hidden.Contains(i)).ToList();
        var progress = await ProgressAsync(a.CompanyId, seen, ct);
        var facts = await FactsAsync(a.CompanyId, seen, ct);
        var live = facts.Where(f => true).ToList();
        var points = await PointsAsync(a.CompanyId, live.Select(f => f.Key), ct);
        var blocked = await BlockedReasonsAsync(a.CompanyId, live.Select(f => f.Key).ToList(), ct);
        var people = await PeopleAsync(a.CompanyId, live.Select(f => f.Value.AssigneeId ?? 0), ct);
        var deleted = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && seen.Contains(i.Id) && i.DeletedAt != null).Select(i => i.Id).ToListAsync(ct);
        object ItemView(KeyValuePair<long, ItemFacts> f) => new
        {
            id = f.Key.ToString(CultureInfo.InvariantCulture), key = f.Value.Key, title = f.Value.Title, type = f.Value.Type, status = f.Value.Status,
            points = points.TryGetValue(f.Key, out var p) ? p : (int?)null, assignee = Who(people, f.Value.AssigneeId), reasons = blocked.GetValueOrDefault(f.Key) ?? new List<string>(),
        };
        var ordered = live.Where(f => !deleted.Contains(f.Key)).OrderBy(f => f.Value.Key.Length).ThenBy(f => f.Value.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var items = ordered.Select(ItemView).ToList();
        var blockedItems = ordered.Where(f => blocked.ContainsKey(f.Key)).Select(ItemView).ToList();
        var notes = await _db.WorkReleaseNotes.AsNoTracking().Where(n => n.CompanyId == a.CompanyId && n.ReleaseId == id && n.AuthorId == a.UserId).OrderBy(n => n.Id).ToListAsync(ct);
        var rid = id.ToString(CultureInfo.InvariantCulture);
        var events = await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == a.CompanyId && e.Type == ReleaseEvent && e.Field == rid).OrderBy(e => e.Id).ToListAsync(ct);
        var who = await PeopleAsync(a.CompanyId, events.Select(e => e.ActorId), ct);
        return new
        {
            release = ReleaseHead(release), progress, hidden = hidden.Count,
            items, blocked = blockedItems,
            canWrite = a.CanWrite && !a.IsService,
            notes = notes.Select(n => new { pageId = n.PageId.ToString(CultureInfo.InvariantCulture), itemsUsed = n.ItemsUsed, notIncluded = n.ItemsNotIncluded, createdAt = Utc(n.CreatedAt) }).ToList(),
            history = events.Select(e => new { at = Utc(e.AtUtc), actor = Who(who, e.ActorId), what = e.NewValue, before = e.OldValue }).ToList(),
        };
    }

    // ------------------------------------------------------------------ create, edit, delete

    private (string Name, string? Description, DateTime? Target) CheckRelease(ReleaseInput input, WorkReleaseDb? current = null)
    {
        var name = input.Name == null && current != null ? current.Name : Required(input.Name, "Give the release a name.", 80);
        var description = input.Description == null && current != null ? current.Description : Optional(input.Description, 500);
        var target = input.ClearTarget == true ? null : input.TargetDate == null && current != null ? current.TargetDate : Date(input.TargetDate, "target date");
        return (name, description, target);
    }

    public async Task<object> CreateReleaseAsync(WorkActor a, long projectId, ReleaseInput input, CancellationToken ct = default)
    {
        await NeedReleaseWriteAsync(a, "release.create", projectId, ct);
        var project = await ProjectAsync(a, projectId, ct);
        if (!await EnabledAsync(a.CompanyId, project.Id, ct)) throw new WorkTrackerException(409, "Turn on sprints for this project to plan releases.");
        var (name, description, target) = CheckRelease(input);
        await NeedFreeReleaseNameAsync(project.Id, name, null, ct);
        var release = new WorkReleaseDb { CompanyId = a.CompanyId, ProjectId = project.Id, Name = name, Description = description, TargetDate = target, CreatedBy = a.UserId };
        await AtomicAsync(async () =>
        {
            release.Id = 0;
            _db.WorkReleases.Add(release);
            await _db.SaveChangesAsync(ct);
            ReleaseHistory(a, release, "", $"created {name}");
            await _db.SaveChangesAsync(ct);
            return release;
        }, ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.create", true, name, ct);
        return ReleaseHead(release);
    }

    public async Task<object> UpdateReleaseAsync(WorkActor a, long id, ReleaseInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.update", release.ProjectId, ct);
        var (name, description, target) = CheckRelease(input, release);
        await NeedFreeReleaseNameAsync(release.ProjectId, name, release.Id, ct);
        if (name != release.Name) ReleaseHistory(a, release, release.Name, $"renamed to {name}");
        if (description != release.Description) ReleaseHistory(a, release, "", "description changed");
        if (target != release.TargetDate) ReleaseHistory(a, release, Day(release.TargetDate) ?? "", $"target date {Day(target) ?? "cleared"}");
        (release.Name, release.Description, release.TargetDate) = (name, description, target);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.update", true, null, ct);
        return ReleaseHead(release);
    }

    public async Task<object> DeleteReleaseAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.delete", release.ProjectId, ct);
        if (await _db.WorkReleaseItems.AnyAsync(m => m.ReleaseId == release.Id, ct))
            throw new WorkTrackerException(409, $"{release.Name} still has items. Take them out first.");
        release.State = "Deleted";
        ReleaseHistory(a, release, "", "deleted");
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.delete", true, null, ct);
        return new { deleted = true };
    }

    // ------------------------------------------------------------------ items

    public async Task<object> AddReleaseItemsAsync(WorkActor a, long id, ReleaseItemsInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.add", release.ProjectId, ct);
        if (release.State == "Released") throw new WorkTrackerException(409, $"{release.Name} is released. Reopen it to change its items.");
        var ids = (input.ItemIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) throw new WorkTrackerException(400, "Pick at least one item to add.");
        if (ids.Count > 200) throw new WorkTrackerException(400, "Add at most 200 items at a time.");
        var added = 0;
        await AtomicAsync(async () =>
        {
            added = 0;
            var items = await _db.WorkItems.Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null && ids.Contains(i.Id)).ToListAsync(ct);
            if (items.Count != ids.Count || items.Any(i => i.ProjectId != release.ProjectId)) throw new WorkTrackerException(404, "Work item not found in this project.");
            var hidden = await HiddenFromAsync(a, ids, ct);
            if (hidden.Count > 0) throw new WorkTrackerException(404, "Work item not found in this project.");
            var current = await _db.WorkReleaseItems.Where(m => m.CompanyId == a.CompanyId && ids.Contains(m.ItemId)).ToListAsync(ct);
            var releases = await _db.WorkReleases.AsNoTracking().Where(r => r.CompanyId == a.CompanyId && r.State != "Deleted").ToDictionaryAsync(r => r.Id, ct);
            var facts = await FactsAsync(a.CompanyId, ids, ct);
            foreach (var item in items)
            {
                var row = current.FirstOrDefault(m => m.ItemId == item.Id);
                if (row?.ReleaseId == release.Id) continue;
                if (row != null)
                {
                    var other = releases.GetValueOrDefault(row.ReleaseId);
                    if (input.Move != true) throw new WorkTrackerException(409, $"{facts[item.Id].Key} is already in {other?.Name ?? "another release"}. An item is in one release: take it out there first, or move it.");
                    if (other?.State == "Released") throw new WorkTrackerException(409, $"{facts[item.Id].Key} is in {other.Name}, which is released. Reopen that release first.");
                    row.ReleaseId = release.Id;
                    row.AddedAt = DateTime.UtcNow;
                    Event(a, "field", item.Id, item.ProjectId, ReleaseField, other?.Name, release.Name);
                }
                else
                {
                    _db.WorkReleaseItems.Add(new WorkReleaseItemDb { CompanyId = a.CompanyId, ReleaseId = release.Id, ItemId = item.Id });
                    Event(a, "field", item.Id, item.ProjectId, ReleaseField, null, release.Name);
                }
                added++;
            }
            if (added > 0) ReleaseHistory(a, release, "", $"added {added} item(s)");
            await _db.SaveChangesAsync(ct);
            return added;
        }, ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.add", true, $"{added} items", ct);
        return new { added };
    }

    public async Task<object> RemoveReleaseItemsAsync(WorkActor a, long id, ReleaseItemsInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.remove", release.ProjectId, ct);
        if (release.State == "Released") throw new WorkTrackerException(409, $"{release.Name} is released. Reopen it to change its items.");
        var ids = (input.ItemIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) throw new WorkTrackerException(400, "Pick at least one item to take out.");
        var rows = await _db.WorkReleaseItems.Where(m => m.CompanyId == a.CompanyId && m.ReleaseId == release.Id && ids.Contains(m.ItemId)).ToListAsync(ct);
        var projects = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ProjectId, ct);
        foreach (var row in rows)
        {
            _db.WorkReleaseItems.Remove(row);
            Event(a, "field", row.ItemId, projects.GetValueOrDefault(row.ItemId, release.ProjectId), ReleaseField, release.Name, null);
        }
        if (rows.Count > 0) ReleaseHistory(a, release, "", $"removed {rows.Count} item(s)");
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.remove", true, $"{rows.Count} items", ct);
        return new { removed = rows.Count };
    }

    // ------------------------------------------------------------------ Released and Reopen

    public async Task<object> MarkReleasedAsync(WorkActor a, long id, ReleaseDoneInput input, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var first = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.release", first.ProjectId, ct);
        var today = DateTime.UtcNow.Date;
        var on = Date(input.ReleasedOn, "released date") ?? today;
        if (on.Date > today) throw new WorkTrackerException(400, "The released date can't be in the future.");
        await AtomicAsync(async () =>
        {
            var release = await ReleaseOfAsync(a, id, ct);
            if (release.State != "Unreleased") throw new WorkTrackerException(409, $"{release.Name} is already released.");
            var members = await _db.WorkReleaseItems.Where(m => m.CompanyId == a.CompanyId && m.ReleaseId == release.Id).ToListAsync(ct);
            var inRelease = members.Select(m => m.ItemId).ToList();
            var open = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null && i.Status != "Done" && inRelease.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct);
            var choice = (input.Open ?? "").Trim().ToLowerInvariant();
            if (open.Count > 0 && choice is not ("leave" or "move"))
                throw new WorkTrackerException(400, $"{open.Count} item(s) aren't done. Choose: leave them in this release, or move them to another release.");
            var keys = await FactsAsync(a.CompanyId, open, ct);
            if (open.Count > 0 && choice == "move")
            {
                WorkReleaseDb target;
                if (input.MoveTo is > 0)
                {
                    target = await ReleaseOfAsync(a, input.MoveTo.Value, ct);
                    if (target.ProjectId != release.ProjectId || target.State != "Unreleased" || target.Id == release.Id)
                        throw new WorkTrackerException(400, "Pick another unreleased release of this project, or make a new one.");
                }
                else
                {
                    var name = Required(input.NewName, "Name the new release, or pick an existing one.", 80);
                    await NeedFreeReleaseNameAsync(release.ProjectId, name, null, ct);
                    target = new WorkReleaseDb { CompanyId = a.CompanyId, ProjectId = release.ProjectId, Name = name, CreatedBy = a.UserId };
                    _db.WorkReleases.Add(target);
                    await _db.SaveChangesAsync(ct);
                    ReleaseHistory(a, target, "", $"created {name}");
                }
                foreach (var m in members.Where(m => open.Contains(m.ItemId)))
                {
                    m.ReleaseId = target.Id;
                    Event(a, "field", m.ItemId, release.ProjectId, ReleaseField, release.Name, target.Name);
                }
                ReleaseHistory(a, target, "", $"{open.Count} item(s) moved from {release.Name}");
            }
            else if (open.Count > 0)
                release.OpenAtRelease = Cut(string.Join(", ", open.Select(i => keys.TryGetValue(i, out var f) ? f.Key : i.ToString(CultureInfo.InvariantCulture))), 1990);
            release.State = "Released";
            release.ReleasedOn = on.Date;
            ReleaseHistory(a, release, "Unreleased", $"Released on {Day(on)}" + (open.Count > 0 ? $" with {open.Count} item(s) {(choice == "move" ? "moved on" : "left open")}" : ""));
            await _db.SaveChangesAsync(ct);
            return release;
        }, ct);
        await AuditAsync(a, "workrelease", id, "work.release.release", true, null, ct);
        return await ReleaseAsync(a, id, ct);
    }

    public async Task<object> ReopenReleaseAsync(WorkActor a, long id, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.reopen", release.ProjectId, ct);
        if (release.State != "Released") throw new WorkTrackerException(409, $"{release.Name} isn't released.");
        release.State = "Unreleased";
        release.ReleasedOn = null;
        release.OpenAtRelease = null;
        ReleaseHistory(a, release, "Released", "Reopened");
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.reopen", true, null, ct);
        return await ReleaseAsync(a, id, ct);
    }

    // ------------------------------------------------------------------ release notes

    private static string Group(string type) => type switch { "Feature" => "Features", "Bug" => "Fixes", _ => "Other" };

    /// <summary>
    /// Writes a draft of release notes as a new wiki page in the author's own restricted space, from the Done items the author
    /// may see. Items they can't see are only counted. Nothing is shared or published: that is a person's act in the wiki.
    /// </summary>
    public async Task<object> DraftReleaseNotesAsync(WorkActor a, long id, WikiService wiki, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var release = await ReleaseOfAsync(a, id, ct);
        await NeedReleaseWriteAsync(a, "release.notes", release.ProjectId, ct);
        var memberIds = await _db.WorkReleaseItems.AsNoTracking().Where(m => m.CompanyId == a.CompanyId && m.ReleaseId == id).Select(m => m.ItemId).ToListAsync(ct);
        var done = await _db.WorkItems.AsNoTracking().Where(i => i.CompanyId == a.CompanyId && i.DeletedAt == null && i.Status == "Done" && memberIds.Contains(i.Id)).ToListAsync(ct);
        var hidden = await HiddenFromAsync(a, done.Select(i => i.Id), ct);
        var shown = done.Where(i => !hidden.Contains(i.Id)).ToList();
        if (shown.Count == 0) throw new WorkTrackerException(400, "This release has no Done items yet, so there is nothing to write.");
        var keys = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == a.CompanyId).ToDictionaryAsync(p => p.Id, p => p.Key, ct);
        string enc(string? s) => WebUtility.HtmlEncode(s ?? "");
        var html = new System.Text.StringBuilder();
        html.Append($"<p><em>Draft written by {enc(a.Name)} using the Work release notes writer. Items used: {shown.Count}. Not included: {hidden.Count} item(s) you cannot see.</em></p>");
        foreach (var g in shown.GroupBy(i => Group(i.Type)).OrderBy(g => g.Key == "Features" ? 0 : g.Key == "Fixes" ? 1 : 2))
        {
            html.Append($"<h2>{g.Key}</h2><ul>");
            foreach (var i in g.OrderBy(i => i.Number)) html.Append($"<li>{enc(i.Title)} ({enc(keys.GetValueOrDefault(i.ProjectId) ?? "")}-{i.Number})</li>");
            html.Append("</ul>");
        }
        var spaceName = Cut($"Release notes drafts ({a.Name})", 120);
        var space = await _db.WikiSpaces.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == a.CompanyId && s.OwnerUserId == a.UserId && s.Name == spaceName && s.ArchivedAt == null, ct);
        long spaceId = space?.Id ?? (await wiki.SaveSpaceAsync(a.CompanyId, a.UserId, false, null, spaceName,
            "Drafts made from Work releases. Only you can see this space until you share it.", null, null, "restricted", ct)).Id;
        var title = $"{release.Name} release notes";
        var taken = (await _db.WikiPages.AsNoTracking().Where(p => p.SpaceId == spaceId && p.TrashedAt == null && p.Title.StartsWith(title)).Select(p => p.Title).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 2; taken.Contains(title); n++) title = $"{release.Name} release notes ({n})";
        var page = await wiki.CreatePageAsync(a.CompanyId, a.UserId, false, spaceId, null, title, "guide", html.ToString(), ct);
        _db.WorkReleaseNotes.Add(new WorkReleaseNotesDb { CompanyId = a.CompanyId, ReleaseId = id, PageId = page.Id, AuthorId = a.UserId, ItemsUsed = shown.Count, ItemsNotIncluded = hidden.Count });
        ReleaseHistory(a, release, "", $"notes drafted: {shown.Count} item(s)");
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workrelease", release.Id, "work.release.notes", true, $"{shown.Count} items", ct);
        return new { pageId = page.Id.ToString(CultureInfo.InvariantCulture), spaceId = spaceId.ToString(CultureInfo.InvariantCulture), title = page.Title, itemsUsed = shown.Count, notIncluded = hidden.Count };
    }
}
