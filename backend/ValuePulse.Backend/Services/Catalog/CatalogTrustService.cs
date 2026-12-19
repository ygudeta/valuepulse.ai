using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Catalog;

/// <summary>Use over the last 30 days as plain counts: no names, no ids of people.</summary>
public sealed record TrustUsage(int Queries, int Boards, int People)
{
    public static readonly TrustUsage None = new(0, 0, 0);
}

/// <summary>What a deprecated asset shows: why, since when, the retire date and the link to use instead.</summary>
public sealed record TrustDeprecation(DateTime At, string Reason, DateTime? RetireOn, string? ReplacementId, string? ReplacementName);

/// <summary>An asset's trust signals: certified, deprecated (with the replacement), and use in the last 30 days.</summary>
public sealed record TrustSignals(bool Certified, TrustDeprecation? Deprecated, TrustUsage Usage);

/// <summary>A board that still uses an asset (only boards the viewer may open are listed).</summary>
public sealed record TrustBoard(string Key, string Name, string Route);

/// <summary>
/// Catalog trust signals. Usage comes from the existing query log (queries and people, last 30 days) and from the
/// boards built on the asset (lineage usage), as counts only. Boards are counted only when the viewer may open them,
/// and nobody's name is ever returned.
/// </summary>
public sealed class CatalogTrustService
{
    public const int Days = 30;
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly IResourceAccessEvaluator _access;
    private readonly ILogger<CatalogTrustService> _logger;

    public CatalogTrustService(AppDbContext db, ArangoGraphService graph, IResourceAccessEvaluator access, ILogger<CatalogTrustService> logger)
    { _db = db; _graph = graph; _access = access; _logger = logger; }

    private sealed class Row
    {
        public long Id { get; set; }
        public string Kit { get; set; } = "";
        public string? RepositoryId { get; set; }
        public string? CertificationJson { get; set; }
    }

    /// <summary>One group of query-log entries: table, product and user as logged, and how many queries.</summary>
    public sealed class LogRow
    {
        public string? T { get; set; }
        public string? P { get; set; }
        public string? U { get; set; }
        public int N { get; set; }
    }

    public static string TableKey(string? repositoryId) => (repositoryId ?? "").Replace("Table/", "").Trim();

