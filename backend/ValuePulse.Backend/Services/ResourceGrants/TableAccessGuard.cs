using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Access to a table's own views (details, preview, quality, semantics, lineage, queries) — the technical layer.
/// Business users get data through data products; the repository is for technical users, so:
/// 1. the role must carry the repository permission (technical roles only);
/// 2. the table's own grants apply (once a table has grants, only those granted);
/// 3. the stricter of table and product wins: when a data product built on this table (an asset product on it, or a
///    360 product containing that asset) is restricted, a user needs that product's access too — unless the table
///    itself grants them access explicitly (a deliberate technical grant).
/// </summary>
public interface ITableAccessGuard
{
    /// <returns>null when allowed; otherwise why not, in plain words.</returns>
    Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default);
    /// <summary>Tables to leave out of lists for this caller (tables of hidden products they can't find).</summary>
    Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default);
}

public class TableAccessGuard : ITableAccessGuard
{
    private readonly IResourceAccessEvaluator _access;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;

    public TableAccessGuard(IResourceAccessEvaluator access, AppDbContext db, ICurrentUserContext current)
    {
        _access = access;
        _db = db;
        _current = current;
    }

    public async Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
    {
        tableKey = NormalizeKey(tableKey);
        if (tableKey.Length == 0) return "Table not found.";

        // 1 + 2: the role's repository permission and the table's own grants
        if (!await _access.HasRepositoryPermissionAsync(tableKey, permissionKey, user, ct))
            return "You don't have technical access to this table. Ask for access to a data product built on it instead.";

        // a table that grants access explicitly is a deliberate technical grant: it stands on its own
        var tableRestricted = await _db.ResourceGrants.AnyAsync(g => g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Repository && g.ResourceId == tableKey, ct);
        if (tableRestricted) return null;

        // 3: data products built on this table (its asset product, and 360s containing that asset) that protect their
        //    data: General access Restricted, Confidential or Restricted sensitivity, or restricted audience.
        //    Reading rows needs data access to one of the products built on it (the same rows either way); describing a
        //    table whose products are all hidden needs to be able to find one of them.
        var (protecting, all) = await ProductsOnTableAsync(tableKey, ct);
        if (protecting.Count == 0) return null;
        if (DataPermissions.Contains(permissionKey))
        {
            // the same rows through any data product built on this table (approved request, data role, domain group…)
            foreach (var id in all)
                if (await _access.HasProductPermissionAsync(id, "productQuery", user, ct)) return null;
            var p = protecting.OrderByDescending(x => x.Sensitivity == "restricted").First();
            return $"This table holds the data of \"{p.Name}\" ({Label(p)}). Request access to its data on the data product.";
        }
        // describing the table: hidden products' tables only for people who can find one of them
        var hiddenOnes = protecting.Where(x => x.Hidden).ToList();
        if (hiddenOnes.Count > 0 && hiddenOnes.Count == protecting.Count && all.Count == hiddenOnes.Count)
        {
            foreach (var x in hiddenOnes)
                if (await _access.HasProductPermissionAsync(x.Id, "productDetailsRead", user, ct)) return null;
            return "Table not found.";
        }
        return null;
    }

