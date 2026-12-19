using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Wiki;

public sealed record WikiDraftDto(int BaseVersion, string Title, string Html, string? Settings, DateTime UpdatedDate, int PageVersion);
public sealed record WikiEditorDto(long UserId, string Name);
public sealed record WikiConflictDto(string Id, string BaseHtml, string MineHtml, string TheirsHtml);
/// <summary>Status: "published" (the page now holds the draft), "merged" (it held a newer version and the two were merged) or "conflicts" (nothing published yet).</summary>
public sealed record WikiPublishResult(string Status, WikiPageDto? Page, List<WikiConflictDto>? Conflicts, int PageVersion);

/// <summary>Private autosaved drafts, who is editing, and publishing with a block merge (see <see cref="WikiMerge"/>).</summary>
public sealed partial class WikiService
{
    /// <summary>An editor who has not been seen for this long is no longer listed.</summary>
    public static readonly TimeSpan EditorExpiry = TimeSpan.FromSeconds(30);
    private const int MaxDraftChars = 2_000_000;

    /// <summary>The caller's own draft of the page, if any (never anyone else's).</summary>
    public async Task<WikiDraftDto?> GetDraftAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var d = await _db.WikiPageDrafts.AsNoTracking().FirstOrDefaultAsync(x => x.PageId == p.Id && x.UserId == userId, ct);
        return d == null ? null : new WikiDraftDto(d.BaseVersion, d.Title, d.ContentHtml, d.SettingsJson, d.UpdatedDate, p.Version);
    }

    /// <summary>Creates or updates the caller's draft. <paramref name="baseVersion"/> counts only when the draft is new.</summary>
    public async Task<WikiDraftDto> SaveDraftAsync(long companyId, long userId, bool admin, long pageId, string? title, string? html, string? settings, int? baseVersion, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        if ((html?.Length ?? 0) > MaxDraftChars || (settings?.Length ?? 0) > 4000) throw new WorkIqException(413, "The draft is too large.");
        var d = await _db.WikiPageDrafts.FirstOrDefaultAsync(x => x.PageId == p.Id && x.UserId == userId, ct);
        if (d == null)
        {
            d = new WikiPageDraftDb { PageId = p.Id, UserId = userId, BaseVersion = Math.Clamp(baseVersion ?? p.Version, 1, p.Version) };
            _db.WikiPageDrafts.Add(d);
        }
        var t = (title ?? "").Trim();
        d.Title = (t.Length == 0 ? p.Title : t)[..Math.Min(200, (t.Length == 0 ? p.Title : t).Length)];
        d.ContentHtml = Clean(html);
        d.SettingsJson = string.IsNullOrWhiteSpace(settings) ? null : settings;
        d.UpdatedDate = DateTime.UtcNow;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // two autosaves of the same person raced to create the row: the second one updates it
            _db.ChangeTracker.Clear();
            var again = await _db.WikiPageDrafts.FirstOrDefaultAsync(x => x.PageId == p.Id && x.UserId == userId, ct) ?? throw new WorkIqException(409, "Try again.");
            again.Title = d.Title; again.ContentHtml = d.ContentHtml; again.SettingsJson = d.SettingsJson; again.UpdatedDate = d.UpdatedDate;
            await _db.SaveChangesAsync(ct);
            d = again;
        }
        return new WikiDraftDto(d.BaseVersion, d.Title, d.ContentHtml, d.SettingsJson, d.UpdatedDate, p.Version);
    }

    /// <summary>Throws away the caller's own draft and presence only; the page and other people's drafts stay.</summary>
    public async Task DiscardDraftAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        await DropDraftAsync(p.Id, userId, ct);
    }

    private async Task DropDraftAsync(long pageId, long userId, CancellationToken ct)
    {
        _db.WikiPageDrafts.RemoveRange(await _db.WikiPageDrafts.Where(x => x.PageId == pageId && x.UserId == userId).ToListAsync(ct));
        _db.WikiPageEditors.RemoveRange(await _db.WikiPageEditors.Where(x => x.PageId == pageId && x.UserId == userId).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The caller is in the editor: refresh their presence and list the others who are (seen within 30 seconds). Editors only.</summary>
    public async Task<List<WikiEditorDto>> HeartbeatAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var now = DateTime.UtcNow;
        var me = await _db.WikiPageEditors.FirstOrDefaultAsync(x => x.PageId == p.Id && x.UserId == userId, ct);
        if (me == null) _db.WikiPageEditors.Add(new WikiPageEditorDb { PageId = p.Id, UserId = userId, LastSeen = now });
        else me.LastSeen = now;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); } // a parallel beat of the same person created the row
        // rows nobody refreshed for a while are housekeeping
        var stale = now.AddMinutes(-10);
        var old = await _db.WikiPageEditors.Where(x => x.PageId == p.Id && x.LastSeen < stale).ToListAsync(ct);
        if (old.Count > 0) { _db.WikiPageEditors.RemoveRange(old); try { await _db.SaveChangesAsync(ct); } catch (DbUpdateException) { _db.ChangeTracker.Clear(); } }
        return await EditorsAsync(p.Id, userId, ct);
    }

    /// <summary>The caller closed the editor (cancel, publish): they stop being listed at once.</summary>
    public async Task LeaveAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        _db.WikiPageEditors.RemoveRange(await _db.WikiPageEditors.Where(x => x.PageId == p.Id && x.UserId == userId).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    private async Task<List<WikiEditorDto>> EditorsAsync(long pageId, long exceptUserId, CancellationToken ct)
    {
        var since = DateTime.UtcNow - EditorExpiry;
        var ids = await _db.WikiPageEditors.AsNoTracking().Where(x => x.PageId == pageId && x.UserId != exceptUserId && x.LastSeen >= since).Select(x => x.UserId).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return ids.Select(i => new WikiEditorDto(i, names.GetValueOrDefault(i, ""))).OrderBy(e => e.Name).ToList();
    }

    /// <summary>
    /// Publishes the caller's draft. On the version it started from, it is a plain save. On a newer page the two are
    /// merged by block: no overlap is published as merged; overlaps need <paramref name="resolutions"/> (conflict id to
    /// "mine", "theirs" or "both") for every conflict, otherwise nothing is published and the conflicts are returned.
    /// </summary>
    public async Task<WikiPublishResult> PublishDraftAsync(long companyId, long userId, bool admin, long pageId, IReadOnlyDictionary<string, string>? resolutions, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var d = await _db.WikiPageDrafts.AsNoTracking().FirstOrDefaultAsync(x => x.PageId == p.Id && x.UserId == userId, ct) ?? throw new WorkIqException(404, "There is no draft to publish.");
        var title = d.Title; var html = d.ContentHtml; var merged = false;
        if (d.BaseVersion != p.Version)
        {
            var bas = await _db.WikiPageVersions.AsNoTracking().FirstOrDefaultAsync(v => v.PageId == p.Id && v.Version == d.BaseVersion, ct);
            var result = WikiMerge.Merge(Clean(bas?.ContentHtml), d.ContentHtml, p.ContentHtml);
            string? done = result.Html;
            if (result.HasConflicts)
            {
                done = WikiMerge.Resolve(result, resolutions);
                if (done == null)
                    return new WikiPublishResult("conflicts", null, result.Conflicts.Select(c => new WikiConflictDto(c.Id, c.BaseHtml, c.MineHtml, c.TheirsHtml)).ToList(), p.Version);
            }
            html = done!; merged = true;
            // the title: mine when I changed it, otherwise whatever the page has now
            title = d.Title != (bas?.Title ?? d.Title) ? d.Title : p.Title;
        }
        var s = ParseSettings(d.SettingsJson);
        var page = await SavePageAsync(companyId, userId, admin, pageId, title, html, s.Type, s.Category, s.Summary, s.ReviewBy, s.ClearReview, ct, expectedVersion: p.Version);
        await DropDraftAsync(p.Id, userId, ct);
        return new WikiPublishResult(merged ? "merged" : "published", page, null, page.Version);
    }

    private sealed record Settings(string? Type, string? Category, string? Summary, DateTime? ReviewBy, bool ClearReview);
    private static Settings ParseSettings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(null, null, null, null, false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var review = S("reviewBy");
            return new(S("type"), S("category"), S("summary"),
                DateTime.TryParse(review, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null,
                r.TryGetProperty("clearReview", out var c) && c.ValueKind == JsonValueKind.True);
        }
        catch (JsonException) { return new(null, null, null, null, false); }
    }
}