    public static TrustDeprecation? DeprecationOf(string? certificationJson)
    {
        if (string.IsNullOrWhiteSpace(certificationJson)) return null;
        try
        {
            var cert = System.Text.Json.JsonSerializer.Deserialize<Certification>(certificationJson, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            var d = cert?.Deprecated;
            return d == null ? null : new TrustDeprecation(d.At, d.Reason, d.RetireOn, d.ReplacementId?.ToString(), d.ReplacementName);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>
    /// Signals for these assets. Call it with assets the viewer may already see: the counts of boards leave out any
    /// board the viewer cannot open.
    /// </summary>
    public async Task<Dictionary<long, TrustSignals>> SignalsAsync(long companyId, ClaimsPrincipal user, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var result = new Dictionary<long, TrustSignals>();
        if (ids.Count == 0) return result;
        var rows = await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && ids.Contains(p.Id))
            .Select(p => new Row { Id = p.Id, Kit = p.Kit, RepositoryId = p.RepositoryId, CertificationJson = p.CertificationJson }).ToListAsync(ct);
        var usage = await UsageAsync(companyId, user, rows, ct);
        foreach (var r in rows)
            result[r.Id] = new TrustSignals(Certification.IsCertifiedJson(r.CertificationJson), DeprecationOf(r.CertificationJson), usage.GetValueOrDefault(r.Id, TrustUsage.None));
        return result;
    }

    private async Task<Dictionary<long, TrustUsage>> UsageAsync(long companyId, ClaimsPrincipal user, List<Row> rows, CancellationToken ct)
    {
        var usage = rows.ToDictionary(r => r.Id, _ => (Queries: 0, People: new HashSet<string>(), Boards: 0));
        var tables = rows.Select(r => TableKey(r.RepositoryId)).Where(t => t != "").Distinct().ToList();
        var ids = rows.Select(r => r.Id).ToList();

        // queries and people: the existing query log, last 30 days, grouped in the database (never a row per query).
        // The log has no company, so it is scoped by who ran the query: only this company's people count (a user
        // belongs to one company). Background reads and anonymous runs have no such user and never count as use.
        try
        {
            var people = (await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId).Select(u => u.Id).ToListAsync(ct))
                .Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            var owners = await TableOwnersAsync(companyId, tables, ct);
            if (people.Count > 0)
            {
                var logs = await _graph.QueryAsync<LogRow>(@"
                    FOR d IN QueryLog
                        FILTER DATE_TIMESTAMP(d.timestamp || d.Timestamp) >= DATE_TIMESTAMP(@since)
                        LET u = TO_STRING(d.userId || d.UserId || '')
                        FILTER u IN @users
                        LET tid = TO_STRING(d.tableId || d.TableId || '')
                        LET pid = TO_STRING(d.productId || d.ProductId || '')
                        FILTER tid IN @tables OR pid IN @ids
                        COLLECT t = tid, p = pid, uu = u AGGREGATE n = COUNT(1)
                        RETURN { T: t, P: p, U: uu, N: n }",
                    new Dictionary<string, object>
                    {
                        ["since"] = DateTime.UtcNow.AddDays(-Days).ToString("o"),
                        ["users"] = people.ToList(),
                        ["tables"] = tables.Concat(tables.Select(t => "Table/" + t)).ToList(),
                        ["ids"] = ids.Select(i => i.ToString()).ToList(),
                    });
                foreach (var (id, c) in Credit(ids, logs, people, owners))
                {
                    var u = usage[id];
                    u.People.UnionWith(c.People);
                    usage[id] = (u.Queries + c.Queries, u.People, u.Boards);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Catalog trust: the query log could not be read"); }

        // boards built on the asset, or on a 360 that includes it, that the viewer may open
        try
        {
            var boards = await BoardsAsync(companyId, user, rows, ct);
            foreach (var (id, list) in boards)
                if (usage.TryGetValue(id, out var u)) usage[id] = (u.Queries, u.People, list.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Catalog trust: boards could not be read"); }

        return usage.ToDictionary(kv => kv.Key, kv => new TrustUsage(kv.Value.Queries, kv.Value.Boards, kv.Value.People.Count));
    }

    /// <summary>
    /// Which product each group of query-log entries counts for, so a query is credited once:
    /// <list type="bullet">
    /// <item>only entries run by one of the company's people count (<paramref name="companyUsers"/>); others are skipped;</item>
    /// <item>an entry with a product id counts for that product only (and for nothing else on the same table);</item>
    /// <item>an entry with only a table counts for the table's owner product (<paramref name="tableOwners"/>: its asset
    /// product, the oldest if several) and for no other product built on the same table.</item>
    /// </list>
    /// Products not in <paramref name="productIds"/> are left out.
    /// </summary>
    public static Dictionary<long, (int Queries, HashSet<string> People)> Credit(IReadOnlyCollection<long> productIds, IEnumerable<LogRow> logs,
        IReadOnlySet<string> companyUsers, IReadOnlyDictionary<string, long> tableOwners)
    {
        var wanted = productIds.ToHashSet();
        var result = new Dictionary<long, (int Queries, HashSet<string> People)>();
        foreach (var l in logs)
        {
            if (string.IsNullOrEmpty(l.U) || !companyUsers.Contains(l.U)) continue;
            long? to = !string.IsNullOrEmpty(l.P)
                ? (long.TryParse(l.P, out var pid) ? pid : null)
                : !string.IsNullOrEmpty(l.T) && tableOwners.TryGetValue(TableKey(l.T), out var owner) ? owner : null;
            if (to is not { } id || !wanted.Contains(id)) continue;
            (int Queries, HashSet<string> People) c = result.TryGetValue(id, out var x) ? x : (0, new HashSet<string>());
            c.People.Add(l.U);
            result[id] = (c.Queries + l.N, c.People);
        }
        return result;
    }

    /// <summary>
    /// The one product a table's own queries are credited to: its asset product when there is one, else the oldest
    /// product on that table (archived ones left out). Keyed by table key.
    /// </summary>
    public async Task<Dictionary<string, long>> TableOwnersAsync(long companyId, IReadOnlyCollection<string> tableKeys, CancellationToken ct)
    {
        if (tableKeys.Count == 0) return new();
        var wanted = tableKeys.Concat(tableKeys.Select(k => "Table/" + k)).ToList();
        var rows = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.RepositoryId != null && wanted.Contains(p.RepositoryId) && (p.Status == null || p.Status != "archived"))
            .Select(p => new { p.Id, p.Kit, p.RepositoryId }).ToListAsync(ct);
        return rows.GroupBy(r => TableKey(r.RepositoryId))
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Kit == "asset" ? 0 : 1).ThenBy(r => r.Id).First().Id);
    }

    private async Task<Dictionary<long, List<TrustBoard>>> BoardsAsync(long companyId, ClaimsPrincipal user, List<Row> rows, CancellationToken ct)
    {
        var result = rows.ToDictionary(r => r.Id, _ => new List<TrustBoard>());
        if (rows.Count == 0) return result;
        var ids = rows.Select(r => r.Id).ToHashSet();
        // 360s that include these assets: a board built on the 360 uses its assets
        var parents = (await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && p.Kit == "360").Select(p => new { p.Id, p.Assets }).ToListAsync(ct))
            .Where(p => (p.Assets ?? new()).Any(ids.Contains)).ToList();
        var boards = (await _graph.GetBoardsAsync(companyId)).Where(b => b.Key != null)
            .Select(b => (Board: b, Sources: (b.Sources ?? new()).Select(AssetLinksService.SourceProductId).Where(i => i > 0).ToHashSet()))
            .Where(x => x.Sources.Count > 0).ToList();
        if (boards.Count == 0) return result;
        var allowed = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.BiBoard, boards.Select(b => b.Board.Key!).ToList(), new[] { "biBoardDetailsRead" }, user, ct);
        foreach (var (b, sources) in boards)
        {
            if (!(allowed.TryGetValue(b.Key!, out var f) && f.GetValueOrDefault("biBoardDetailsRead"))) continue;
            foreach (var r in rows)
            {
                var uses = sources.Contains(r.Id) || parents.Any(p => sources.Contains(p.Id) && (p.Assets ?? new()).Contains(r.Id));
                if (uses) result[r.Id].Add(new TrustBoard(b.Key!, b.Name ?? "Dashboard", $"/bi/{b.Key}"));
            }
        }
        return result;
    }

    /// <summary>The asset product of each table (by table key), when one exists; the oldest if several.</summary>
    public async Task<Dictionary<string, long>> AssetsOfTablesAsync(long companyId, IReadOnlyCollection<string> tableKeys, CancellationToken ct)
    {
        if (tableKeys.Count == 0) return new();
        var wanted = tableKeys.Concat(tableKeys.Select(k => "Table/" + k)).ToList();
        var rows = await _db.Products.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Kit == "asset" && p.RepositoryId != null && wanted.Contains(p.RepositoryId) && (p.Status == null || p.Status != "archived"))
            .Select(p => new { p.Id, p.RepositoryId }).ToListAsync(ct);
        return rows.GroupBy(r => TableKey(r.RepositoryId)).ToDictionary(g => g.Key, g => g.Min(r => r.Id));
    }

