using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>
/// Discussion on wiki pages: passage and page comments with replies, reactions, resolve / reopen, edit and delete your
/// own; following a page; in-app notifications (mention, reply, page updated). Reading the page's space is the one gate
/// for everything here (readers may comment); mentions and notifications only ever reach people who can read the space.
/// A mention is read from the text on the server, never taken from the client.
/// </summary>
public sealed class WikiComments
{
    private readonly AppDbContext _db;
    private readonly WikiService _wiki;
    private readonly Microsoft.Extensions.Logging.ILogger<WikiComments>? _log;
    public WikiComments(AppDbContext db, WikiService wiki, Microsoft.Extensions.Logging.ILogger<WikiComments>? log = null) { _db = db; _wiki = wiki; _log = log; }

    public sealed class PersonDto { public long Id { get; set; } public string Name { get; set; } = ""; public string Email { get; set; } = ""; }
    public sealed class ReactionDto { public string Emoji { get; set; } = ""; public int Count { get; set; } public bool Mine { get; set; } }
    public sealed class CommentDto
    {
        public Guid Id { get; set; }
        public PersonDto Author { get; set; } = new();
        public string Text { get; set; } = "";
        public DateTime CreatedDate { get; set; }
        public DateTime? EditedAt { get; set; }
        public bool Mine { get; set; }
        public bool CanDelete { get; set; }
        public List<PersonDto> Mentions { get; set; } = new();
        public List<ReactionDto> Reactions { get; set; } = new();
    }
    public sealed class ThreadDto
    {
        public Guid Id { get; set; }
        public string? Quote { get; set; }
        public string? Prefix { get; set; }
        public string? Suffix { get; set; }
        public int? Offset { get; set; }
        /// <summary>The quoted passage is no longer on the page. The thread stays open.</summary>
        public bool AnchorLost { get; set; }
        public bool Resolved { get; set; }
        public PersonDto? ResolvedBy { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public bool ForYou { get; set; }
        public List<CommentDto> Comments { get; set; } = new();
    }
    public sealed class ListResult { public List<ThreadDto> Threads { get; set; } = new(); public bool Following { get; set; } }
    public sealed class CreateInput
    {
        public string Text { get; set; } = "";
        public Guid? ParentId { get; set; }
        public List<long>? Mentions { get; set; }
        public string? Quote { get; set; }
        public string? Prefix { get; set; }
        public string? Suffix { get; set; }
        /// <summary>Start of the passage in the whitespace-free page text.</summary>
        public int? Offset { get; set; }
    }

    private static string Squash(string? s) => Regex.Replace(s ?? "", @"\s+", "");
    private static List<long> Ids(string? s) =>
        string.IsNullOrWhiteSpace(s) ? new() : s.Split(',').Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToList();
    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];

    // ---------------- comments ----------------