    /// <summary>A table's key as its grants are stored: trimmed, without the graph's "Table/" collection prefix.</summary>
    public static string NormalizeKey(string? tableKey)
    {
        var k = (tableKey ?? "").Trim();
        return k.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..].Trim() : k;
    }

    /// <summary>Table permissions that return rows or values from the table (as opposed to its description).</summary>
    public static readonly IReadOnlySet<string> DataPermissions = new HashSet<string>(StringComparer.Ordinal)
    {
        "repositoryQuery", "repositoryWriteBack", "repositoryPreviewRead", "repositoryQualityRead",
        "repositoryQualityProfileCreate", "repositoryQualityFormGenerate", "repositoryDetailsGenerate",
    };

    private sealed record Protecting(long Id, string Name, string? Sensitivity, bool Hidden);
    private static string Label(Protecting p) => p.Sensitivity == "restricted" ? "Restricted" : p.Sensitivity == "confidential" ? "Confidential" : "restricted to specific people";

    private async Task<(List<Protecting> Protecting, List<long> All)> ProductsOnTableAsync(string tableKey, CancellationToken ct)
    {
        var co = _current.CompanyId;
        var assets = await _db.Products.AsNoTracking().Where(p => p.CompanyId == co && p.RepositoryId == tableKey)
            .Select(p => new { p.Id, p.Name, p.Sensitivity, p.Audience, p.GeneralAccess }).ToListAsync(ct);
        if (assets.Count == 0) return (new(), new());
        var assetIds = assets.Select(a => a.Id).ToList();
        var all = assets.Select(a => (a.Id, a.Name, a.Sensitivity, a.Audience, a.GeneralAccess)).ToList();
        foreach (var p in await _db.Products.AsNoTracking().Where(p => p.CompanyId == co && p.Kit == "360")
                     .Select(p => new { p.Id, p.Name, p.Sensitivity, p.Audience, p.Assets, p.GeneralAccess }).ToListAsync(ct))
            if (p.Assets != null && p.Assets.Any(assetIds.Contains)) all.Add((p.Id, p.Name, p.Sensitivity, p.Audience, p.GeneralAccess));
        var ids = all.Select(a => a.Id.ToString()).ToList();
        var shared = (await _db.ResourceGrants.AsNoTracking()
                .Where(g => g.CompanyId == co && g.ResourceKind == ResourceGrantKinds.Product && ids.Contains(g.ResourceId) && g.Source != "request")
                .Select(g => g.ResourceId).Distinct().ToListAsync(ct)).ToHashSet();
        // General access Restricted (or, for products that predate it, shared with specific people)
        bool Limited(string? ga, long id) => GeneralAccess.Resolve(ga, shared.Contains(id.ToString())) == GeneralAccess.Restricted;
        var protecting = all
            .Where(a => a.Sensitivity is "confidential" or "restricted" || a.Audience == "restricted" || Limited(a.GeneralAccess, a.Id))
            .Select(a => new Protecting(a.Id, a.Name, a.Sensitivity, a.Sensitivity == "restricted" || a.Audience == "restricted" || Limited(a.GeneralAccess, a.Id)))
            .ToList();
        return (protecting, all.Select(a => a.Id).ToList());
    }

    /// <summary>
    /// Table keys the caller must not see in table lists (Explorer tree, catalog): tables of hidden products
    /// (Restricted sensitivity, restricted audience, or General access Restricted) the caller can't open.
    /// </summary>
    public async Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var co = _current.CompanyId;
        var products = await _db.Products.AsNoTracking().Where(p => p.CompanyId == co)
            .Select(p => new { p.Id, p.Kit, p.RepositoryId, p.Assets, p.Sensitivity, p.Audience, p.GeneralAccess }).ToListAsync(ct);
        var shared = (await _db.ResourceGrants.AsNoTracking()
                .Where(g => g.CompanyId == co && g.ResourceKind == ResourceGrantKinds.Product && g.Source != "request")
                .Select(g => g.ResourceId).Distinct().ToListAsync(ct)).ToHashSet();
        var byId = products.ToDictionary(p => p.Id);
        // table key -> products built on it (its asset products and the 360s containing them)
        var onTable = new Dictionary<string, List<long>>(StringComparer.Ordinal);
        foreach (var p in products.Where(p => p.Kit == "asset" && !string.IsNullOrEmpty(p.RepositoryId)))
            (onTable.TryGetValue(p.RepositoryId!, out var l) ? l : onTable[p.RepositoryId!] = new()).Add(p.Id);
        foreach (var p in products.Where(p => p.Kit == "360" && p.Assets != null))
            foreach (var a in p.Assets!)
                if (byId.TryGetValue(a, out var ap) && !string.IsNullOrEmpty(ap.RepositoryId) && onTable.TryGetValue(ap.RepositoryId!, out var l2)) l2.Add(p.Id);
        bool IsHidden(long id) => byId[id] is var p && (p.Sensitivity == "restricted" || p.Audience == "restricted"
                                                        || GeneralAccess.Resolve(p.GeneralAccess, shared.Contains(id.ToString())) == GeneralAccess.Restricted);
        var findable = new Dictionary<long, bool>();
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (table, ids) in onTable)
        {
            if (!ids.All(IsHidden)) continue; // an open product shows the table anyway
            var canFind = false;
            foreach (var id in ids)
            {
                if (!findable.TryGetValue(id, out var f)) findable[id] = f = await _access.HasProductPermissionAsync(id, "productDetailsRead", user, ct);
                if (f) { canFind = true; break; }
            }
            if (!canFind) hidden.Add(table);
        }
        return hidden;
    }
}

/// <summary>Guards a table endpoint (route value "id" is the table key) with <see cref="ITableAccessGuard"/>; 403 with the reason.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class TableAccessAttribute : Attribute, Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter
{
    private readonly string _permission;
    public TableAccessAttribute(string permission) => _permission = permission;

    public async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
    {
        var id = context.RouteData.Values.TryGetValue("id", out var v) ? v?.ToString() : null;
        var guard = context.HttpContext.RequestServices.GetRequiredService<ITableAccessGuard>();
        var reason = await guard.DenyReasonAsync(id ?? "", _permission, context.HttpContext.User, context.HttpContext.RequestAborted);
        // the SQL itself: every table it touches is checked too, not just the one the query was opened on
        if (reason == null && _permission is "repositoryQuery" or "repositoryWriteBack")
        {
            foreach (var arg in context.ActionArguments.Values)
            {
                if (arg == null) continue;
                var t = arg.GetType();
                var sql = (t.GetProperty("SourceSql")?.GetValue(arg) ?? t.GetProperty("Input")?.GetValue(arg)) as string;
                if (string.IsNullOrWhiteSpace(sql)) continue;
                var engine = t.GetProperty("Engine")?.GetValue(arg) as string;
                var queryGuard = context.HttpContext.RequestServices.GetRequiredService<IQueryAccessGuard>();
                reason = await queryGuard.DenyReasonAsync(id ?? "", sql, engine, context.HttpContext.User, context.HttpContext.RequestAborted);
                break;
            }
        }
        if (reason != null)
        {
            context.Result = new Microsoft.AspNetCore.Mvc.ObjectResult(new { message = reason, error = reason }) { StatusCode = 403 };
            return;
        }
        await next();
    }
}