    /// <summary>The boards that still use one asset, for the steward's Deprecate screen (only boards the viewer can open).</summary>
    public async Task<List<TrustBoard>> DependentBoardsAsync(long companyId, ClaimsPrincipal user, long productId, CancellationToken ct)
    {
        var rows = await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && p.Id == productId)
            .Select(p => new Row { Id = p.Id, Kit = p.Kit, RepositoryId = p.RepositoryId, CertificationJson = p.CertificationJson }).ToListAsync(ct);
        // best effort: if the boards cannot be read the screen still opens, with the counts it has
        try { return (await BoardsAsync(companyId, user, rows, ct)).GetValueOrDefault(productId) ?? new(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Catalog trust: boards could not be read"); return new(); }
    }

    /// <summary>
    /// The trust-ranked list (pickers) reorders only the first <see cref="RankCandidates"/> products of the usual order
    /// (newest first): their signals are read once per request, never the whole catalog. Past that head the usual
    /// order goes on unchanged, so paging stays a stable permutation of the same list.
    /// </summary>
    public const int RankCandidates = 200;

    /// <summary>
    /// One page of the trust-ranked list. <paramref name="head"/> is the first (at most <paramref name="cap"/>) ids in the
    /// usual order; within it: not deprecated before deprecated, certified first, more queries first, then the usual
    /// order. Returns the page's ids from the head and, when the page runs past a full head, which rows of the usual
    /// order fill the rest (skip and take over the whole usual list).
    /// </summary>
    public static (List<long> Head, int TailSkip, int TailTake) RankedPage(IReadOnlyList<long> head, IReadOnlyDictionary<long, TrustSignals> signals,
        int skip, int limit, int cap = RankCandidates)
    {
        skip = Math.Max(0, skip);
        limit = Math.Max(0, limit);
        var capped = head.Take(cap).ToList();
        TrustSignals? S(long id) => signals.GetValueOrDefault(id);
        var ranked = capped.Select((id, i) => (id, i))
            .OrderBy(x => S(x.id)?.Deprecated != null ? 1 : 0).ThenByDescending(x => S(x.id)?.Certified == true ? 1 : 0)
            .ThenByDescending(x => S(x.id)?.Usage.Queries ?? 0).ThenBy(x => x.i)
            .Select(x => x.id).ToList();
        var page = ranked.Skip(skip).Take(limit).ToList();
        // a head shorter than the cap is the whole list: nothing follows it
        if (capped.Count < cap) return (page, 0, 0);
        var tailSkip = Math.Max(skip, cap);
        var tailTake = Math.Max(0, skip + limit - tailSkip);
        return (page, tailSkip, tailTake);
    }

    /// <summary>
    /// How trust moves a search score: certified assets and much-used ones rank first. At most ×1.5 in all, so
    /// relevance still decides between very different matches. Deprecated assets are placed last by the caller.
    /// </summary>
    public static double Boost(TrustSignals s, int mostQueries)
    {
        var certified = s.Certified ? 1.25 : 1.0;
        var used = mostQueries > 0 ? 1 + 0.2 * Math.Log(1 + s.Usage.Queries) / Math.Log(1 + mostQueries) : 1.0;
        return certified * used;
    }
}
