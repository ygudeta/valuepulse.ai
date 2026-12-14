using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>
/// Each person's side of the tracker: My work, the inbox and following, mentions and reactions, approval decisions,
/// due-date reminders and undo.
/// </summary>
public sealed partial class WorkTrackerService
{
    public const string ApprovalType = "Approval";
    public static readonly string[] Reactions = { "👍", "❤️", "🎉", "👀", "✅" };

    // ------------------------------------------------------------------ my work

    /// <summary>Each open item assigned to the caller, in exactly one group; the first that fits wins.</summary>
    public async Task<object> MyWorkAsync(WorkActor a, string? today, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var day = Date(today, "date") ?? DateTime.UtcNow.Date;
        var items = await Items(a.CompanyId).Where(i => i.AssigneeId == a.UserId && i.Status != "Done").OrderBy(i => i.DueDate).ThenBy(i => i.Id).Take(500).ToListAsync(ct);
        var ids = items.Select(i => (long?)i.Id).ToList();
        var assigned = (await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == a.CompanyId && e.Type == "assignee" && ids.Contains(e.ItemId))
                .Select(e => new { e.ItemId, e.AtUtc }).ToListAsync(ct))
            .GroupBy(e => e.ItemId!.Value).ToDictionary(g => g.Key, g => g.Max(e => e.AtUtc));
        var recent = DateTime.UtcNow.AddDays(-3);
        string Group(WorkItemDb i) =>
            i.DueDate <= day ? "today"
            : i.DueDate <= day.AddDays(7) ? "upcoming"
            : assigned.GetValueOrDefault(i.Id, i.CreatedAt) >= recent ? "recent"
            : "later";
        var views = await ViewsAsync(a, items, ct);
        return new { me = a.UserId.ToString(), canWrite = a.CanWrite, items = items.Select((i, n) => new { group = Group(i), item = views[n] }).ToList() };
    }

    // ------------------------------------------------------------------ following

    /// <summary>Who hears about each item: creator, assignee, commenters and followers, less those who unfollowed.</summary>
    private static async Task<Dictionary<long, HashSet<long>>> FollowersAsync(AppDbContext db, long company, List<WorkItemDb> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var authors = await db.WorkItemComments.AsNoTracking().Where(c => c.CompanyId == company && ids.Contains(c.ItemId)).Select(c => new { c.ItemId, c.AuthorId }).ToListAsync(ct);
        var rows = await db.WorkFollows.AsNoTracking().Where(f => f.CompanyId == company && ids.Contains(f.ItemId)).ToListAsync(ct);
        return items.ToDictionary(i => i.Id, i =>
        {
            var set = new HashSet<long>(authors.Where(c => c.ItemId == i.Id).Select(c => c.AuthorId)) { i.CreatedBy };
            if (i.AssigneeId is long who) set.Add(who);
            foreach (var f in rows.Where(f => f.ItemId == i.Id))
                if (f.Following) set.Add(f.UserId);
                else set.Remove(f.UserId);
            return set;
        });
    }

    private Task<Dictionary<long, HashSet<long>>> FollowersAsync(long company, List<WorkItemDb> items, CancellationToken ct) => FollowersAsync(_db, company, items, ct);

    /// <summary>Records the choice; the caller saves. <paramref name="onlyIfUnfollowed"/> turns an unfollow back on and adds nothing else.</summary>
    private async Task SetFollowAsync(long company, long itemId, long userId, bool following, bool onlyIfUnfollowed, CancellationToken ct)
    {
        var row = await _db.WorkFollows.FirstOrDefaultAsync(f => f.CompanyId == company && f.ItemId == itemId && f.UserId == userId, ct);
        if (row != null) row.Following = following;
        else if (!onlyIfUnfollowed) _db.WorkFollows.Add(new WorkFollowDb { CompanyId = company, ItemId = itemId, UserId = userId, Following = following });
    }

    public async Task<object> FollowAsync(WorkActor a, long id, bool following, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        await SetFollowAsync(a.CompanyId, item.Id, a.UserId, following, false, ct);
        await _db.SaveChangesAsync(ct);
        return new { following };
    }

    // ------------------------------------------------------------------ inbox

    /// <summary>Adds an entry per recipient (never the actor). The caller saves, with the change itself.</summary>
    private async Task NotifyAsync(WorkActor a, WorkItemDb item, string kind, string text, IEnumerable<long> recipients, CancellationToken ct)
    {
        foreach (var user in recipients.Distinct().Where(u => u != a.UserId))
        {
            _db.WorkNotifications.Add(new WorkNotificationDb { CompanyId = a.CompanyId, UserId = user, ItemId = item.Id, ActorId = a.UserId, Kind = kind, Text = Cut(text, 300) });
            // being given the item or named in it starts the following again
            if (kind is "assigned" or "mention") await SetFollowAsync(a.CompanyId, item.Id, user, true, kind == "assigned", ct);
        }
    }

    private async Task NotifyUpdateAsync(WorkActor a, WorkItemDb item, long? assigneeWas, string statusWas, DateTime? dueWas, CancellationToken ct)
    {
        var assigned = item.AssigneeId != assigneeWas ? item.AssigneeId : null;
        if (assigned is long who) await NotifyAsync(a, item, "assigned", "assigned it to you", new[] { who }, ct);
        if (item.Status == statusWas && item.DueDate == dueWas) return;
        var followers = (await FollowersAsync(a.CompanyId, new() { item }, ct))[item.Id];
        if (assigned is long fresh) followers.Remove(fresh); // "assigned it to you" already says it
        if (item.Status != statusWas) await NotifyAsync(a, item, "status", $"moved it to {StatusName(item.Status)}", followers, ct);
        if (item.DueDate != dueWas)
            await NotifyAsync(a, item, "due", item.DueDate == null ? "removed the due date" : $"moved the due date to {Day(item.DueDate)}", followers, ct);
    }

    private static string StatusName(string status) => status switch { "InProgress" => "In progress", "InReview" => "In review", _ => status };

    private async Task NotifyCommentAsync(WorkActor a, WorkItemDb item, string text, CancellationToken ct)
    {
        var mentioned = await MentionedAsync(a.CompanyId, text, ct);
        var excerpt = text.Length > 160 ? Cut(text, 160) + "…" : text;
        await SetFollowAsync(a.CompanyId, item.Id, a.UserId, true, true, ct);
        var followers = (await FollowersAsync(a.CompanyId, new() { item }, ct))[item.Id];
        await NotifyAsync(a, item, "mention", $"mentioned you: {excerpt}", mentioned, ct);
        await NotifyAsync(a, item, "comment", $"commented: {excerpt}", followers.Except(mentioned), ct);
    }

    /// <summary>People and agents named as @Name (an agent also without "(AI agent)"). Longer names are matched first.</summary>
    private async Task<List<long>> MentionedAsync(long company, string text, CancellationToken ct)
    {
        var found = new List<long>();
        if (!text.Contains('@')) return found;
        var users = await Assignable(company).Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        var names = users.SelectMany(u => new[] { (u.Id, u.Name), (u.Id, Name: Regex.Replace(u.Name, @"\s*\(ai agent\)$", "", RegexOptions.IgnoreCase)) })
            .Distinct().OrderByDescending(u => u.Name.Length);
        foreach (var (id, name) in names)
        {
            var pattern = "@" + Regex.Escape(name) + @"(?![\p{L}\p{N}])";
            if (!Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase)) continue;
            found.Add(id);
            text = Regex.Replace(text, pattern, " ", RegexOptions.IgnoreCase);
        }
        return found.Distinct().ToList();
    }

    private IQueryable<WorkNotificationDb> MyEntries(WorkActor a) =>
        _db.WorkNotifications.Where(n => n.CompanyId == a.CompanyId && n.UserId == a.UserId
                                         && _db.WorkItems.Any(i => i.Id == n.ItemId && i.CompanyId == a.CompanyId && i.DeletedAt == null));

    public async Task<int> UnreadAsync(WorkActor a, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        return await MyEntries(a).CountAsync(n => n.ReadAt == null && n.ArchivedAt == null, ct);
    }

    public async Task<object> InboxAsync(WorkActor a, string? box, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var archived = string.Equals(box, "archived", StringComparison.OrdinalIgnoreCase);
        var rows = await MyEntries(a).AsNoTracking().Where(n => (n.ArchivedAt != null) == archived).OrderByDescending(n => n.AtUtc).ThenByDescending(n => n.Id).Take(200).ToListAsync(ct);
        var itemIds = rows.Select(n => n.ItemId).Distinct().ToList();
        var items = await Items(a.CompanyId).Where(i => itemIds.Contains(i.Id)).ToListAsync(ct);
        var views = await ViewsAsync(a, items, ct);
        var byId = items.Select((i, n) => (i.Id, View: views[n])).ToDictionary(x => x.Id, x => x.View);
        var people = await PeopleAsync(a.CompanyId, rows.Select(n => n.ActorId ?? 0), ct);
        return new
        {
            unread = await UnreadAsync(a, ct),
            entries = rows.Select(n => new
            {
                id = n.Id.ToString(), kind = n.Kind, text = n.Text, at = Utc(n.AtUtc), read = n.ReadAt != null, archived = n.ArchivedAt != null,
                actor = Who(people, n.ActorId), item = byId.GetValueOrDefault(n.ItemId),
            }).ToList(),
        };
    }

    /// <summary>Only the caller's own entries; anyone else's is not found.</summary>
    public async Task<object> MarkAsync(WorkActor a, long id, bool? read, bool? archived, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var row = await MyEntries(a).FirstOrDefaultAsync(n => n.Id == id, ct) ?? throw new WorkTrackerException(404, "That inbox entry wasn't found.");
        if (read is bool r) row.ReadAt = r ? row.ReadAt ?? DateTime.UtcNow : null;
        if (archived is bool x) row.ArchivedAt = x ? row.ArchivedAt ?? DateTime.UtcNow : null;
        await _db.SaveChangesAsync(ct);
        return new { id = row.Id.ToString(), read = row.ReadAt != null, archived = row.ArchivedAt != null, unread = await UnreadAsync(a, ct) };
    }

    /// <summary>
    /// "Due tomorrow" and "overdue" entries for followers of open items, once per item and due date. Days are UTC.
    /// Run by the background worker.
    /// </summary>
    public static async Task<int> SweepDueAsync(AppDbContext db, DateTime nowUtc, CancellationToken ct = default)
    {
        var tomorrow = DateTime.SpecifyKind(nowUtc.Date.AddDays(1), DateTimeKind.Unspecified);
        var today = tomorrow.AddDays(-1);
        var due = await db.WorkItems.AsNoTracking()
            .Where(i => i.DeletedAt == null && i.Status != "Done" && i.DueDate != null && (i.DueDate == tomorrow || i.DueDate < today)).ToListAsync(ct);
        var added = 0;
        foreach (var company in due.GroupBy(i => i.CompanyId))
        {
            var items = company.ToList();
            var followers = await FollowersAsync(db, company.Key, items, ct);
            var ids = items.Select(i => i.Id).ToList();
            var sent = (await db.WorkNotifications.AsNoTracking().Where(n => n.CompanyId == company.Key && n.DedupKey != null && ids.Contains(n.ItemId))
                .Select(n => new { n.UserId, n.DedupKey }).ToListAsync(ct)).Select(n => (n.UserId, n.DedupKey)).ToHashSet();
            foreach (var item in items)
            {
                var kind = item.DueDate == tomorrow ? "due_tomorrow" : "overdue";
                var date = item.DueDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var key = $"{kind}:{item.Id}:{date}";
                foreach (var user in followers[item.Id].Where(u => !sent.Contains((u, key))))
                {
                    db.WorkNotifications.Add(new WorkNotificationDb
                    {
                        CompanyId = company.Key, UserId = user, ItemId = item.Id, Kind = kind, DedupKey = key,
                        Text = kind == "overdue" ? $"is overdue (was due {date})" : $"is due tomorrow ({date})",
                    });
                    added++;
                }
            }
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    // ------------------------------------------------------------------ reactions

    private async Task<Dictionary<long, List<object>>> ReactionsAsync(WorkActor a, List<long> commentIds, CancellationToken ct)
    {
        var rows = await _db.WorkReactions.AsNoTracking().Where(r => r.CompanyId == a.CompanyId && commentIds.Contains(r.CommentId)).OrderBy(r => r.Id).ToListAsync(ct);
        var people = await PeopleAsync(a.CompanyId, rows.Select(r => r.UserId), ct);
        return rows.GroupBy(r => r.CommentId).ToDictionary(c => c.Key, c => c.GroupBy(r => r.Emoji).Select(e => (object)new
        {
            emoji = e.Key, count = e.Count(), mine = e.Any(r => r.UserId == a.UserId),
            names = e.Select(r => people.TryGetValue(r.UserId, out var p) ? p.Name : "Removed account").ToList(),
        }).ToList());
    }

    /// <summary>Adds the caller's reaction, or takes it back.</summary>
    public async Task<object> ReactAsync(WorkActor a, long commentId, string? emoji, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var comment = await _db.WorkItemComments.AsNoTracking().FirstOrDefaultAsync(c => c.Id == commentId && c.CompanyId == a.CompanyId, ct)
                      ?? throw new WorkTrackerException(404, "Comment not found.");
        var item = await ItemAsync(a, comment.ItemId, ct);
        await NeedWriteAsync(a, "reaction", item.Id, item.ProjectId, ct);
        if (!Reactions.Contains(emoji)) throw new WorkTrackerException(400, $"Pick one of these reactions: {string.Join(" ", Reactions)}");
        var mine = await _db.WorkReactions.FirstOrDefaultAsync(r => r.CompanyId == a.CompanyId && r.CommentId == commentId && r.UserId == a.UserId && r.Emoji == emoji, ct);
        if (mine == null) _db.WorkReactions.Add(new WorkReactionDb { CompanyId = a.CompanyId, CommentId = commentId, UserId = a.UserId, Emoji = emoji! });
        else _db.WorkReactions.Remove(mine);
        await _db.SaveChangesAsync(ct);
        return new { reactions = (await ReactionsAsync(a, new() { commentId }, ct)).GetValueOrDefault(commentId) ?? new() };
    }

    // ------------------------------------------------------------------ approvals

    private static bool CanDecide(WorkActor a, WorkItemDb item) =>
        item.Type == ApprovalType && item.Status != "Done" && item.AssigneeId == a.UserId && !a.IsService && a.CanWrite;

    /// <summary>An agent can ask for an approval, never give one, by any route.</summary>
    private static void GuardApproval(WorkActor a, WorkItemDb item, string type, string status)
    {
        if (a.IsService && item.Type == ApprovalType && (type != item.Type || (status == "Done" && item.Status != "Done")))
            throw new WorkTrackerException(403, "Only a person can decide an approval.");
    }

    public async Task<object> DecideAsync(WorkActor a, long id, string? decision, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        var item = await ItemAsync(a, id, ct);
        if (item.Type != ApprovalType) throw new WorkTrackerException(400, "Only an approval can be decided.");
        if (a.IsService) await DenyAsync(a, "item.decide", "Only a person can decide an approval.", item.Id, item.ProjectId, ct);
        await NeedWriteAsync(a, "item.decide", item.Id, item.ProjectId, ct);
        if (item.AssigneeId != a.UserId) await DenyAsync(a, "item.decide", "Only the person it is assigned to can decide this approval.", item.Id, item.ProjectId, ct);
        if (item.Status == "Done") throw new WorkTrackerException(409, "This approval has already been decided.");
        var (value, status, said) = decision?.ToLowerInvariant() switch
        {
            "approve" => ("Approved", "Done", "approved it"),
            "changes" => ("Changes requested", "InProgress", "requested changes"),
            "reject" => ("Rejected", "Done", "rejected it"),
            _ => throw new WorkTrackerException(400, "Choose approve, changes or reject."),
        };
        Event(a, "decision", item.Id, item.ProjectId, "decision", newValue: value);
        if (item.Status != status) Event(a, "status", item.Id, item.ProjectId, "status", item.Status, status);
        var followers = (await FollowersAsync(a.CompanyId, new() { item }, ct))[item.Id];
        (item.Status, item.UpdatedBy, item.UpdatedAt) = (status, a.UserId, DateTime.UtcNow);
        if (status == "Done") await ClearBlockAsync(a, item, ct);
        await NotifyAsync(a, item, "decision", said, followers, ct);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(a, "workitem", item.Id, "work.item.decide", true, value, ct);
        return (await ViewsAsync(a, new() { item }, ct))[0];
    }

    private async Task<Dictionary<long, string?>> DecisionsAsync(long company, List<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new();
        var wanted = ids.Select(i => (long?)i).ToList();
        var rows = await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == company && e.Type == "decision" && wanted.Contains(e.ItemId)).ToListAsync(ct);
        return rows.GroupBy(e => e.ItemId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Id).Last().NewValue);
    }

    // ------------------------------------------------------------------ undo

    private static string? Current(WorkItemDb item, string field) => field switch
    {
        "status" => item.Status,
        "priority" => item.Priority,
        "title" => item.Title,
        "assignee" => item.AssigneeId?.ToString(CultureInfo.InvariantCulture),
        "due date" => Day(item.DueDate),
        _ => null,
    };

    private static ItemInput Restore(WorkChangeDb c) => c.Field switch
    {
        "status" => new ItemInput(Status: c.OldValue),
        "priority" => new ItemInput(Priority: c.OldValue),
        "title" => new ItemInput(Title: c.OldValue),
        "assignee" => new ItemInput(AssigneeId: long.TryParse(c.OldValue, out var who) ? who : 0),
        "due date" => new ItemInput(DueDate: c.OldValue ?? ""),
        _ => throw new WorkTrackerException(400, "That change can't be undone."),
    };

    /// <summary>Reverses the caller's own changes (a bulk edit names several): all of it, or (if anything moved on since) none of it.</summary>
    public async Task<object> UndoAsync(WorkActor a, List<string>? batches, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        await NeedWriteAsync(a, "undo", null, null, ct);
        var wanted = (batches ?? new()).Take(100).ToList();
        var changes = await _db.WorkChanges.Where(c => c.CompanyId == a.CompanyId && c.ActorId == a.UserId && wanted.Contains(c.Batch) && c.UndoneAt == null)
            .OrderByDescending(c => c.Id).Take(500).ToListAsync(ct);
        if (changes.Count == 0) throw new WorkTrackerException(404, "There is nothing to undo.");
        return await ReverseAsync(a, changes, ct);
    }

    /// <summary>Reverses one change from the item's history, whoever made it (an agent or a rule included).</summary>
    public async Task<object> UndoChangeAsync(WorkActor a, long changeId, CancellationToken ct = default)
    {
        await NeedReadAsync(a, ct);
        await NeedWriteAsync(a, "undo", null, null, ct);
        var change = await _db.WorkChanges.FirstOrDefaultAsync(c => c.Id == changeId && c.CompanyId == a.CompanyId, ct)
                     ?? throw new WorkTrackerException(404, "That change wasn't found.");
        if (change.UndoneAt != null) throw new WorkTrackerException(409, "That change was already undone.");
        return await ReverseAsync(a, new() { change }, ct);
    }

    private async Task<object> ReverseAsync(WorkActor a, List<WorkChangeDb> changes, CancellationToken ct)
    {
        // every change is checked before any is reversed
        var expected = new Dictionary<(long, string), string?>();
        foreach (var c in changes) // newest first
        {
            var item = await ItemAsync(a, c.ItemId, ct);
            await NeedChangeAsync(a, item, "item.undo", ct);
            var now = expected.TryGetValue((c.ItemId, c.Field), out var earlier) ? earlier : Current(item, c.Field);
            if (now != c.NewValue)
            {
                var last = await _db.WorkItemEvents.AsNoTracking().Where(e => e.CompanyId == a.CompanyId && e.ItemId == c.ItemId && e.Field == c.Field)
                    .OrderByDescending(e => e.Id).Select(e => (long?)e.ActorId).FirstOrDefaultAsync(ct);
                var who = last is long id && (await PeopleAsync(a.CompanyId, new[] { id }, ct)).TryGetValue(id, out var p) ? p.Name : "Someone";
                var key = await _db.WorkProjects.AsNoTracking().Where(p => p.Id == item.ProjectId).Select(p => p.Key).FirstOrDefaultAsync(ct);
                throw new WorkTrackerException(409, $"{who} changed the {c.Field} of {key}-{item.Number} since, so nothing was undone.");
            }
            expected[(c.ItemId, c.Field)] = c.OldValue;
        }
        var views = new Dictionary<long, object>();
        foreach (var c in changes)
        {
            c.UndoneAt = DateTime.UtcNow;
            views[c.ItemId] = await UpdateAsync(a, c.ItemId, Restore(c), ct);
        }
        await _db.SaveChangesAsync(ct);
        return new { undone = changes.Count, items = views.Values.ToList() };
    }

    /// <summary>History lines made by an agent or a rule that this caller may still undo: event id to change id.</summary>
    private async Task<Dictionary<long, long>> UndoableEventsAsync(WorkActor a, WorkItemDb item, List<WorkItemEventDb> events, CancellationToken ct)
    {
        if (!a.CanWrite || (a.IsService && item.CreatedBy != a.UserId && item.AssigneeId != a.UserId)) return new();
        var byOthers = events.Where(e => e.ActorKind != "person").Select(e => e.Id).ToList();
        return await _db.WorkChanges.AsNoTracking().Where(c => c.CompanyId == a.CompanyId && c.ItemId == item.Id && c.UndoneAt == null && byOthers.Contains(c.EventId))
            .ToDictionaryAsync(c => c.EventId, c => c.Id, ct);
    }
}
