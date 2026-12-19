using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Wiki;

public sealed record WikiHomeItem(long Id, string Title, string Type, bool Verified, bool Stale, DateTime UpdatedDate, DateTime? ReviewBy);
public sealed class WikiHomeDto
{
    public long SpaceId { get; set; }
    public string SpaceName { get; set; } = "";
    public string Role { get; set; } = "viewer";
    public bool CanPin { get; set; }
    public List<WikiHomeItem> Pinned { get; set; } = new();
    public List<WikiHomeItem> Recent { get; set; } = new();
    public List<WikiHomeItem> Due { get; set; } = new();
    public List<WikiHomeItem> Drafts { get; set; } = new();
}
public sealed record WikiSearchHit(long Id, string Title, string Type, string SnippetHtml);
public sealed record WikiTemplateDto(long Id, string Name, string? Description, string Html, DateTime CreatedDate);
public sealed record AudienceGroup(string Group, int People);
public sealed class MovePreviewDto
{
    public string Action { get; set; } = "move";
    public int Pages { get; set; }
    public long SourceSpaceId { get; set; }
    public string SourceSpace { get; set; } = "";
    public long TargetSpaceId { get; set; }
    public string TargetSpace { get; set; } = "";
    public bool SameSpace { get; set; }
    public bool AudienceChanges { get; set; }
    public List<AudienceGroup> Gain { get; set; } = new();
    public List<AudienceGroup> Lose { get; set; } = new();
    public int DataBlockPages { get; set; }
    public int LinkedFrom { get; set; }
}
public sealed record MoveResultDto(int Pages, long SpaceId, string SpaceName, long PageId, List<WikiTreeItem> Tree);
public sealed record CopyResultDto(int Pages, long SpaceId, string SpaceName, long PageId, List<(long Id, string Html)> Created, List<WikiTreeItem> Tree);

/// <summary>Space home, pins, own templates, search in a space, and moving or copying pages between spaces (see docs/features/wiki-organisation-*.md).</summary>
public sealed partial class WikiService
{
    public const int MaxPins = 10, MaxCopyPages = 200, MaxTemplates = 50;

    private static WikiHomeItem HomeItem(WikiPageDb p) => new(p.Id, p.Title, p.Type, p.Verified, IsStale(p), p.UpdatedDate, p.ReviewBy);

    // ---------------- space home ----------------

