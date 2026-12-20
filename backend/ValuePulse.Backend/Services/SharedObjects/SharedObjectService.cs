using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.SharedObjects;

public sealed class SharedObjectException(int status, string message) : Exception(message) { public int Status { get; } = status; }

public sealed record SoColumn(string Name, string Type, bool Numeric);
public sealed record SoTable(string FullName, List<SoColumn> Columns);
public sealed record SoEntity(string Id, string Name, bool OwnersOnly, List<SoTable> Tables);
public sealed record SoSide(long ProductId, string ProductName, string EntityId, string EntityName, string Table, string KeyColumn, List<SoColumn> Columns);
public sealed record SoSideInput(long ProductId, string? EntityId, string? Table, string? KeyColumn);
public sealed record SoRun(List<string> Columns, List<List<object?>> Rows, bool Truncated);

/// <summary>How many keys one side may bring into a combined answer or a preview (a test lowers it).</summary>
public sealed class SharedObjectLimits { public int MaxKeysPerSide { get; set; } = 5000; }

/// <summary>The entities of a product and the tables and columns they map (virtual source: the graph store).</summary>
public interface ISharedObjectCatalog { Task<List<SoEntity>> EntitiesAsync(long productId, CancellationToken ct); }

/// <summary>Runs one read-only SELECT on a product as the person asking, with that product's own access checks.</summary>
public interface ISharedObjectRunner { Task<SoRun> RunAsync(long productId, string sql, int maxRows, ClaimsPrincipal user, CancellationToken ct); }

public sealed class ArangoSharedObjectCatalog(ArangoGraphService graph) : ISharedObjectCatalog
{
    private static readonly string[] NumericTypes = { "int", "numeric", "decimal", "float", "double", "real", "number", "money", "serial" };
    public static bool IsNumeric(string? type) => type != null && NumericTypes.Any(t => type.Contains(t, StringComparison.OrdinalIgnoreCase));

    public async Task<List<SoEntity>> EntitiesAsync(long productId, CancellationToken ct)
    {
        var ontology = await graph.GetOntologyByProductIdAsync(productId.ToString());
        var result = new List<SoEntity>();
        foreach (var e in ontology?.Content?.Entities ?? new())
        {
            var tables = new List<SoTable>();
            foreach (var id in e.MappedTableIds ?? new())
            {
                var key = id.Split('/').Last();
                var t = await graph.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", key);
                if ((t?.FullName ?? t?.Name) is not { Length: > 0 } name) continue;
                List<SoColumn> cols;
                try { cols = (await graph.GetColumnsForTable($"Table/{key}")).Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => new SoColumn(c.Name, c.DataType ?? "", IsNumeric(c.DataType))).ToList(); }
                catch (Exception) { cols = new(); }
                tables.Add(new SoTable(name, cols));
            }
            result.Add(new SoEntity(e.Id ?? e.Name, e.Name, e.Access == "owners", tables));
        }
        return result;
    }
}

public sealed class PulseIqSharedObjectRunner(AgentToolService tools) : ISharedObjectRunner
{
    public async Task<SoRun> RunAsync(long productId, string sql, int maxRows, ClaimsPrincipal user, CancellationToken ct)
    {
        try
        {
            var budget = await tools.QueryForPulseIqAsync(productId, sql, new AgentQueryBudget(maxRows, 4 * 1024 * 1024), user, ct);
            return new SoRun(budget.Columns, budget.Rows, budget.Truncated);
        }
        catch (AgentToolException e)
        {
            throw new SharedObjectException(e.Code is "not_permitted" or "not_found" ? 403 : 400, e.Message);
        }
    }
}

/// <summary>Shared objects: preview, save and list. Links never grant access; they are owned by someone who owns every product on them.</summary>
public sealed class SharedObjectService
{
    private static readonly Regex TableName = new(@"^[A-Za-z_][A-Za-z0-9_$]*(\.[A-Za-z_][A-Za-z0-9_$]*){0,2}$", RegexOptions.Compiled);
    private static readonly Regex ColumnName = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _me;
    private readonly IResourceAccessEvaluator _access;
    private readonly ISharedObjectCatalog _catalog;
    private readonly ISharedObjectRunner _runner;
    private readonly IDataProtector _protector;
    private readonly SharedObjectLimits _limits;

