using Ganss.Xss;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Wiki;

public sealed class WikiSpaceDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Icon { get; set; } = "";
    public string Color { get; set; } = "";
    public string Visibility { get; set; } = "company";
    public string Role { get; set; } = "viewer";
    public int Pages { get; set; }
    public int Members { get; set; }
}

public sealed class WikiTreeItem
{
    public long Id { get; set; }
    public long? ParentId { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Verified { get; set; }
    public bool Stale { get; set; }
}

public sealed class WikiPageDto
{
    public long Id { get; set; }
    public long SpaceId { get; set; }
    public string SpaceName { get; set; } = "";
    public long? ParentId { get; set; }
    public string Title { get; set; } = "";
    public string Type { get; set; } = "";
    public string? Category { get; set; }
    public string? Summary { get; set; }
    public string ContentHtml { get; set; } = "";
    public string Owner { get; set; } = "";
    public long OwnerUserId { get; set; }
    public bool Verified { get; set; }
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public DateTime? ReviewBy { get; set; }
    public bool Stale { get; set; }
    public int Version { get; set; }
    public DateTime UpdatedDate { get; set; }
    public string? UpdatedBy { get; set; }
    public string Role { get; set; } = "viewer";
    public List<WikiTreeItem> Breadcrumbs { get; set; } = new();
    public WikiTreeItem? Prev { get; set; }
    public WikiTreeItem? Next { get; set; }
    public List<WikiTreeItem> Children { get; set; } = new();
    public List<WikiTreeItem> Backlinks { get; set; } = new();
}

/// <summary>
/// WorkIQ Wiki: company knowledge in spaces of nested pages (structure modelled on Craft Wiki: per-space sidebar, parent
/// pages, order, page types, categories, previous/next). Spaces are company-wide (all read) or restricted (members);
/// space owners and company admins manage. Pages keep every version, can be verified by their owner, and go into
/// PulseIQ enterprise search (verified first).
/// </summary>
public sealed partial class WikiService
{
    public const int Viewer = 1, Editor = 3, Owner = 4;
    private static readonly HashSet<string> Types = new() { "overview", "guide", "reference", "troubleshooting" };
    private static readonly HtmlSanitizer Sanitizer = MakeSanitizer();
    private readonly AppDbContext _db;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WikiService> _log;

    private readonly ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService? _teams;
    public WikiService(AppDbContext db, IServiceScopeFactory scopes, ILogger<WikiService> log, ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService? teams = null)
    { _db = db; _scopes = scopes; _log = log; _teams = teams; }

