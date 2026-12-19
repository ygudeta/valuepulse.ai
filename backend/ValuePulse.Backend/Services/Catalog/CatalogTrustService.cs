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

    private sealed class LogRow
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
        var byTable = rows.Where(r => TableKey(r.RepositoryId) != "").GroupBy(r => TableKey(r.RepositoryId)).ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());
        var ids = rows.Select(r => r.Id).ToList();

        // queries and people: the existing query log, last 30 days, grouped in the database (never a row per query)
        try
        {
            var logs = await _graph.QueryAsync<LogRow>(@"
                FOR d IN QueryLog
                    FILTER DATE_TIMESTAMP(d.timestamp || d.Timestamp) >= DATE_TIMESTAMP(@since)
                    LET tid = TO_STRING(d.tableId || d.TableId || '')
                    LET pid = TO_STRING(d.productId || d.ProductId || '')
                    FILTER tid IN @tables OR pid IN @ids
                    COLLECT t = tid, p = pid, u = TO_STRING(d.userId || d.UserId || '') AGGREGATE n = COUNT(1)
                    RETURN { T: t, P: p, U: u, N: n }",
                new Dictionary<string, object>
                {
                    ["since"] = DateTime.UtcNow.AddDays(-Days).ToString("o"),
                    ["tables"] = tables.Concat(tables.Select(t => "Table/" + t)).ToList(),
                    ["ids"] = ids.Select(i => i.ToString()).ToList(),
                });
            foreach (var l in logs)
            {
                var hit = new HashSet<long>();
                if (!string.IsNullOrEmpty(l.T) && byTable.TryGetValue(TableKey(l.T), out var byT)) foreach (var i in byT) hit.Add(i);
                if (long.TryParse(l.P, out var pid) && usage.ContainsKey(pid)) hit.Add(pid);
                foreach (var i in hit)
                {
                    var u = usage[i];
                    u.People.Add(l.U ?? "");
                    usage[i] = (u.Queries + l.N, u.People, u.Boards);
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

        return usage.ToDictionary(kv => kv.Key, kv => new TrustUsage(kv.Value.Queries,
            kv.Value.Boards,
            kv.Value.People.Count(p => p != "" && !string.Equals(p, "anonymous", StringComparison.OrdinalIgnoreCase))));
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