    public async Task<WikiHomeDto> HomeAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct)
    {
        var (s, r) = await SpaceAsync(companyId, userId, admin, spaceId, Viewer, ct);
        var pages = _db.WikiPages.AsNoTracking().Where(p => p.SpaceId == s.Id && p.TrashedAt == null);
        var pins = await _db.WikiPagePins.AsNoTracking().Where(x => x.SpaceId == s.Id).OrderBy(x => x.Order).ThenBy(x => x.Id).Select(x => x.PageId).ToListAsync(ct);
        var pinned = pins.Count == 0 ? new List<WikiPageDb>() : await pages.Where(p => pins.Contains(p.Id)).ToListAsync(ct);
        var soon = DateTime.UtcNow.AddDays(14);
        var draftPages = await (from d in _db.WikiPageDrafts.AsNoTracking()
                                join p in pages on d.PageId equals p.Id
                                where d.UserId == userId
                                orderby d.UpdatedDate descending
                                select p).Take(10).ToListAsync(ct);
        return new WikiHomeDto
        {
            SpaceId = s.Id, SpaceName = s.Name, Role = RoleName(r), CanPin = r >= Editor,
            Pinned = pins.Select(id => pinned.FirstOrDefault(p => p.Id == id)).Where(p => p != null).Select(p => HomeItem(p!)).ToList(),
            Recent = (await pages.OrderByDescending(p => p.UpdatedDate).Take(10).ToListAsync(ct)).Select(HomeItem).ToList(),
            Due = (await pages.Where(p => p.ReviewBy != null && p.ReviewBy <= soon).OrderBy(p => p.ReviewBy).Take(10).ToListAsync(ct)).Select(HomeItem).ToList(),
            Drafts = draftPages.Select(HomeItem).ToList(),
        };
    }

    /// <summary>Pins or unpins a page on its space's home (owners and editors; at most 10 pins).</summary>
    public async Task<WikiHomeDto> PinAsync(long companyId, long userId, bool admin, long pageId, bool on, CancellationToken ct)
    {
        var (p, s, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var row = await _db.WikiPagePins.FirstOrDefaultAsync(x => x.SpaceId == s.Id && x.PageId == p.Id, ct);
        if (on && row == null)
        {
            var count = await _db.WikiPagePins.CountAsync(x => x.SpaceId == s.Id, ct);
            if (count >= MaxPins) throw new WorkIqException(400, $"A space can pin at most {MaxPins} pages. Unpin one first.");
            _db.WikiPagePins.Add(new WikiPagePinDb { SpaceId = s.Id, PageId = p.Id, Order = count, PinnedBy = userId });
        }
        else if (!on && row != null) _db.WikiPagePins.Remove(row);
        await _db.SaveChangesAsync(ct);
        return await HomeAsync(companyId, userId, admin, s.Id, ct);
    }

    // ---------------- search in one space ----------------

    public async Task<List<WikiSearchHit>> SearchInSpaceAsync(long companyId, long userId, bool admin, long spaceId, string? q, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Viewer, ct);
        var term = (q ?? "").Trim();
        if (term.Length < 2) return new();
        if (term.Length > 100) term = term[..100];
        var lower = term.ToLower();
        var pages = await _db.WikiPages.AsNoTracking()
            .Where(p => p.SpaceId == spaceId && p.TrashedAt == null && (p.Title.ToLower().Contains(lower) || p.ContentText.ToLower().Contains(lower)))
            .OrderByDescending(p => p.UpdatedDate).Take(20).ToListAsync(ct);
        return pages.Select(p => new WikiSearchHit(p.Id, p.Title, p.Type, Snippet(p.ContentText.Length > 0 ? p.ContentText : p.Title, term))).ToList();
    }

    /// <summary>A short excerpt around the first match with every match in &lt;mark&gt;; all the text is escaped, so page HTML never runs.</summary>
    public static string Snippet(string text, string term)
    {
        text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        var at = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        var start = Math.Max(0, (at < 0 ? 0 : at) - 60);
        var end = Math.Min(text.Length, start + 200);
        var part = text[start..end];
        var sb = new System.Text.StringBuilder(start > 0 ? "…" : "");
        var rx = new Regex(Regex.Escape(term), RegexOptions.IgnoreCase);
        var last = 0;
        foreach (Match m in rx.Matches(part))
        {
            sb.Append(System.Net.WebUtility.HtmlEncode(part[last..m.Index])).Append("<mark>").Append(System.Net.WebUtility.HtmlEncode(m.Value)).Append("</mark>");
            last = m.Index + m.Length;
        }
        sb.Append(System.Net.WebUtility.HtmlEncode(part[last..]));
        if (end < text.Length) sb.Append('…');
        return sb.ToString();
    }

    // ---------------- templates ----------------

    /// <summary>The template html: structure and text as saved, without attachments (embedded pictures); data blocks keep their settings only (a block never stores results).</summary>
    public static string TemplateHtml(string html) =>
        Regex.Replace(html ?? "", @"<img\b[^>]*\bsrc\s*=\s*""data:[^""]*""[^>]*>", "", RegexOptions.IgnoreCase);

    public async Task<List<WikiTemplateDto>> TemplatesAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Viewer, ct);
        return (await _db.WikiSpaceTemplates.AsNoTracking().Where(t => t.SpaceId == spaceId).OrderBy(t => t.Name).ToListAsync(ct))
            .Select(t => new WikiTemplateDto(t.Id, t.Name, t.Description, t.Html, t.CreatedDate)).ToList();
    }

    public async Task<WikiTemplateDto> SaveTemplateAsync(long companyId, long userId, bool admin, long pageId, string? name, string? description, CancellationToken ct)
    {
        var (p, s, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        if (await _db.WikiSpaceTemplates.CountAsync(t => t.SpaceId == s.Id, ct) >= MaxTemplates) throw new WorkIqException(400, $"A space can keep {MaxTemplates} templates. Delete one first.");
        var n = string.IsNullOrWhiteSpace(name) ? p.Title : name.Trim();
        var t = new WikiSpaceTemplateDb
        {
            SpaceId = s.Id, Name = n[..Math.Min(120, n.Length)], CreatedBy = userId, Html = TemplateHtml(p.ContentHtml),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim()[..Math.Min(300, description.Trim().Length)],
        };
        _db.WikiSpaceTemplates.Add(t);
        await _db.SaveChangesAsync(ct);
        return new WikiTemplateDto(t.Id, t.Name, t.Description, t.Html, t.CreatedDate);
    }

    public async Task DeleteTemplateAsync(long companyId, long userId, bool admin, long spaceId, long templateId, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Owner, ct);
        var t = await _db.WikiSpaceTemplates.FirstOrDefaultAsync(x => x.Id == templateId && x.SpaceId == spaceId, ct) ?? throw new WorkIqException(404, "Template not found.");
        _db.WikiSpaceTemplates.Remove(t);
        await _db.SaveChangesAsync(ct);
    }

    // ---------------- move and copy ----------------

    private sealed record Plan(WikiPageDb Page, WikiSpaceDb Source, WikiSpaceDb Target, List<WikiPageDb> Subtree, List<WikiPageDb> SourceAll);

    private static List<WikiPageDb> SubtreeOf(WikiPageDb root, List<WikiPageDb> all)
    {
        var list = new List<WikiPageDb> { root };
        for (var i = 0; i < list.Count; i++) list.AddRange(all.Where(x => x.ParentId == list[i].Id).OrderBy(x => x.Order).ThenBy(x => x.Title));
        return list;
    }

    /// <summary>Both rights are checked first (edit on the page's space and on the target space), then the target parent.</summary>
    private async Task<Plan> PlanAsync(long companyId, long userId, bool admin, long pageId, long targetSpaceId, long? parentId, bool withChildren, CancellationToken ct)
    {
        var (p, src, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var (tgt, _) = await SpaceAsync(companyId, userId, admin, targetSpaceId, Editor, ct);
        if (src.Id != tgt.Id && await _db.CodeMaps.AsNoTracking().AnyAsync(m => m.WikiSpaceId == src.Id || m.WikiSpaceId == tgt.Id, ct))
            throw new WorkIqException(400, "Pages of a code map's space can't be moved or copied to another space.");
        var all = await _db.WikiPages.AsNoTracking().Where(x => x.SpaceId == src.Id && x.TrashedAt == null).ToListAsync(ct);
        var subtree = withChildren ? SubtreeOf(p, all) : new List<WikiPageDb> { p };
        if (parentId != null)
        {
            if (parentId == p.Id) throw new WorkIqException(400, "A page can't move under itself.");
            if (src.Id == tgt.Id && SubtreeOf(p, all).Any(x => x.Id == parentId)) throw new WorkIqException(400, "A page can't move under itself or one of its own pages.");
            if (!await _db.WikiPages.AnyAsync(x => x.Id == parentId && x.SpaceId == tgt.Id && x.TrashedAt == null, ct)) throw new WorkIqException(400, "Parent page not found in the target space.");
        }
        return new Plan(p, src, tgt, subtree, all);
    }

    /// <summary>userId → the person's role name (their group) for everyone in the company who can read the space.</summary>
    private async Task<Dictionary<long, string>> AudienceAsync(WikiSpaceDb space, CancellationToken ct)
    {
        var users = await _db.Users.AsNoTracking().Where(u => u.CompanyId == space.CompanyId && u.Kind != "service" && u.Status == "active").Select(u => new { u.Id, u.RoleId }).ToListAsync(ct);
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == space.CompanyId).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var result = new Dictionary<long, string>();
        foreach (var u in users)
            if (await RankAsync(space, u.Id, false, ct) > 0) result[u.Id] = roles.GetValueOrDefault(u.RoleId, "Everyone else");
        return result;
    }

    private static List<AudienceGroup> Groups(Dictionary<long, string> from, Dictionary<long, string> except) =>
        from.Where(x => !except.ContainsKey(x.Key)).GroupBy(x => x.Value).Select(g => new AudienceGroup(g.Key, g.Count())).OrderBy(g => g.Group).ToList();

    public async Task<MovePreviewDto> PreviewAsync(long companyId, long userId, bool admin, long pageId, long targetSpaceId, long? parentId, bool copy, bool withChildren, CancellationToken ct)
    {
        var plan = await PlanAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, !copy || withChildren, ct);
        var pv = new MovePreviewDto
        {
            Action = copy ? "copy" : "move", Pages = plan.Subtree.Count, SourceSpaceId = plan.Source.Id, SourceSpace = plan.Source.Name,
            TargetSpaceId = plan.Target.Id, TargetSpace = plan.Target.Name, SameSpace = plan.Source.Id == plan.Target.Id,
        };
        if (!pv.SameSpace)
        {
            var before = await AudienceAsync(plan.Source, ct);
            var after = await AudienceAsync(plan.Target, ct);
            // gain: can read the pages in the target but not where they are now; lose: can read them now but not in the target
            // (for a copy the original stays, so "lose" means "will not see the copy")
            pv.Gain = Groups(after, before);
            pv.Lose = Groups(before, after);
            pv.AudienceChanges = pv.Gain.Count > 0 || pv.Lose.Count > 0;
        }
        pv.DataBlockPages = plan.Subtree.Count(x => x.ContentHtml.Contains("data-live-block"));
        var ids = plan.Subtree.Select(x => x.Id).ToHashSet();
        var links = plan.Subtree.Select(x => $"/workiq/wiki/page/{x.Id}").ToList();
        var linking = await _db.WikiPages.AsNoTracking().Where(x => x.TrashedAt == null && !ids.Contains(x.Id) && x.Space!.CompanyId == companyId && x.ContentHtml.Contains("/workiq/wiki/page/"))
            .Select(x => x.ContentHtml).Take(2000).ToListAsync(ct);
        pv.LinkedFrom = linking.Count(h => links.Any(l => h.Contains(l + "\"") || h.Contains(l + "?") || h.Contains(l + "#") || h.Contains(l + "'")));
        return pv;
    }

    private async Task<MovePreviewDto> NeedConfirmAsync(long companyId, long userId, bool admin, long pageId, long targetSpaceId, long? parentId, bool copy, bool withChildren, bool confirm, CancellationToken ct)
    {
        var pv = await PreviewAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, copy, withChildren, ct);
        if (pv.AudienceChanges && !confirm) throw new WorkIqException(409, $"Who can read these pages changes: {Describe(pv)}. Confirm to go on.");
        return pv;
    }

    private static string Describe(MovePreviewDto pv) =>
        $"{pv.Gain.Sum(g => g.People)} people gain access and {pv.Lose.Sum(g => g.People)} lose it";

    /// <summary>Moves a page (with all pages below it) into another space, or under another page of the same one. Everything but the place stays: id, versions, comments, verification, followers, links.</summary>
    public async Task<MoveResultDto> MoveToSpaceAsync(long companyId, long userId, bool admin, long pageId, long targetSpaceId, long? parentId, bool confirm, CancellationToken ct)
    {
        var pv = await NeedConfirmAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, false, true, confirm, ct);
        var plan = await PlanAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, true, ct);
        if (pv.SameSpace)
        {
            var sibs = await _db.WikiPages.CountAsync(x => x.SpaceId == plan.Target.Id && x.ParentId == parentId && x.TrashedAt == null && x.Id != pageId, ct);
            var tree = await MoveAsync(companyId, userId, admin, pageId, parentId, sibs, ct);
            return new MoveResultDto(plan.Subtree.Count, plan.Target.Id, plan.Target.Name, pageId, tree);
        }
        var ids = plan.Subtree.Select(x => x.Id).ToList();
        var pages = await _db.WikiPages.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var order = (await _db.WikiPages.Where(x => x.SpaceId == plan.Target.Id && x.ParentId == parentId).MaxAsync(x => (int?)x.Order, ct) ?? -1) + 1;
        foreach (var pg in pages) pg.SpaceId = plan.Target.Id;
        var root = pages.First(x => x.Id == pageId);
        root.ParentId = parentId; root.Order = order;
        _db.WikiPagePins.RemoveRange(await _db.WikiPagePins.Where(x => x.SpaceId == plan.Source.Id && ids.Contains(x.PageId)).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);   // one save: all pages move together or none does
        foreach (var id in ids) QueueIndex(id);
        return new MoveResultDto(ids.Count, plan.Target.Id, plan.Target.Name, pageId, await TreeAsync(companyId, userId, admin, plan.Target.Id, ct));
    }

    /// <summary>A clean copy: new ids, the caller as owner, version 1, not verified, without comments, followers or history.</summary>
    public async Task<CopyResultDto> CopyToSpaceAsync(long companyId, long userId, bool admin, long pageId, long targetSpaceId, long? parentId, bool withChildren, bool confirm, CancellationToken ct)
    {
        await NeedConfirmAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, true, withChildren, confirm, ct);
        var plan = await PlanAsync(companyId, userId, admin, pageId, targetSpaceId, parentId, withChildren, ct);
        if (plan.Subtree.Count > MaxCopyPages) throw new WorkIqException(413, $"That is {plan.Subtree.Count} pages; a copy is limited to {MaxCopyPages}. Copy a smaller section.");
        var titleTaken = await _db.WikiPages.AnyAsync(x => x.SpaceId == plan.Target.Id && x.TrashedAt == null && x.Title == plan.Page.Title, ct);
        var map = new Dictionary<long, WikiPageDb>();
        var created = new List<(long, string)>();
        foreach (var src in plan.Subtree)
        {
            var isRoot = src.Id == plan.Page.Id;
            var pid = isRoot ? parentId : map[src.ParentId!.Value].Id;
            var title = isRoot && titleTaken ? (src.Title.Length > 190 ? src.Title[..190] : src.Title) + " (copy)" : src.Title;
            var order = isRoot ? (await _db.WikiPages.Where(x => x.SpaceId == plan.Target.Id && x.ParentId == parentId).MaxAsync(x => (int?)x.Order, ct) ?? -1) + 1 : src.Order;
            var copy = new WikiPageDb
            {
                SpaceId = plan.Target.Id, ParentId = pid, Order = order, Title = title, Type = src.Type, Category = src.Category, Summary = src.Summary,
                ContentHtml = src.ContentHtml, ContentText = src.ContentText, OwnerUserId = userId, CreatedBy = userId, UpdatedBy = userId,
                ReviewBy = DateTime.UtcNow.AddMonths(6), Version = 1,
            };
            _db.WikiPages.Add(copy);
            await _db.SaveChangesAsync(ct);
            _db.WikiPageVersions.Add(new WikiPageVersionDb { PageId = copy.Id, Version = 1, Title = copy.Title, ContentHtml = copy.ContentHtml, CreatedBy = userId, Note = "copied" });
            await _db.SaveChangesAsync(ct);
            map[src.Id] = copy;
            created.Add((copy.Id, copy.ContentHtml));
            QueueIndex(copy.Id);
        }
        return new CopyResultDto(created.Count, plan.Target.Id, plan.Target.Name, map[plan.Page.Id].Id, created, await TreeAsync(companyId, userId, admin, plan.Target.Id, ct));
    }
}
