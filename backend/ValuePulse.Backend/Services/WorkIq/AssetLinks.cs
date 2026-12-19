using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed record UsageItem(string Kind, string Id, string Name, string Route, string How, string? Via, string? Owner, DateTime? Updated);
/// <summary>Counts what <see cref="AssetLinksService.UsageAsync"/> left out because the viewer can't open it (never names it).</summary>
public sealed class UsageHidden { public int Count; }
public sealed record SourceItem(string Kind, string Id, string Name, string Route, string How)
{
    /// <summary>Tables: the platform key and label (databricks / Databricks, bigquery / Google BigQuery, …) and its logo.</summary>
    public string? Platform { get; init; }
    public string? PlatformLabel { get; init; }
    public string? PlatformImage { get; init; }
    /// <summary>Tables: the full name in the source (catalog.schema.table, project.dataset.table, DB.SCHEMA.TABLE).</summary>
    public string? Path { get; init; }
}

/// <summary>
/// "Built on this": what was made from a data product, asset or table — WorkIQ files, wiki pages and PulseBI boards —
/// and, for a file, what it was built from. Every list only holds items the viewer can open (nothing else, not even a count).
/// </summary>
public sealed class AssetLinksService
{
    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    private readonly WikiService _wiki;
    private readonly IResourceAccessEvaluator _access;
    private readonly ArangoGraphService _graph;
    private readonly ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard _tables;
    public AssetLinksService(AppDbContext db, WorkIqService files, WikiService wiki, IResourceAccessEvaluator access, ArangoGraphService graph,
        ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard tables)
    { _db = db; _files = files; _wiki = wiki; _access = access; _graph = graph; _tables = tables; }