    private static HtmlSanitizer MakeSanitizer()
    {
        var s = new HtmlSanitizer();
        s.AllowedAttributes.Add("data-type"); s.AllowedAttributes.Add("data-callout"); s.AllowedAttributes.Add("data-checked");
        s.AllowedAttributes.Add("colspan"); s.AllowedAttributes.Add("rowspan");
        // live data blocks keep only their source reference and display type (data-live-block, data-table, data-product, data-display, data-title)
        foreach (var a in new[] { "data-live-block", "data-table", "data-product", "data-display", "data-title" }) s.AllowedAttributes.Add(a);
        s.AllowedSchemes.Add("mailto");
        // imported pages keep the pictures that came in the zip as small inline raster images; no other data: address (svg, html) is ever kept
        s.AllowedSchemes.Add("data");
        s.FilterUrl += (_, e) =>
        {
            if (!e.OriginalUrl.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            if (e.Tag.LocalName == "img" && System.Text.RegularExpressions.Regex.IsMatch(e.OriginalUrl.Trim(), @"^data:image/(png|jpeg|jpg|gif|webp);base64,[A-Za-z0-9+/=\s]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return;
            e.SanitizedUrl = null;
        };
        return s;
    }

    private static int Rank(string? r) => r switch { "owner" => Owner, "editor" => Editor, "viewer" => Viewer, _ => 0 };
    private static string RoleName(int r) => r >= Owner ? "owner" : r >= Editor ? "editor" : r >= Viewer ? "viewer" : "";

    private readonly Dictionary<long, long> _roles = new();
    /// <summary>The person's role id (cached for this request).</summary>
    private async Task<long> RoleOfAsync(long userId, CancellationToken ct)
    {
        if (!_roles.TryGetValue(userId, out var r))
            _roles[userId] = r = await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.RoleId).FirstOrDefaultAsync(ct);
        return r;
    }

    /// <summary>A person's rank in a space: owner / company admin, their own membership, their role's (group), or company-wide read.</summary>
    private async Task<int> RankAsync(WikiSpaceDb s, long userId, bool admin, CancellationToken ct)
    {
        // a code map's space follows the map's access list only: no admin override, no company-wide read, no members
        var map = await _db.CodeMaps.AsNoTracking().FirstOrDefaultAsync(m => m.WikiSpaceId == s.Id, ct);
        if (map != null)
            return await ValuePulse.Backend.API.Services.CodeMaps.CodeMapAccess.RankAsync(_db, _teams, map, userId, ct) switch { 2 => Editor, 1 => Viewer, _ => 0 };
        if (s.OwnerUserId == userId || admin) return Owner;
        var role = await RoleOfAsync(userId, ct);
        var roles = await _db.WikiSpaceMembers.AsNoTracking()
            .Where(x => x.SpaceId == s.Id && ((x.UserId == userId && x.GroupRoleId == null) || (x.GroupRoleId != null && x.GroupRoleId == role)))
            .Select(x => x.Role).ToListAsync(ct);
        return Math.Max(roles.Select(Rank).DefaultIfEmpty(0).Max(), s.Visibility == "company" ? Viewer : 0);
    }

    public sealed record GroupDto(long Id, string Name, string? Description, int People);

    /// <summary>The company's roles, usable as groups of wiki members (with how many active people have each).</summary>
    public async Task<List<GroupDto>> GroupsAsync(long companyId, string? q, CancellationToken ct)
    {
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == "active").ToListAsync(ct);
        var counts = await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Kind != "service" && u.Status == "active")
            .GroupBy(u => u.RoleId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return roles.Where(r => string.IsNullOrWhiteSpace(q) || r.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(r => new GroupDto(r.Id, r.Name, r.Note, counts.GetValueOrDefault(r.Id))).OrderBy(r => r.Name).ToList();
    }

    private async Task<(WikiSpaceDb Space, int Rank)> SpaceAsync(long companyId, long userId, bool admin, long spaceId, int need, CancellationToken ct)
    {
        var s = await _db.WikiSpaces.FirstOrDefaultAsync(x => x.Id == spaceId && x.CompanyId == companyId && x.ArchivedAt == null, ct)
                ?? throw new WorkIqException(404, "Space not found.");
        var r = await RankAsync(s, userId, admin, ct);
        if (r == 0) throw new WorkIqException(404, "Space not found.");
        if (r < need) throw new WorkIqException(403, need >= Owner ? "Only the space's owners can do that." : "You need edit access to this space.");
        return (s, r);
    }

    private async Task<(WikiPageDb Page, WikiSpaceDb Space, int Rank)> PageAsync(long companyId, long userId, bool admin, long pageId, int need, CancellationToken ct)
    {
        var p = await _db.WikiPages.FirstOrDefaultAsync(x => x.Id == pageId && x.TrashedAt == null, ct) ?? throw new WorkIqException(404, "Page not found.");
        var (s, r) = await SpaceAsync(companyId, userId, admin, p.SpaceId, Viewer, ct);
        // edit rights come from the space only: a page's author who was made a viewer can no longer change pages
        if (r < need) throw new WorkIqException(403, "You need edit access to this page.");
        return (p, s, r);
    }

    /// <summary>The one gate for comments, follows and notifications: the person must be able to read the page's space (404 when not). Returns their rank.</summary>
    public async Task<(WikiPageDb Page, WikiSpaceDb Space, int Rank)> ReadablePageAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct) =>
        await PageAsync(companyId, userId, admin, pageId, Viewer, ct);

    /// <summary>Whether another person (not the caller) can read the space (company-wide: company people; restricted: members and role groups).</summary>
    public async Task<bool> CanReadSpaceAsync(WikiSpaceDb space, long userId, CancellationToken ct) =>
        await _db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.CompanyId == space.CompanyId && u.Status == "active", ct)
        && await RankAsync(space, userId, false, ct) > 0;

    public static bool IsOwnerRank(int rank) => rank >= Owner;