    public SharedObjectService(AppDbContext db, ICurrentUserContext me, IResourceAccessEvaluator access, ISharedObjectCatalog catalog,
        ISharedObjectRunner runner, IDataProtectionProvider protection, SharedObjectLimits limits)
    { _db = db; _me = me; _access = access; _catalog = catalog; _runner = runner; _protector = protection.CreateProtector("shared-object-preview"); _limits = limits; }

    // ---- the picker: products the owner can change, and their entities

    public async Task<List<object>> CandidatesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var products = await _db.Products.AsNoTracking().Where(p => p.CompanyId == _me.CompanyId && p.Status != "deleted").OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name }).ToListAsync(ct);
        var list = new List<object>();
        foreach (var p in products)
            if (await _access.HasProductPermissionAsync(p.Id, "productUpdate", user, ct)) list.Add(new { id = p.Id, name = p.Name });
        return list;
    }

    public async Task<List<object>> EntitiesAsync(long productId, ClaimsPrincipal user, CancellationToken ct)
    {
        await OwnProductAsync(productId, user, ct);
        return (await _catalog.EntitiesAsync(productId, ct)).Where(e => e.Tables.Count > 0).Select(e => (object)new
        {
            id = e.Id, name = e.Name,
            tables = e.Tables.Select(t => new { name = t.FullName, columns = t.Columns.Select(c => new { name = c.Name, type = c.Type }) }),
        }).ToList();
    }

    private async Task<string> OwnProductAsync(long productId, ClaimsPrincipal user, CancellationToken ct)
    {
        var p = await _db.Products.AsNoTracking().Where(x => x.Id == productId && x.CompanyId == _me.CompanyId && x.Status != "deleted").Select(x => x.Name).FirstOrDefaultAsync(ct)
                ?? throw new SharedObjectException(404, "That data product was not found.");
        if (!await _access.HasProductPermissionAsync(productId, "productUpdate", user, ct))
            throw new SharedObjectException(403, "Only an owner of both data products can link or preview their entities.");
        return p;
    }

    // ---- resolving what the owner picked against the current ontology (a stale column is refused)

    public async Task<List<SoSide>> ResolveAsync(IReadOnlyList<SoSideInput>? inputs, ClaimsPrincipal user, CancellationToken ct)
    {
        if (inputs == null || inputs.Count < 2) throw new SharedObjectException(400, "A shared object needs at least two data products.");
        if (inputs.Count > 3) throw new SharedObjectException(400, "A shared object links two or three data products; more than three are not supported.");
        if (inputs.Select(i => i.ProductId).Distinct().Count() != inputs.Count) throw new SharedObjectException(400, "Pick a different data product for each side.");
        var names = new List<string>();
        foreach (var i in inputs) names.Add(await OwnProductAsync(i.ProductId, user, ct)); // 403 before anything else is read
        var sides = new List<SoSide>();
        for (var n = 0; n < inputs.Count; n++)
        {
            var i = inputs[n];
            if (string.IsNullOrWhiteSpace(i.EntityId)) throw new SharedObjectException(400, $"Pick an entity in {names[n]}.");
            if (string.IsNullOrWhiteSpace(i.KeyColumn)) throw new SharedObjectException(400, $"Pick the key column in {names[n]}.");
            var entity = (await _catalog.EntitiesAsync(i.ProductId, ct)).FirstOrDefault(e => e.Id == i.EntityId)
                         ?? throw new SharedObjectException(400, $"The entity was not found in {names[n]}'s ontology.");
            var table = entity.Tables.FirstOrDefault(t => (string.IsNullOrEmpty(i.Table) || t.FullName == i.Table)
                                                          && t.Columns.Any(c => string.Equals(c.Name, i.KeyColumn, StringComparison.OrdinalIgnoreCase)));
            if (table == null) throw new SharedObjectException(400, $"The column \"{i.KeyColumn}\" does not exist on \"{entity.Name}\" in {names[n]}.");
            var key = table.Columns.First(c => string.Equals(c.Name, i.KeyColumn, StringComparison.OrdinalIgnoreCase)).Name;
            if (!TableName.IsMatch(table.FullName) || !ColumnName.IsMatch(key)) throw new SharedObjectException(400, $"\"{entity.Name}\" in {names[n]} has a table or column name that can't be used as a key.");
            sides.Add(new SoSide(i.ProductId, names[n], entity.Id, entity.Name, table.FullName, key, table.Columns));
        }
        return sides;
    }

    private static string Signature(IEnumerable<SoSide> sides) => string.Join("|", sides.Select(s => $"{s.ProductId}:{s.EntityId}:{s.Table}:{s.KeyColumn}"));

    // ---- preview

    public async Task<object> PreviewAsync(IReadOnlyList<SoSideInput>? inputs, ClaimsPrincipal user, CancellationToken ct)
    {
        var sides = await ResolveAsync(inputs, user, ct);
        var limit = _limits.MaxKeysPerSide;
        var data = new List<(SoSide Side, long Rows, Dictionary<string, long> Keys, bool Truncated)>();
        foreach (var s in sides)
        {
            var total = await _runner.RunAsync(s.ProductId, $"SELECT COUNT(*) AS n FROM {s.Table}", 1, user, ct);
            var rows = total.Rows.Count > 0 ? Convert.ToInt64(total.Rows[0][0], CultureInfo.InvariantCulture) : 0;
            var run = await _runner.RunAsync(s.ProductId, KeyCountsSql(s), limit, user, ct);
            var keys = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var r in run.Rows) if (SharedObjectAnswer.Norm(r[0]) is { } k) keys[k] = Convert.ToInt64(r[1], CultureInfo.InvariantCulture);
            data.Add((s, rows, keys, run.Truncated));
        }
        var common = data.Skip(1).Aggregate(new HashSet<string>(data[0].Keys.Keys), (set, d) => { set.IntersectWith(d.Keys.Keys); return set; });
        var warnings = new List<string>();
        var outSides = new List<object>();
        foreach (var d in data)
        {
            var dup = d.Keys.Count(kv => kv.Value > 1);
            if (dup > 0) warnings.Add($"{d.Side.ProductName}: {dup} key{(dup == 1 ? "" : "s")} appear on more than one row (one-to-many). Each side is added up per key before the sides are joined, so totals are not multiplied.");
            if (d.Truncated) warnings.Add($"{d.Side.ProductName}: only the first {limit:N0} keys were read, so the match numbers cover those keys only.");
            var unmatched = d.Keys.Keys.Where(k => !common.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            outSides.Add(new
            {
                productId = d.Side.ProductId, productName = d.Side.ProductName, entityName = d.Side.EntityName, table = d.Side.Table, keyColumn = d.Side.KeyColumn,
                rows = d.Rows, distinctKeys = d.Keys.Count, matchedKeys = common.Count(k => d.Keys.ContainsKey(k)),
                unmatchedKeys = unmatched.Count, matchRate = d.Keys.Count == 0 ? 0d : Math.Round((double)(d.Keys.Count - unmatched.Count) / d.Keys.Count, 4),
                duplicateKeys = dup, truncated = d.Truncated, unmatchedExamples = unmatched.Take(10).ToList(),
            });
        }
        var rate = data.Min(d => d.Keys.Count == 0 ? 0d : (double)common.Count / d.Keys.Count);
        rate = Math.Round(rate, 4);
        var numbers = new { matchRate = rate, matchedKeys = common.Count, sides = outSides, warnings, limit };
        var token = _protector.Protect(JsonSerializer.Serialize(new PreviewToken(_me.UserId, _me.CompanyId, Signature(sides), DateTime.UtcNow.AddHours(2), JsonSerializer.Serialize(numbers, Json), rate), Json));
        return new { numbers.matchRate, numbers.matchedKeys, numbers.sides, numbers.warnings, numbers.limit, previewToken = token };
    }

    private sealed record PreviewToken(long UserId, long CompanyId, string Signature, DateTime Expires, string Numbers, double Rate);

    private static string KeyCountsSql(SoSide s) => $"SELECT {s.KeyColumn} AS k, COUNT(*) AS n FROM {s.Table} WHERE {s.KeyColumn} IS NOT NULL GROUP BY {s.KeyColumn} ORDER BY {s.KeyColumn}";

    // ---- save and list

    public async Task<object> SaveAsync(string? name, IReadOnlyList<SoSideInput>? inputs, string? previewToken, ClaimsPrincipal user, CancellationToken ct)
    {
        var sides = await ResolveAsync(inputs, user, ct);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200) throw new SharedObjectException(400, "Give the shared object a name (up to 200 characters).");
        PreviewToken? token = null;
        try { token = previewToken == null ? null : JsonSerializer.Deserialize<PreviewToken>(_protector.Unprotect(previewToken), Json); }
        catch (Exception) { /* a token that is not ours */ }
        if (token == null || token.UserId != _me.UserId || token.CompanyId != _me.CompanyId || token.Signature != Signature(sides) || token.Expires < DateTime.UtcNow)
            throw new SharedObjectException(400, "Run Preview match on this key pair before saving it.");
        var clean = name.Trim();
        if (await _db.SharedObjectLinks.AnyAsync(l => l.CompanyId == _me.CompanyId && l.Name.ToLower() == clean.ToLower(), ct))
            throw new SharedObjectException(409, "A shared object with this name already exists.");
        var owner = await _db.Users.AsNoTracking().Where(u => u.Id == _me.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "An owner";
        var link = new SharedObjectLinkDb
        {
            CompanyId = _me.CompanyId, Name = clean, SidesJson = JsonSerializer.Serialize(sides, Json), PreviewJson = token.Numbers,
            LastMatchRate = token.Rate, LastPreviewAt = DateTime.UtcNow, OwnerId = _me.UserId, OwnerName = owner,
        };
        _db.SharedObjectLinks.Add(link);
        await _db.SaveChangesAsync(ct);
        return Shape(link, null);
    }

    public static List<SoSide> SidesOf(SharedObjectLinkDb l) => JsonSerializer.Deserialize<List<SoSide>>(l.SidesJson, Json) ?? new();

    private static object Shape(SharedObjectLinkDb l, HashSet<long>? visible) => new
    {
        id = l.Id, name = l.Name, owner = l.OwnerName, createdAt = l.CreatedAt, lastPreviewAt = l.LastPreviewAt, lastMatchRate = l.LastMatchRate,
        sides = SidesOf(l).Select(s => visible == null || visible.Contains(s.ProductId)
            ? new { productId = (long?)s.ProductId, productName = s.ProductName, entityName = s.EntityName, keyColumn = s.KeyColumn }
            : new { productId = (long?)null, productName = "A data product you can't see", entityName = "", keyColumn = "" }),
    };

    /// <summary>Links on this product (the caller already may read its ontology). Sides on products the caller can't read are hidden.</summary>
    public async Task<List<object>> ListForProductAsync(long productId, ClaimsPrincipal user, CancellationToken ct)
    {
        var all = await _db.SharedObjectLinks.AsNoTracking().Where(l => l.CompanyId == _me.CompanyId).OrderByDescending(l => l.CreatedAt).ToListAsync(ct);
        var list = new List<object>();
        foreach (var l in all.Where(l => SidesOf(l).Any(s => s.ProductId == productId)))
        {
            var visible = new HashSet<long>();
            foreach (var s in SidesOf(l)) if (await _access.HasProductPermissionAsync(s.ProductId, "productOntologyRead", user, ct)) visible.Add(s.ProductId);
            list.Add(Shape(l, visible));
        }
        return list;
    }
}
