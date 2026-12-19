using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Import;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Wiki;

public sealed partial class WikiService
{
    /// <summary>The caller's rank in a space (Editor can import; 404 when the space is not theirs to see, 403 below Editor).</summary>
    public async Task RequireImportAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct) =>
        await SpaceAsync(companyId, userId, admin, spaceId, Editor, ct);

    /// <summary>
    /// Creates the planned pages in the space, parents before children, after the pages already at the top. Imported pages
    /// have the space's own access (nothing is granted). <paramref name="onCreated"/> runs after each page is saved, so the
    /// run record always lists what exists. Links between imported pages are rewritten to the new pages once all ids exist.
    /// </summary>
    public async Task ImportPagesAsync(long companyId, long userId, bool admin, long spaceId, WikiPlan plan, Func<long, Task> onCreated, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Editor, ct);
        var top = (await _db.WikiPages.Where(p => p.SpaceId == spaceId && p.ParentId == null && p.TrashedAt == null).MaxAsync(p => (int?)p.Order, ct) ?? -1) + 1;
        var ids = new Dictionary<int, long>();
        foreach (var pg in plan.Pages)
        {
            ct.ThrowIfCancellationRequested();
            var row = new WikiPageDb
            {
                SpaceId = spaceId, ParentId = pg.ParentIndex == null ? null : ids[pg.ParentIndex.Value], Order = pg.ParentIndex == null ? top + pg.Order : pg.Order,
                Title = string.IsNullOrWhiteSpace(pg.Title) ? "Untitled page" : pg.Title.Trim()[..Math.Min(200, pg.Title.Trim().Length)], Type = "guide",
                OwnerUserId = userId, CreatedBy = userId, UpdatedBy = userId, ReviewBy = DateTime.UtcNow.AddMonths(6),
            };
            _db.WikiPages.Add(row);
            await _db.SaveChangesAsync(ct);
            ids[pg.Index] = row.Id;
            await onCreated(row.Id);
        }
        var link = new Regex(@"#vpimp-(\d+)", RegexOptions.Compiled);
        var n = 0;
        foreach (var pg in plan.Pages)
        {
            var row = await _db.WikiPages.FirstAsync(p => p.Id == ids[pg.Index], ct);
            var html = Clean(link.Replace(pg.Html, m => int.TryParse(m.Groups[1].Value, out var i) && ids.TryGetValue(i, out var id) ? $"/workiq/wiki/page/{id}" : m.Value));
            row.ContentHtml = html; row.ContentText = TextOf(html);
            _db.WikiPageVersions.Add(new WikiPageVersionDb { PageId = row.Id, Version = 1, Title = row.Title, ContentHtml = html, CreatedBy = userId, Note = "imported" });
            if (++n % 25 == 0) await _db.SaveChangesAsync(ct);
        }
        await _db.SaveChangesAsync(ct);
        foreach (var id in ids.Values) QueueIndex(id);
    }

    /// <summary>
    /// Moves the pages an import created to the trash. Pages added by hand under them move up to the nearest page that stays.
    /// The person who ran the import needs edit rights; anyone else needs to own the space.
    /// </summary>
    public async Task<int> TrashImportedAsync(long companyId, long userId, bool admin, long spaceId, HashSet<long> ids, bool starter, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, starter ? Editor : Owner, ct);
        var all = await _db.WikiPages.Where(p => p.SpaceId == spaceId && p.TrashedAt == null).ToListAsync(ct);
        var byId = all.ToDictionary(p => p.Id);
        foreach (var p in all.Where(p => !ids.Contains(p.Id) && p.ParentId != null && ids.Contains(p.ParentId.Value)))
        {
            var up = p.ParentId;
            while (up != null && ids.Contains(up.Value)) up = byId.TryGetValue(up.Value, out var q) ? q.ParentId : null;
            p.ParentId = up;
        }
        var now = DateTime.UtcNow;
        var gone = all.Where(p => ids.Contains(p.Id)).ToList();
        foreach (var g in gone) { g.TrashedAt = now; QueueUnindex(g.Id); }
        await _db.SaveChangesAsync(ct);
        var goneIds = gone.Select(g => g.Id).ToList();
        _db.WikiPageDrafts.RemoveRange(await _db.WikiPageDrafts.Where(x => goneIds.Contains(x.PageId)).ToListAsync(ct));
        _db.WikiPageEditors.RemoveRange(await _db.WikiPageEditors.Where(x => goneIds.Contains(x.PageId)).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        return gone.Count;
    }
}