    public async Task<ListResult> ListAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (page, _, rank) = await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        var rows = await _db.WikiComments.AsNoTracking().Where(c => c.PageId == pageId && c.CompanyId == companyId && c.DeletedAt == null).OrderBy(c => c.CreatedDate).ToListAsync(ct);
        var ids = rows.Select(r => r.AuthorId).Concat(rows.Where(r => r.ResolvedBy != null).Select(r => r.ResolvedBy!.Value)).Concat(rows.SelectMany(r => Ids(r.Mentions))).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new PersonDto { Id = u.Id, Name = u.Name, Email = u.Email }, ct);
        PersonDto P(long id) => people.GetValueOrDefault(id) ?? new PersonDto { Id = id, Name = "Former member" };
        var rowIds = rows.Select(r => r.Id).ToList();
        var reacts = await _db.WikiCommentReactions.AsNoTracking().Where(r => rowIds.Contains(r.CommentId)).ToListAsync(ct);
        var pageText = Squash(page.ContentText);
        bool canAny = WikiService.IsOwnerRank(rank) || page.OwnerUserId == userId;
        CommentDto C(WikiCommentDb r) => new()
        {
            Id = r.Id, Author = P(r.AuthorId), Text = r.Text, CreatedDate = r.CreatedDate, EditedAt = r.EditedAt, Mine = r.AuthorId == userId,
            CanDelete = r.AuthorId == userId || canAny, Mentions = Ids(r.Mentions).Select(P).ToList(),
            Reactions = reacts.Where(x => x.CommentId == r.Id).GroupBy(x => x.Emoji).OrderBy(g => g.Min(x => x.Id))
                .Select(g => new ReactionDto { Emoji = g.Key, Count = g.Count(), Mine = g.Any(x => x.UserId == userId) }).ToList(),
        };
        var threads = new List<ThreadDto>();
        foreach (var t in rows.Where(r => r.ParentId == null))
        {
            var all = new[] { t }.Concat(rows.Where(r => r.ParentId == t.Id)).ToList();
            threads.Add(new ThreadDto
            {
                Id = t.Id, Quote = t.Quote, Prefix = t.Prefix, Suffix = t.Suffix, Offset = t.Offset, Resolved = t.Resolved, ResolvedAt = t.ResolvedAt,
                ResolvedBy = t.ResolvedBy == null ? null : P(t.ResolvedBy.Value),
                // the passage was edited away: the thread stays, it is only labelled
                AnchorLost = !string.IsNullOrEmpty(t.Quote) && !pageText.Contains(Squash(t.Quote), StringComparison.Ordinal),
                ForYou = all.Any(r => Ids(r.Mentions).Contains(userId)), Comments = all.Select(C).ToList(),
            });
        }
        return new ListResult { Threads = threads, Following = await IsFollowingAsync(page, userId, ct) };
    }

    /// <summary>The people named as @Name in the text who exist in the company (longer names first). A name shared by two people needs the client's ids to tell them apart.</summary>
    private async Task<List<(long Id, string Name)>> MentionedAsync(long companyId, string text, List<long> hinted, CancellationToken ct)
    {
        var found = new List<(long, string)>();
        if (!text.Contains('@')) return found;
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Kind != "service" && u.Status == "active")
            .Select(u => new { u.Id, u.Name }).ToListAsync(ct);
        foreach (var g in users.GroupBy(u => u.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0).OrderByDescending(g => g.Key.Length))
        {
            var pattern = "@" + Regex.Escape(g.Key) + @"(?![\p{L}\p{N}])";
            if (!Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase)) continue;
            text = Regex.Replace(text, pattern, " ", RegexOptions.IgnoreCase);
            var pick = g.Count() == 1 ? g.ToList() : g.Where(u => hinted.Contains(u.Id)).ToList();
            found.AddRange(pick.Select(u => (u.Id, g.Key)));
        }
        return found.DistinctBy(f => f.Item1).ToList();
    }

    public async Task<ListResult> CreateAsync(long companyId, long userId, bool admin, long pageId, CreateInput input, CancellationToken ct)
    {
        var (page, space, _) = await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        var text = (input.Text ?? "").Trim();
        if (text.Length == 0) throw new WorkIqException(400, "Write a comment first.");
        if (text.Length > 8000) throw new WorkIqException(400, "That comment is too long.");
        WikiCommentDb? thread = null;
        if (input.ParentId != null)
            thread = await _db.WikiComments.FirstOrDefaultAsync(c => c.Id == input.ParentId && c.PageId == pageId && c.ParentId == null && c.DeletedAt == null, ct)
                     ?? throw new WorkIqException(404, "That comment was deleted.");

        // a mention of someone who can't read the space is refused: nobody is promised a notification they can never get
        var mentioned = (await MentionedAsync(companyId, text, input.Mentions ?? new(), ct)).Where(m => m.Id != userId).Take(20).ToList();
        var blocked = new List<string>();
        foreach (var m in mentioned) if (!await _wiki.CanReadSpaceAsync(space, m.Id, ct)) blocked.Add(m.Name);
        if (blocked.Count > 0)
            throw new WorkIqException(400, $"{string.Join(", ", blocked)} can't read this space, so they can't be mentioned. Add them to the space first.");

        var quote = thread == null ? input.Quote?.Trim() : null;
        var row = new WikiCommentDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, PageId = pageId, ParentId = thread?.Id, AuthorId = userId, Text = text,
            Mentions = mentioned.Count > 0 ? string.Join(',', mentioned.Select(m => m.Id)) : null,
            Quote = string.IsNullOrEmpty(quote) ? null : Cut(quote, 600),
            Prefix = thread == null && !string.IsNullOrEmpty(quote) ? Cut(input.Prefix ?? "", 80) : null,
            Suffix = thread == null && !string.IsNullOrEmpty(quote) ? Cut(input.Suffix ?? "", 80) : null,
            Offset = thread == null && !string.IsNullOrEmpty(quote) && input.Offset is >= 0 ? input.Offset : null,
        };
        _db.WikiComments.Add(row);
        var threadId = thread?.Id ?? row.Id;

        // commenting follows the page (unless the person chose to stop); being mentioned starts it again
        await SetFollowAsync(companyId, pageId, userId, true, onlyIfNoChoice: true, ct);
        foreach (var m in mentioned) await SetFollowAsync(companyId, pageId, m.Id, true, onlyIfNoChoice: false, ct);

        var excerpt = Cut(text, 160) + (text.Length > 160 ? "…" : "");
        var notified = new HashSet<long> { userId };
        foreach (var m in mentioned) if (notified.Add(m.Id)) await NotifyAsync(companyId, space, userId, pageId, threadId, "mention", $"mentioned you: {excerpt}", m.Id, ct);
        if (thread != null)
        {
            var people = await _db.WikiComments.AsNoTracking().Where(c => (c.Id == thread.Id || c.ParentId == thread.Id) && c.DeletedAt == null).Select(c => c.AuthorId).Distinct().ToListAsync(ct);
            var following = await FollowersAsync(page, ct);
            foreach (var p in people.Where(following.Contains)) if (notified.Add(p)) await NotifyAsync(companyId, space, userId, pageId, threadId, "reply", $"replied: {excerpt}", p, ct);
        }
        await _db.SaveChangesAsync(ct);
        return await ListAsync(companyId, userId, admin, pageId, ct);
    }

    public async Task EditAsync(long companyId, long userId, bool admin, long pageId, Guid commentId, string text, CancellationToken ct)
    {
        await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        var c = await _db.WikiComments.FirstOrDefaultAsync(x => x.Id == commentId && x.PageId == pageId && x.DeletedAt == null, ct) ?? throw new WorkIqException(404, "That comment was deleted.");
        if (c.AuthorId != userId) throw new WorkIqException(403, "You can only edit your own comments.");
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new WorkIqException(400, "Write a comment first.");
        c.Text = Cut(text, 8000);
        c.EditedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(long companyId, long userId, bool admin, long pageId, Guid commentId, CancellationToken ct)
    {
        var (page, _, rank) = await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        var c = await _db.WikiComments.FirstOrDefaultAsync(x => x.Id == commentId && x.PageId == pageId && x.DeletedAt == null, ct) ?? throw new WorkIqException(404, "That comment was deleted.");
        if (c.AuthorId != userId && !WikiService.IsOwnerRank(rank) && page.OwnerUserId != userId) throw new WorkIqException(403, "You can only delete your own comments.");
        var now = DateTime.UtcNow;
        c.DeletedAt = now; c.DeletedBy = userId;
        if (c.ParentId == null)   // a thread goes with its replies
            foreach (var reply in await _db.WikiComments.Where(x => x.ParentId == c.Id && x.DeletedAt == null).ToListAsync(ct)) { reply.DeletedAt = now; reply.DeletedBy = userId; }
        await _db.SaveChangesAsync(ct);
    }

    public async Task ResolveAsync(long companyId, long userId, bool admin, long pageId, Guid threadId, bool resolved, CancellationToken ct)
    {
        await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        var t = await _db.WikiComments.FirstOrDefaultAsync(x => x.Id == threadId && x.PageId == pageId && x.ParentId == null && x.DeletedAt == null, ct) ?? throw new WorkIqException(404, "That comment was deleted.");
        t.Resolved = resolved;
        t.ResolvedBy = resolved ? userId : null;
        t.ResolvedAt = resolved ? DateTime.UtcNow : null;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Adds the reaction, or takes it back when the person already gave it.</summary>
    public async Task ReactAsync(long companyId, long userId, bool admin, long pageId, Guid commentId, string emoji, CancellationToken ct)
    {
        await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        emoji = (emoji ?? "").Trim();
        if (emoji.Length == 0 || emoji.Length > 16) throw new WorkIqException(400, "Pick an emoji.");
        if (!await _db.WikiComments.AnyAsync(x => x.Id == commentId && x.PageId == pageId && x.DeletedAt == null, ct)) throw new WorkIqException(404, "That comment was deleted.");
        var mine = await _db.WikiCommentReactions.FirstOrDefaultAsync(r => r.CommentId == commentId && r.UserId == userId && r.Emoji == emoji, ct);
        if (mine != null) _db.WikiCommentReactions.Remove(mine);
        else _db.WikiCommentReactions.Add(new WikiCommentReactionDb { CompanyId = companyId, CommentId = commentId, UserId = userId, Emoji = emoji });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The @ picker: only people who can read the page's space.</summary>
    public async Task<List<PersonDto>> MentionableAsync(long companyId, long userId, bool admin, long pageId, string? q, CancellationToken ct)
    {
        var (_, space, _) = await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        return (await _wiki.ReadersAsync(space, q, ct)).Select(p => new PersonDto { Id = p.Id, Name = p.Name, Email = p.Email }).ToList();
    }

    // ---------------- following ----------------

    private async Task<bool> IsFollowingAsync(WikiPageDb page, long userId, CancellationToken ct)
    {
        var row = await _db.WikiFollows.AsNoTracking().FirstOrDefaultAsync(f => f.PageId == page.Id && f.UserId == userId, ct);
        return row?.Following ?? (page.OwnerUserId == userId || page.CreatedBy == userId);
    }

    /// <summary>People following the page: those who chose to (or commented / were mentioned), plus its owner and creator unless they stopped.</summary>
    private async Task<HashSet<long>> FollowersAsync(WikiPageDb page, CancellationToken ct)
    {
        var rows = await _db.WikiFollows.AsNoTracking().Where(f => f.PageId == page.Id).ToListAsync(ct);
        var set = rows.Where(r => r.Following).Select(r => r.UserId).ToHashSet();
        foreach (var u in new[] { page.OwnerUserId, page.CreatedBy }) if (rows.All(r => r.UserId != u)) set.Add(u);
        return set;
    }

    private async Task SetFollowAsync(long companyId, long pageId, long userId, bool following, bool onlyIfNoChoice, CancellationToken ct)
    {
        var row = _db.WikiFollows.Local.FirstOrDefault(f => f.PageId == pageId && f.UserId == userId)
                  ?? await _db.WikiFollows.FirstOrDefaultAsync(f => f.PageId == pageId && f.UserId == userId, ct);
        if (row != null) { if (!onlyIfNoChoice) row.Following = following; }
        else _db.WikiFollows.Add(new WikiFollowDb { CompanyId = companyId, PageId = pageId, UserId = userId, Following = following });
    }

    public async Task<object> FollowAsync(long companyId, long userId, bool admin, long pageId, bool following, CancellationToken ct)
    {
        await _wiki.ReadablePageAsync(companyId, userId, admin, pageId, ct);
        await SetFollowAsync(companyId, pageId, userId, following, onlyIfNoChoice: false, ct);
        await _db.SaveChangesAsync(ct);
        return new { following };
    }

    // ---------------- notifications ----------------

    /// <summary>One entry per person; a repeat while the earlier one is unread folds into it (never for the actor, never for someone who can't read the space).</summary>
    private async Task NotifyAsync(long companyId, WikiSpaceDb space, long actorId, long pageId, Guid? threadId, string kind, string text, long to, CancellationToken ct)
    {
        if (to == actorId || !await _wiki.CanReadSpaceAsync(space, to, ct)) return;
        var open = _db.WikiNotifications.Local.FirstOrDefault(n => n.UserId == to && n.PageId == pageId && n.Kind == kind && n.ThreadId == threadId && n.ReadAt == null)
                   ?? await _db.WikiNotifications.FirstOrDefaultAsync(n => n.UserId == to && n.PageId == pageId && n.Kind == kind && n.ThreadId == threadId && n.ReadAt == null, ct);
        if (open != null) { open.Count++; open.Text = Cut(text, 300); open.ActorId = actorId; open.AtUtc = DateTime.UtcNow; return; }
        _db.WikiNotifications.Add(new WikiNotificationDb { CompanyId = companyId, UserId = to, PageId = pageId, ThreadId = threadId, ActorId = actorId, Kind = kind, Text = Cut(text, 300) });
    }

    /// <summary>A suggestion event (arrived, accepted, rejected) for one person; never fails the action it follows.</summary>
    public async Task NotifySuggestionAsync(long companyId, WikiSpaceDb space, long actorId, long pageId, string kind, string text, IEnumerable<long> to, CancellationToken ct)
    {
        try
        {
            foreach (var u in to.Distinct()) await NotifyAsync(companyId, space, actorId, pageId, null, kind, text, u, ct);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _db.ChangeTracker.Clear();
            _log?.LogWarning(ex, "Could not notify about a suggestion on wiki page {PageId}", pageId);
        }
    }

    /// <summary>The people who follow the page (its owner and creator unless they stopped).</summary>
    public Task<HashSet<long>> FollowersOfAsync(WikiPageDb page, CancellationToken ct) => FollowersAsync(page, ct);

    public Task<int> VersionOfAsync(long pageId, CancellationToken ct) =>
        _db.WikiPages.AsNoTracking().Where(p => p.Id == pageId).Select(p => p.Version).FirstOrDefaultAsync(ct);

    /// <summary>After a save: when a new version was made, followers (not the saver) get one "page updated" entry.</summary>
    public async Task PageSavedAsync(long companyId, long actorId, long pageId, int versionBefore, CancellationToken ct)
    {
        // the page is already saved: a notification problem must never turn that into an error
        try { await NotifyFollowersAsync(companyId, actorId, pageId, versionBefore, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _db.ChangeTracker.Clear();
            _log?.LogWarning(ex, "Could not notify followers of wiki page {PageId}", pageId);
        }
    }

    private async Task NotifyFollowersAsync(long companyId, long actorId, long pageId, int versionBefore, CancellationToken ct)
    {
        var page = await _db.WikiPages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pageId, ct);
        if (page == null || page.Version == versionBefore) return;
        var space = await _db.WikiSpaces.AsNoTracking().FirstAsync(s => s.Id == page.SpaceId, ct);
        foreach (var f in await FollowersAsync(page, ct)) await NotifyAsync(companyId, space, actorId, pageId, null, "update", "updated the page", f, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<object> NotificationsAsync(long companyId, long userId, CancellationToken ct)
    {
        var rows = await _db.WikiNotifications.AsNoTracking().Where(n => n.CompanyId == companyId && n.UserId == userId).OrderByDescending(n => n.AtUtc).Take(100).ToListAsync(ct);
        // only pages the person can still read: losing access to a space hides what came from it
        var visible = await _wiki.VisiblePagesAsync(companyId, userId, rows.Select(r => r.PageId), ct);
        rows = rows.Where(r => visible.Contains(r.PageId)).ToList();
        var pages = await _db.WikiPages.AsNoTracking().Where(p => rows.Select(r => r.PageId).Contains(p.Id)).Select(p => new { p.Id, p.Title, SpaceName = p.Space!.Name }).ToDictionaryAsync(p => p.Id, ct);
        var actors = rows.Select(r => r.ActorId ?? 0).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => actors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return new
        {
            unread = rows.Count(r => r.ReadAt == null),
            entries = rows.Select(r => new
            {
                id = r.Id, kind = r.Kind, text = r.Text, count = r.Count, at = DateTime.SpecifyKind(r.AtUtc, DateTimeKind.Utc), read = r.ReadAt != null,
                actor = names.GetValueOrDefault(r.ActorId ?? 0, "Someone"), pageId = r.PageId, threadId = r.ThreadId,
                pageTitle = pages.GetValueOrDefault(r.PageId)?.Title ?? "", spaceName = pages.GetValueOrDefault(r.PageId)?.SpaceName ?? "",
            }).ToList(),
        };
    }

    /// <summary>Marks the caller's own entries read: one by id, or those for a page (and thread).</summary>
    public async Task MarkReadAsync(long companyId, long userId, long? id, long? pageId, Guid? threadId, CancellationToken ct)
    {
        var q = _db.WikiNotifications.Where(n => n.CompanyId == companyId && n.UserId == userId && n.ReadAt == null);
        if (id != null) q = q.Where(n => n.Id == id);
        else if (pageId != null) q = q.Where(n => n.PageId == pageId && (threadId == null || n.ThreadId == threadId));
        var now = DateTime.UtcNow;
        foreach (var n in await q.ToListAsync(ct)) n.ReadAt = now;
        await _db.SaveChangesAsync(ct);
    }
}