    /// <summary>People who can read the space, matching the typed name (for the @ picker).</summary>
    public async Task<List<(long Id, string Name, string Email)>> ReadersAsync(WikiSpaceDb space, string? q, CancellationToken ct)
    {
        var users = _db.Users.AsNoTracking().Where(u => u.CompanyId == space.CompanyId && u.Kind != "service" && u.Status == "active");
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLower(); users = users.Where(u => u.Name.ToLower().Contains(t) || u.Email.ToLower().Contains(t)); }
        var list = await users.OrderBy(u => u.Name).Take(60).Select(u => new { u.Id, u.Name, u.Email }).ToListAsync(ct);
        var ok = new List<(long, string, string)>();
        foreach (var u in list) { if (await RankAsync(space, u.Id, false, ct) > 0) ok.Add((u.Id, u.Name, u.Email)); if (ok.Count == 8) break; }
        return ok;
    }

    // ---------------- spaces ----------------

    public async Task<List<WikiSpaceDto>> SpacesAsync(long companyId, long userId, bool admin, CancellationToken ct)
    {
        var spaces = await _db.WikiSpaces.AsNoTracking().Where(x => x.CompanyId == companyId && x.ArchivedAt == null).OrderBy(x => x.Name).ToListAsync(ct);
        var list = new List<WikiSpaceDto>();
        foreach (var s in spaces)
        {
            var r = await RankAsync(s, userId, admin, ct);
            if (r == 0) continue;
            list.Add(new WikiSpaceDto
            {
                Id = s.Id, Name = s.Name, Description = s.Description, Icon = s.Icon, Color = s.Color, Visibility = s.Visibility, Role = RoleName(r),
                Pages = await _db.WikiPages.CountAsync(p => p.SpaceId == s.Id && p.TrashedAt == null, ct),
                Members = await _db.WikiSpaceMembers.CountAsync(m => m.SpaceId == s.Id, ct),
            });
        }
        return list;
    }

    public async Task<WikiSpaceDto> SaveSpaceAsync(long companyId, long userId, bool admin, long? id, string name, string? description, string? icon, string? color, string? visibility, CancellationToken ct)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new WorkIqException(400, "Name the space.");
        WikiSpaceDb s;
        if (id == null)
        {
            s = new WikiSpaceDb { CompanyId = companyId, OwnerUserId = userId };
            _db.WikiSpaces.Add(s);
        }
        else s = (await SpaceAsync(companyId, userId, admin, id.Value, Owner, ct)).Space;
        s.Name = name.Length > 120 ? name[..120] : name;
        s.Description = description?.Trim();
        if (!string.IsNullOrWhiteSpace(icon)) s.Icon = icon;
        if (!string.IsNullOrWhiteSpace(color) && System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$")) s.Color = color;
        if (visibility is "company" or "restricted") s.Visibility = visibility;
        s.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        if (id == null)
        {
            // every new space starts with a home page
            await CreatePageAsync(companyId, userId, admin, s.Id, null, s.Name, "overview",
                $"<h2>Welcome to {System.Net.WebUtility.HtmlEncode(s.Name)}</h2><p>{System.Net.WebUtility.HtmlEncode(s.Description ?? "What this space is for, who owns it, and where to start.")}</p>", ct);
        }
        return (await SpacesAsync(companyId, userId, admin, ct)).First(x => x.Id == s.Id);
    }

    public async Task ArchiveSpaceAsync(long companyId, long userId, bool admin, long id, CancellationToken ct)
    {
        var (s, _) = await SpaceAsync(companyId, userId, admin, id, Owner, ct);
        s.ArchivedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        foreach (var pid in await _db.WikiPages.Where(p => p.SpaceId == id).Select(p => p.Id).ToListAsync(ct)) QueueUnindex(pid);
    }

    /// <summary>A member: a person (Kind "user") or a role used as a group (Kind "group", GroupId, People = how many have it).</summary>
    public sealed record MemberDto(long UserId, string Name, string Email, string Role, string Kind = "user", long? GroupId = null, int? People = null);