    /// <summary>Records that a file (or page) was built from these products (upsert; the latest "how" wins).</summary>
    public async Task RecordAsync(long companyId, long userId, string targetKind, string targetId, IEnumerable<(string Kind, string Id)> sources, string how, CancellationToken ct)
    {
        foreach (var (kind, id) in sources.Distinct())
        {
            var row = await _db.AssetLinks.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.SourceKind == kind && x.SourceId == id && x.TargetKind == targetKind && x.TargetId == targetId, ct);
            if (row == null) _db.AssetLinks.Add(new AssetLinkDb { CompanyId = companyId, SourceKind = kind, SourceId = id, TargetKind = targetKind, TargetId = targetId, How = how, CreatedBy = userId });
            else { row.How = how; row.UpdatedDate = DateTime.UtcNow; }
        }
        await _db.SaveChangesAsync(ct);
    }

    private static readonly Regex ProductLink = new(@"/products/(\d+)", RegexOptions.Compiled);
    private static readonly Regex TableLink = new(@"/repository/([A-Za-z0-9_\-%.]+)", RegexOptions.Compiled);

    /// <summary>A wiki page's links to products and tables become its "linked" sources (replaced on every save).</summary>
    public async Task SyncWikiLinksAsync(long companyId, long userId, long pageId, string? html, CancellationToken ct)
    {
        var id = pageId.ToString();
        var found = ProductLink.Matches(html ?? "").Select(m => ("product", m.Groups[1].Value))
            .Concat(TableLink.Matches(html ?? "").Select(m => ("table", Uri.UnescapeDataString(m.Groups[1].Value)))).Distinct().ToList();
        var existing = await _db.AssetLinks.Where(x => x.CompanyId == companyId && x.TargetKind == "wiki_page" && x.TargetId == id && x.How == "linked").ToListAsync(ct);
        _db.AssetLinks.RemoveRange(existing.Where(e => !found.Contains((e.SourceKind, e.SourceId))));
        await _db.SaveChangesAsync(ct);
        var add = found.Where(f => !existing.Any(e => e.SourceKind == f.Item1 && e.SourceId == f.Item2)).ToList();
        if (add.Count > 0) await RecordAsync(companyId, userId, "wiki_page", id, add, "linked", ct);
    }

    public async Task ForgetTargetAsync(long companyId, string targetKind, string targetId, CancellationToken ct)
    {
        await _db.AssetLinks.Where(x => x.CompanyId == companyId && x.TargetKind == targetKind && x.TargetId == targetId).ExecuteDeleteAsync(ct);
    }

    internal static long SourceProductId(SourceRecord s)
    {
        var from = s.From ?? (s.TryGetValue("from", out var f) ? f?.ToString() : null);
        if (!string.Equals(from, "product", StringComparison.OrdinalIgnoreCase) || !s.TryGetValue("entity", out var e) || e == null) return 0;
        var text = e is System.Text.Json.JsonElement je
            ? (je.ValueKind == System.Text.Json.JsonValueKind.Object && je.TryGetProperty("id", out var idEl) ? idEl.ToString() : je.ToString())
            : e is IDictionary<string, object> d && d.TryGetValue("id", out var idObj) ? idObj?.ToString() : e.ToString();
        return long.TryParse(text, out var id) ? id : 0;
    }

    /// <summary>
    /// What was built on a product (or, for a table, on the table and on products built on it), limited to what the viewer
    /// can open: WorkIQ files and wiki pages (with WorkIQ access) and PulseBI boards.
    /// </summary>
    public async Task<List<UsageItem>> UsageAsync(long companyId, long userId, ClaimsPrincipal user, string kind, string id, CancellationToken ct, UsageHidden? hidden = null)
    {
        // the sources to look for: the product itself (and a 360's assets / an asset's 360s), or a table and its products
        var products = new Dictionary<long, string>();
        var direct = new List<(string Kind, string Id, string? Via)>();
        if (kind == "product" && long.TryParse(id, out var pid))
        {
            var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid && x.CompanyId == companyId, ct);
            if (p == null) return new();
            products[p.Id] = p.Name;
            direct.Add(("product", id, null));
        }
        else if (kind == "table")
        {
            direct.Add(("table", id, null));
            foreach (var p in await _db.Products.AsNoTracking().Where(x => x.CompanyId == companyId && x.RepositoryId == id).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
            {
                products[p.Id] = p.Name;
                direct.Add(("product", p.Id.ToString(), p.Name));
            }
        }
        else return new();

        var keys = direct.Select(d => d.Kind + ":" + d.Id).ToList();
        // views and tables saved back to the source from Explorer's grid (Sigma-style write-back)
        var tableIds = direct.Where(d => d.Kind == "table").Select(d => d.Id).ToList();
        var saved = await _db.WriteBacks.AsNoTracking().Where(w => w.CompanyId == companyId && tableIds.Contains(w.SourceRepositoryId) && w.Kind != "plan")
            .OrderByDescending(w => w.CreatedDate).ToListAsync(ct);
        // saves (and DecisionIQ plans, left out above) recorded as lineage already appear as real lineage nodes; the rest once per target
        if (saved.Count > 0)
        {
            HashSet<string> inLineage;
            try
            {
                var ids = saved.Select(w => "writeback-" + w.Id).ToList();
                inLineage = (await _graph.QueryAsync<string>($"FOR d IN {ValuePulse.Backend.API.Services.Data.PublishedLineageService.Collection} FILTER d.companyId == @co AND d.producerId IN @ids RETURN d.producerId",
                    new Dictionary<string, object> { { "co", companyId }, { "ids", ids } })).ToHashSet();
            }
            catch { inLineage = new(); }
            saved = saved.Where(w => !inLineage.Contains("writeback-" + w.Id)).GroupBy(w => w.Target.ToLowerInvariant()).Select(g => g.First()).ToList();
        }
        var links = await _db.AssetLinks.AsNoTracking().Where(x => x.CompanyId == companyId && keys.Contains(x.SourceKind + ":" + x.SourceId)).ToListAsync(ct);
        var via = direct.ToDictionary(d => d.Kind + ":" + d.Id, d => d.Via);
        var savedItems = saved.Select(w => new UsageItem("saved_" + w.Kind, w.Id.ToString(), w.Target, "", "saved as " + w.Kind, via.GetValueOrDefault("table:" + w.SourceRepositoryId), null, w.CreatedDate)).ToList();
        // tables saved from workbooks built on this (sheet → database): source → workbook → table
        var fileKeys = links.Where(l => l.TargetKind == "workiq_file").Select(l => "workiq_file:" + l.TargetId).Distinct().ToList();
        if (fileKeys.Count > 0)
            savedItems.AddRange((await _db.WriteBacks.AsNoTracking().Where(w => w.CompanyId == companyId && fileKeys.Contains(w.SourceRepositoryId)).ToListAsync(ct))
                .Select(w => new UsageItem("saved_table", w.Id.ToString(), w.Target, "", "saved from a workbook", null, null, w.CreatedDate)));
        var items = new List<UsageItem>(savedItems);

        // WorkIQ files and wiki pages: only with WorkIQ access, and only those the viewer can open
        if (JwtScopeClaims.HasScope(user, "workiq", "workiqAccess"))
        {
            var fileIds = links.Where(l => l.TargetKind == "workiq_file").Select(l => Guid.TryParse(l.TargetId, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
            var openable = fileIds.Count > 0 ? await _files.VisibleAsync(companyId, userId, fileIds, ct) : new HashSet<Guid>();
            var files = await _db.WorkIqFiles.AsNoTracking().Where(f => openable.Contains(f.Id)).ToListAsync(ct);
            var pageIds = links.Where(l => l.TargetKind == "wiki_page").Select(l => long.TryParse(l.TargetId, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
            var readable = pageIds.Count > 0 ? await _wiki.VisiblePagesAsync(companyId, userId, pageIds, ct) : new HashSet<long>();
            var pages = await _db.WikiPages.AsNoTracking().Where(p => readable.Contains(p.Id)).ToListAsync(ct);
            if (hidden != null)
                hidden.Count += links.Where(l => l.TargetKind == "workiq_file").Select(l => l.TargetId).Distinct().Count(t => files.All(f => f.Id.ToString() != t))
                    + links.Where(l => l.TargetKind == "wiki_page").Select(l => l.TargetId).Distinct().Count(t => pages.All(p => p.Id.ToString() != t));
            var owners = await _db.Users.AsNoTracking().Where(u => files.Select(f => f.OwnerUserId).Concat(pages.Select(p => p.OwnerUserId)).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
            foreach (var l in links)
            {
                if (l.TargetKind == "workiq_file" && files.FirstOrDefault(f => f.Id.ToString() == l.TargetId) is { } f)
                    items.Add(new UsageItem(f.Kind, l.TargetId, f.Name, $"/workiq/file/{f.Id}", l.How, via[l.SourceKind + ":" + l.SourceId], owners.GetValueOrDefault(f.OwnerUserId), f.UpdatedDate));
                else if (l.TargetKind == "wiki_page" && pages.FirstOrDefault(p => p.Id.ToString() == l.TargetId) is { } pg)
                    items.Add(new UsageItem("wiki", l.TargetId, pg.Title, $"/workiq/wiki/page/{pg.Id}", l.How, via[l.SourceKind + ":" + l.SourceId], owners.GetValueOrDefault(pg.OwnerUserId), pg.UpdatedDate));
            }
        }

        // PulseBI boards whose sources include these products, that the viewer can open
        if (products.Count > 0)
        {
            var boards = (await _graph.GetBoardsAsync(companyId)).Where(b => b.Key != null)
                .Select(b => (Board: b, Products: (b.Sources ?? new()).Select(SourceProductId).Where(products.ContainsKey).Distinct().ToList()))
                .Where(x => x.Products.Count > 0).ToList();
            if (boards.Count > 0)
            {
                var allowed = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.BiBoard, boards.Select(b => b.Board.Key!).ToList(), new[] { "biBoardDetailsRead" }, user, ct);
                // a board saved with only its owner's id still shows the owner's name
                var ownerIds = boards.Select(x => x.Board.Owner).Where(o => o != null && string.IsNullOrWhiteSpace(o.Name) && long.TryParse(o.Id, out _)).Select(o => long.Parse(o!.Id!)).Distinct().ToList();
                var ownerNames = ownerIds.Count == 0 ? new Dictionary<long, string>()
                    : await _db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? u.Email, ct);
                foreach (var (b, ps) in boards)
                    if (allowed.TryGetValue(b.Key!, out var f) && f.GetValueOrDefault("biBoardDetailsRead"))
                        items.Add(new UsageItem("dashboard", b.Key!, b.Name, $"/bi/{b.Key}", "dashboard",
                            kind == "table" ? string.Join(", ", ps.Select(p => products[p])) : null,
                            !string.IsNullOrWhiteSpace(b.Owner?.Name) ? b.Owner!.Name : long.TryParse(b.Owner?.Id, out var oid) ? ownerNames.GetValueOrDefault(oid) : null, null));
                    else if (hidden != null) hidden.Count++;
            }
        }
        return items.GroupBy(i => (i.Kind, i.Id)).Select(g => g.First()).OrderBy(i => i.Kind).ThenByDescending(i => i.Updated).ToList();
    }

    /// <summary>A PulseBI board's source data products (the viewer must be able to open the board; products filtered too).</summary>
    public async Task<List<SourceItem>?> BoardSourcesAsync(long companyId, ClaimsPrincipal user, string boardKey, CancellationToken ct)
    {
        var board = (await _graph.GetBoardsAsync(companyId)).FirstOrDefault(b => b.Key == boardKey);
        if (board == null) return null;
        var can = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.BiBoard, new[] { boardKey }, new[] { "biBoardDetailsRead" }, user, ct);
        if (!(can.TryGetValue(boardKey, out var f) && f.GetValueOrDefault("biBoardDetailsRead"))) return null;
        var ids = (board.Sources ?? new()).Select(SourceProductId).Where(x => x > 0).Distinct().Select(x => x.ToString()).ToList();
        var allowed = ids.Count > 0
            ? await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, ids, new[] { "productDetailsRead" }, user, ct)
            : new Dictionary<string, IReadOnlyDictionary<string, bool>>();
        var ok = ids.Where(p => allowed.TryGetValue(p, out var x) && x.GetValueOrDefault("productDetailsRead")).Select(long.Parse).ToList();
        var names = await _db.Products.AsNoTracking().Where(p => ok.Contains(p.Id) && p.CompanyId == companyId).ToDictionaryAsync(p => p.Id, p => (p.Name, p.Kit), ct);
        return ok.Where(names.ContainsKey).Select(i => new SourceItem(names[i].Kit == "360" ? "360" : "asset", i.ToString(), names[i].Name, $"/products/{i}", "dashboard")).ToList();
    }

    /// <summary>What a WorkIQ file or wiki page was built from — products the viewer may see.</summary>
    public async Task<List<SourceItem>> SourcesAsync(long companyId, ClaimsPrincipal user, string targetKind, string targetId, CancellationToken ct)
    {
        var links = await _db.AssetLinks.AsNoTracking().Where(x => x.CompanyId == companyId && x.TargetKind == targetKind && x.TargetId == targetId).ToListAsync(ct);
        var productIds = links.Where(l => l.SourceKind == "product").Select(l => l.SourceId).Distinct().ToList();
        var allowed = productIds.Count > 0
            ? await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Product, productIds, new[] { "productDetailsRead" }, user, ct)
            : new Dictionary<string, IReadOnlyDictionary<string, bool>>();
        var ids = productIds.Where(p => allowed.TryGetValue(p, out var f) && f.GetValueOrDefault("productDetailsRead")).Select(long.Parse).ToList();
        var names = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id) && p.CompanyId == companyId).ToDictionaryAsync(p => p.Id, p => (p.Name, p.Kit), ct);
        var items = links.Where(l => l.SourceKind == "product" && long.TryParse(l.SourceId, out var n) && names.ContainsKey(n))
            .Select(l => { var n = names[long.Parse(l.SourceId)]; return new SourceItem(n.Kit == "360" ? "360" : "asset", l.SourceId, n.Name, $"/products/{l.SourceId}", l.How); })
            .ToList();
        // tables (Explorer's "Save to WorkIQ", wiki links): the warehouse table itself, when the viewer may see it
        foreach (var l in links.Where(l => l.SourceKind == "table").GroupBy(l => l.SourceId).Select(g => g.First()))
            if (await TableSourceAsync(companyId, user, l.SourceId, l.How, ct) is { } t) items.Add(t);
        return items;
    }

    /// <summary>A source table: its full name and the platform it lives on (via its database's connection).</summary>
    private async Task<SourceItem?> TableSourceAsync(long companyId, ClaimsPrincipal user, string tableKey, string how, CancellationToken ct)
    {
        var key = tableKey.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? tableKey[6..] : tableKey;
        try
        {
            if (await _tables.DenyReasonAsync(key, "repositoryDetailsRead", user, ct) != null) return null;
            var table = await _graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table/" + key);
            if (table == null || table.RemovedAt != null) return null;
            var database = await _graph.GetDatabaseByTableIdAsync("Table/" + key);
            var conn = long.TryParse(database?.ConnectionId, out var cid)
                ? await _db.Connections.AsNoTracking().Where(c => c.Id == cid && c.CompanyId == companyId).Select(c => c.PlatformName).FirstOrDefaultAsync(ct)
                : null;
            var platform = ValuePulse.Backend.Models.API.Enum.PlatformProvider.GetPlatforms().FirstOrDefault(p => p.Key == conn);
            var path = string.IsNullOrWhiteSpace(table.FullName) ? table.Name : table.FullName;
            return new SourceItem("table", key, string.IsNullOrWhiteSpace(table.FriendlyName) ? table.Name : table.FriendlyName!, $"/repository/{key}", how)
            { Platform = conn, PlatformLabel = platform?.Label ?? conn, PlatformImage = platform?.Image, Path = path };
        }
        catch { return null; } // a table the graph can't resolve is left out rather than failing the panel
    }
}