    public async Task<List<MemberDto>> MembersAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct)
    {
        var (s, _) = await SpaceAsync(companyId, userId, admin, spaceId, Viewer, ct);
        var rows = await _db.WikiSpaceMembers.AsNoTracking().Where(m => m.SpaceId == spaceId).ToListAsync(ct);
        var ids = rows.Select(r => r.UserId).Append(s.OwnerUserId).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var list = new List<MemberDto>();
        if (users.TryGetValue(s.OwnerUserId, out var o)) list.Add(new MemberDto(o.Id, o.Name, o.Email, "owner"));
        var groups = rows.Any(r => r.GroupRoleId != null) ? (await GroupsAsync(companyId, null, ct)).ToDictionary(g => g.Id) : new();
        list.AddRange(rows.Where(r => r.GroupRoleId != null && groups.ContainsKey(r.GroupRoleId.Value))
            .Select(r => { var g = groups[r.GroupRoleId!.Value]; return new MemberDto(0, g.Name, g.Description ?? "", r.Role, "group", g.Id, g.People); })
            .OrderBy(m => m.Name));
        list.AddRange(rows.Where(r => r.GroupRoleId == null && r.UserId != s.OwnerUserId && users.ContainsKey(r.UserId)).Select(r => new MemberDto(r.UserId, users[r.UserId].Name, users[r.UserId].Email, r.Role)));
        return list;
    }

    public async Task<List<MemberDto>> SetMemberAsync(long companyId, long userId, bool admin, long spaceId, long personId, string? role, CancellationToken ct, long? groupRoleId = null)
    {
        var (s, _) = await SpaceAsync(companyId, userId, admin, spaceId, Owner, ct);
        WikiSpaceMemberDb? row;
        if (groupRoleId != null)
        {
            if (!await _db.Roles.AnyAsync(r => r.Id == groupRoleId && r.CompanyId == companyId, ct)) throw new WorkIqException(404, "Group not found.");
            // a group can read or edit; owning a space stays with people
            if (role == "owner") throw new WorkIqException(400, "A group can be an editor or a viewer.");
            row = await _db.WikiSpaceMembers.FirstOrDefaultAsync(m => m.SpaceId == spaceId && m.GroupRoleId == groupRoleId, ct);
            personId = 0;
        }
        else
        {
            if (personId == s.OwnerUserId) throw new WorkIqException(400, "That person owns the space.");
            if (!await _db.Users.AnyAsync(u => u.Id == personId && u.CompanyId == companyId, ct)) throw new WorkIqException(404, "Person not found.");
            row = await _db.WikiSpaceMembers.FirstOrDefaultAsync(m => m.SpaceId == spaceId && m.UserId == personId && m.GroupRoleId == null, ct);
        }
        if (string.IsNullOrWhiteSpace(role)) { if (row != null) _db.WikiSpaceMembers.Remove(row); }
        else
        {
            if (Rank(role) == 0) throw new WorkIqException(400, "Role must be owner, editor or viewer.");
            if (row == null) { row = new WikiSpaceMemberDb { SpaceId = spaceId, UserId = personId, GroupRoleId = groupRoleId }; _db.WikiSpaceMembers.Add(row); }
            row.Role = role;
        }
        await _db.SaveChangesAsync(ct);
        return await MembersAsync(companyId, userId, admin, spaceId, ct);
    }

    // ---------------- pages ----------------

    private static bool IsStale(WikiPageDb p) => p.ReviewBy != null && p.ReviewBy < DateTime.UtcNow;
    private static WikiTreeItem Item(WikiPageDb p) => new() { Id = p.Id, ParentId = p.ParentId, Order = p.Order, Title = p.Title, Type = p.Type, Verified = p.Verified, Stale = IsStale(p) };

    public async Task<List<WikiTreeItem>> TreeAsync(long companyId, long userId, bool admin, long spaceId, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Viewer, ct);
        return (await _db.WikiPages.AsNoTracking().Where(p => p.SpaceId == spaceId && p.TrashedAt == null).OrderBy(p => p.Order).ThenBy(p => p.Title).ToListAsync(ct))
            .Select(Item).ToList();
    }

    /// <summary>Depth-first reading order of the sidebar (previous / next links).</summary>
    private static List<WikiPageDb> ReadingOrder(List<WikiPageDb> all)
    {
        var byParent = all.ToLookup(p => p.ParentId);
        var order = new List<WikiPageDb>();
        void Walk(long? parent) { foreach (var p in byParent[parent].OrderBy(x => x.Order).ThenBy(x => x.Title)) { order.Add(p); Walk(p.Id); } }
        Walk(null);
        return order;
    }

    public async Task<WikiPageDto> GetPageAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, s, r) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        var all = await _db.WikiPages.AsNoTracking().Where(x => x.SpaceId == s.Id && x.TrashedAt == null).ToListAsync(ct);
        var order = ReadingOrder(all);
        var i = order.FindIndex(x => x.Id == p.Id);
        var crumbs = new List<WikiTreeItem>();
        for (var parent = p.ParentId; parent != null;)
        {
            var pp = all.FirstOrDefault(x => x.Id == parent);
            if (pp == null) break;
            crumbs.Insert(0, Item(pp)); parent = pp.ParentId;
        }
        var ids = new[] { p.OwnerUserId, p.VerifiedBy ?? 0, p.UpdatedBy ?? 0 };
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var link = $"/workiq/wiki/page/{p.Id}";
        var backlinks = await _db.WikiPages.AsNoTracking()
            .Where(x => x.TrashedAt == null && x.Id != p.Id && x.Space!.CompanyId == companyId && x.ContentHtml.Contains(link)).Take(20).ToListAsync(ct);
        var visibleBacklinks = new List<WikiTreeItem>();
        foreach (var b in backlinks)
            if (await CanViewPageAsync(companyId, userId, admin, b, ct)) visibleBacklinks.Add(Item(b));
        return new WikiPageDto
        {
            Id = p.Id, SpaceId = s.Id, SpaceName = s.Name, ParentId = p.ParentId, Title = p.Title, Type = p.Type, Category = p.Category, Summary = p.Summary,
            ContentHtml = p.ContentHtml, OwnerUserId = p.OwnerUserId, Owner = p.OwnerUserId == userId ? "me" : names.GetValueOrDefault(p.OwnerUserId, ""),
            Verified = p.Verified, VerifiedAt = p.VerifiedAt, VerifiedBy = p.VerifiedBy == null ? null : names.GetValueOrDefault(p.VerifiedBy.Value),
            ReviewBy = p.ReviewBy, Stale = IsStale(p), Version = p.Version, UpdatedDate = p.UpdatedDate,
            UpdatedBy = p.UpdatedBy == null ? null : p.UpdatedBy == userId ? "me" : names.GetValueOrDefault(p.UpdatedBy.Value),
            Role = RoleName(p.OwnerUserId == userId ? Math.Max(r, Editor) : r), Breadcrumbs = crumbs,
            Prev = i > 0 ? Item(order[i - 1]) : null, Next = i >= 0 && i < order.Count - 1 ? Item(order[i + 1]) : null,
            Children = all.Where(x => x.ParentId == p.Id).OrderBy(x => x.Order).Select(Item).ToList(),
            Backlinks = visibleBacklinks,
        };
    }

    private async Task<bool> CanViewPageAsync(long companyId, long userId, bool admin, WikiPageDb p, CancellationToken ct)
    {
        var s = await _db.WikiSpaces.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.SpaceId && x.CompanyId == companyId && x.ArchivedAt == null, ct);
        return s != null && await RankAsync(s, userId, admin, ct) > 0;
    }

    /// <summary>Which of these pages the person can read (search results are filtered by this).</summary>
    public async Task<HashSet<long>> VisiblePagesAsync(long companyId, long userId, IEnumerable<long> ids, CancellationToken ct)
    {
        var ok = new HashSet<long>();
        var list = ids.Distinct().ToList();
        var pages = await _db.WikiPages.AsNoTracking().Where(p => list.Contains(p.Id) && p.TrashedAt == null).ToListAsync(ct);
        foreach (var p in pages) if (await CanViewPageAsync(companyId, userId, false, p, ct)) ok.Add(p.Id);
        return ok;
    }

    public static string Clean(string? html) => Sanitizer.Sanitize(html ?? "");
    public static string TextOf(string html) =>
        System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(
                // keep the page's structure visible to the assistant: list items and headings stay recognisable
                System.Text.RegularExpressions.Regex.Replace(
                    System.Text.RegularExpressions.Regex.Replace(html ?? "", @"<li[^>]*>", "\n- "), @"<h([23])[^>]*>", m => "\n" + new string('#', m.Groups[1].Value[0] - '0') + " "),
                @"<(br|/p|/h\d|/li|/tr)[^>]*>", "\n"), "<[^>]+>", " "))
            .Replace("\r", "").Trim();

    public async Task<WikiPageDto> CreatePageAsync(long companyId, long userId, bool admin, long spaceId, long? parentId, string title, string? type, string? html, CancellationToken ct)
    {
        await SpaceAsync(companyId, userId, admin, spaceId, Editor, ct);
        if (parentId != null && !await _db.WikiPages.AnyAsync(p => p.Id == parentId && p.SpaceId == spaceId && p.TrashedAt == null, ct))
            throw new WorkIqException(400, "Parent page not found in this space.");
        var order = (await _db.WikiPages.Where(p => p.SpaceId == spaceId && p.ParentId == parentId).MaxAsync(p => (int?)p.Order, ct) ?? -1) + 1;
        var content = Clean(html);
        var p = new WikiPageDb
        {
            SpaceId = spaceId, ParentId = parentId, Order = order, Title = string.IsNullOrWhiteSpace(title) ? "Untitled page" : title.Trim(),
            Type = Types.Contains(type ?? "") ? type! : "guide", ContentHtml = content, ContentText = TextOf(content),
            OwnerUserId = userId, CreatedBy = userId, UpdatedBy = userId, ReviewBy = DateTime.UtcNow.AddMonths(6),
        };
        _db.WikiPages.Add(p);
        await _db.SaveChangesAsync(ct);
        _db.WikiPageVersions.Add(new WikiPageVersionDb { PageId = p.Id, Version = 1, Title = p.Title, ContentHtml = content, CreatedBy = userId, Note = "created" });
        await _db.SaveChangesAsync(ct);
        QueueIndex(p.Id);
        return await GetPageAsync(companyId, userId, admin, p.Id, ct);
    }

    /// <summary>
    /// Saves a page (any field left null stays). Content changes add a version; editing a verified page's content (by
    /// anyone, its verifier too) clears verification and marks it due for review, so a reader never sees "Verified" on
    /// text nobody has checked. The verified version stays in the history. With <paramref name="expectedVersion"/> (the
    /// version the change was made from) a page that has moved on, even while this save is under way, is 409 and unchanged.
    /// </summary>
    public async Task<WikiPageDto> SavePageAsync(long companyId, long userId, bool admin, long pageId, string? title, string? html, string? type,
        string? category, string? summary, DateTime? reviewBy, bool clearReview, CancellationToken ct, int? expectedVersion = null,
        string? versionNote = null, bool keepVerified = false)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        if (expectedVersion != null && p.Version != expectedVersion) throw new WorkIqException(409, "The page changed.");
        var changed = false;
        var versionBefore = p.Version;
        if (title != null && title.Trim() != p.Title && title.Trim().Length > 0) { p.Title = title.Trim()[..Math.Min(200, title.Trim().Length)]; changed = true; }
        if (html != null)
        {
            var c = Clean(html);
            if (c != p.ContentHtml) { p.ContentHtml = c; p.ContentText = TextOf(c); changed = true; }
        }
        if (type != null && Types.Contains(type)) p.Type = type;
        if (category != null) p.Category = category.Trim().Length == 0 ? null : category.Trim();
        if (summary != null) p.Summary = summary.Trim().Length == 0 ? null : summary.Trim();
        if (reviewBy != null) p.ReviewBy = reviewBy;
        if (clearReview) p.ReviewBy = null;
        if (changed)
        {
            p.Version++;
            _db.WikiPageVersions.Add(new WikiPageVersionDb { PageId = p.Id, Version = p.Version, Title = p.Title, ContentHtml = p.ContentHtml, CreatedBy = userId, Note = versionNote ?? "saved" });
            if (p.Verified && !keepVerified) VerificationResetOnEdit(p);
        }
        p.UpdatedBy = userId; p.UpdatedDate = DateTime.UtcNow;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (expectedVersion != null)
        {
            _db.ChangeTracker.Clear();
            if (await _db.WikiPages.AsNoTracking().Where(x => x.Id == pageId).Select(x => x.Version).FirstAsync(ct) == expectedVersion) throw;
            throw new WorkIqException(409, "The page changed.");
        }
        QueueIndex(p.Id);
        // every save path (editor, restore, agents, code maps) ends here: followers hear about a new version once; it can never fail the save
        if (p.Version != versionBefore) await new WikiComments(_db, this).PageSavedAsync(companyId, userId, p.Id, versionBefore, ct);
        return await GetPageAsync(companyId, userId, admin, p.Id, ct);
    }

    /// <summary>A content edit of a verified page: no longer verified, and due for review now ("Due for review").</summary>
    public static void VerificationResetOnEdit(WikiPageDb p)
    {
        p.Verified = false; p.VerifiedBy = null; p.VerifiedAt = null;
        p.ReviewBy = DateTime.UtcNow.AddSeconds(-1);
    }

    /// <summary>Verify (or un-verify) a page: the page's owner or the space's owners. Verifying also sets the next review in 6 months.</summary>
    public async Task<WikiPageDto> VerifyAsync(long companyId, long userId, bool admin, long pageId, bool on, CancellationToken ct)
    {
        var (p, _, r) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        if (p.OwnerUserId != userId && r < Owner) throw new WorkIqException(403, "Only the page's owner or the space's owners can verify it.");
        p.Verified = on; p.VerifiedBy = on ? userId : null; p.VerifiedAt = on ? DateTime.UtcNow : null;
        if (on) p.ReviewBy = DateTime.UtcNow.AddMonths(6);
        await _db.SaveChangesAsync(ct);
        QueueIndex(p.Id);
        return await GetPageAsync(companyId, userId, admin, p.Id, ct);
    }

    /// <summary>Moves a page under another parent (or the top) at a position; siblings renumber.</summary>
    public async Task<List<WikiTreeItem>> MoveAsync(long companyId, long userId, bool admin, long pageId, long? parentId, int position, CancellationToken ct)
    {
        var (p, s, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        for (var x = parentId; x != null;)
        {
            if (x == p.Id) throw new WorkIqException(400, "A page can't move under itself.");
            x = (await _db.WikiPages.AsNoTracking().FirstOrDefaultAsync(q => q.Id == x && q.SpaceId == s.Id, ct) ?? throw new WorkIqException(400, "Parent page not found.")).ParentId;
        }
        var siblings = await _db.WikiPages.Where(q => q.SpaceId == s.Id && q.ParentId == parentId && q.Id != p.Id && q.TrashedAt == null).OrderBy(q => q.Order).ToListAsync(ct);
        siblings.Insert(Math.Clamp(position, 0, siblings.Count), p);
        for (var i = 0; i < siblings.Count; i++) siblings[i].Order = i;
        p.ParentId = parentId;
        await _db.SaveChangesAsync(ct);
        return await TreeAsync(companyId, userId, admin, s.Id, ct);
    }

    /// <summary>Deletes a page and the pages under it (editors). Their search entries go too.</summary>
    public async Task DeletePageAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, s, _) = await PageAsync(companyId, userId, admin, pageId, Editor, ct);
        var all = await _db.WikiPages.Where(x => x.SpaceId == s.Id && x.TrashedAt == null).ToListAsync(ct);
        var gone = new List<WikiPageDb> { p };
        for (var i = 0; i < gone.Count; i++) gone.AddRange(all.Where(x => x.ParentId == gone[i].Id));
        foreach (var g in gone) { g.TrashedAt = DateTime.UtcNow; QueueUnindex(g.Id); }
        await _db.SaveChangesAsync(ct);
        // nobody can edit a deleted page: its drafts and "is editing" rows go too
        var goneIds = gone.Select(g => g.Id).ToList();
        _db.WikiPageDrafts.RemoveRange(await _db.WikiPageDrafts.Where(x => goneIds.Contains(x.PageId)).ToListAsync(ct));
        _db.WikiPageEditors.RemoveRange(await _db.WikiPageEditors.Where(x => goneIds.Contains(x.PageId)).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    public sealed record VersionDto(int Version, string Title, DateTime CreatedDate, string By, string? Note, bool Current);

    public async Task<List<VersionDto>> VersionsAsync(long companyId, long userId, bool admin, long pageId, CancellationToken ct)
    {
        var (p, _, _) = await PageAsync(companyId, userId, admin, pageId, Viewer, ct);
        var rows = await _db.WikiPageVersions.AsNoTracking().Where(v => v.PageId == p.Id).OrderByDescending(v => v.Version).ToListAsync(ct);
        var ids = rows.Where(r => r.CreatedBy != null).Select(r => r.CreatedBy!.Value).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var lines = await SuggestionLinesAsync(p.Id, ct);
        return rows.Select(r => new VersionDto(r.Version, r.Title, r.CreatedDate, r.CreatedBy == userId ? "me" : names.GetValueOrDefault(r.CreatedBy ?? 0, ""),
            r.Note == "suggestion" && lines.TryGetValue(r.Version, out var line) ? line : r.Note, r.Version == p.Version)).ToList();
    }

    public async Task<WikiPageDto> RestoreAsync(long companyId, long userId, bool admin, long pageId, int version, CancellationToken ct)
    {
        var v = await _db.WikiPageVersions.AsNoTracking().FirstOrDefaultAsync(x => x.PageId == pageId && x.Version == version, ct) ?? throw new WorkIqException(404, "Version not found.");
        return await SavePageAsync(companyId, userId, admin, pageId, v.Title, v.ContentHtml, null, null, null, null, false, ct);
    }

    // ---------------- search index ----------------

    private void QueueIndex(long pageId) => _ = Task.Run(async () =>
    {
        await Task.Delay(800);
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var qdrant = scope.ServiceProvider.GetRequiredService<QdrantVectorService>();
            var embed = scope.ServiceProvider.GetRequiredService<AzureOpenAIEmbeddingService>();
            await qdrant.DeleteByPayloadAsync(WorkIqIndexer.Collection, "wiki_page_id", pageId.ToString());
            var p = await db.WikiPages.AsNoTracking().Include(x => x.Space).FirstOrDefaultAsync(x => x.Id == pageId);
            if (p == null || p.TrashedAt != null || p.Space == null || p.Space.ArchivedAt != null) return;
            var owner = await db.Users.AsNoTracking().Where(u => u.Id == p.OwnerUserId).Select(u => u.Name).FirstOrDefaultAsync() ?? "";
            var chunks = WorkIqIndexer.Chunk($"{p.Title}\n{p.Summary}\n{p.ContentText}");
            var docs = new List<UniversalSearchDocument>();
            for (var i = 0; i < chunks.Count; i++)
            {
                var v = await embed.GetEmbeddingAsync($"Wiki page: {p.Title} ({p.Space.Name})\n{chunks[i]}");
                docs.Add(new UniversalSearchDocument
                {
                    Id = $"WikiPage/{p.Id}/{i}", Type = "Wiki", SubType = "WorkIQ", Name = p.Title,
                    Description = chunks[i].Length > 280 ? chunks[i][..280] + "…" : chunks[i], Route = $"/workiq/wiki/page/{p.Id}",
                    DenseVector = v.ToArray(), SparseVector = qdrant.GenerateSparseVector($"{p.Title} {chunks[i]}"),
                    TenantId = p.Space.CompanyId, Owner = owner, PopularityScore = p.Verified ? 2.0 : 1.0,
                    CertificationLevel = p.Verified ? "Verified" : "None",
                    AdditionalPayload = new Dictionary<string, object>
                    {
                        { "wiki_page_id", p.Id.ToString() }, { "wiki_space", p.Space.Name }, { "chunk", i }, { "text", chunks[i] },
                        { "verified", p.Verified }, { "page_type", p.Type },
                    },
                });
            }
            if (docs.Count > 0) await qdrant.UpsertUniversalDocumentsAsync(WorkIqIndexer.Collection, docs);
        }
        catch (Exception ex) { _log.LogWarning(ex, "wiki index failed for page {Page}", pageId); }
    });

    private void QueueUnindex(long pageId) => _ = Task.Run(async () =>
    {
        try
        {
            using var scope = _scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<QdrantVectorService>().DeleteByPayloadAsync(WorkIqIndexer.Collection, "wiki_page_id", pageId.ToString());
        }
        catch (Exception ex) { _log.LogWarning(ex, "wiki unindex failed for page {Page}", pageId); }
    });
}
