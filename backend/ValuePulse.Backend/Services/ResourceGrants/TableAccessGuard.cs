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
        tableKey = (tableKey ?? "").Trim();
        if (tableKey.StartsWith("Table/", StringComparison.OrdinalIgnoreCase)) tableKey = tableKey[6..];
        if (tableKey.Length == 0) return "Table not found.";

        // 1 + 2: the role's repository permission and the table's own grants
        if (!await _access.HasRepositoryPermissionAsync(tableKey, permissionKey, user, ct))
            return "You don't have technical access to this table. Ask for access to a data product built on it instead.";

        // a table that grants access explicitly is a deliberate technical grant: it stands on its own
        var tableRestricted = await _db.ResourceGrants.AnyAsync(g => g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Repository && g.ResourceId == tableKey, ct);
        if (tableRestricted) return null;

        // 3: products built on this table that are restricted: the user needs their access too
        var assetIds = await _db.Products.Where(p => p.CompanyId == _current.CompanyId && p.RepositoryId == tableKey).Select(p => p.Id).ToListAsync(ct);
        if (assetIds.Count == 0) return null;
        var productIds = new HashSet<long>(assetIds);
        foreach (var p in await _db.Products.Where(p => p.CompanyId == _current.CompanyId && p.Kit == "360").Select(p => new { p.Id, p.Assets }).ToListAsync(ct))
            if (p.Assets != null && p.Assets.Any(assetIds.Contains)) productIds.Add(p.Id);
        var ids = productIds.Select(i => i.ToString()).ToList();
        var restricted = await _db.ResourceGrants.Where(g => g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Product && ids.Contains(g.ResourceId))
            .Select(g => g.ResourceId).Distinct().ToListAsync(ct);
        foreach (var pid in restricted)
        {
            if (!long.TryParse(pid, out var id)) continue;
            if (!await _access.HasProductPermissionAsync(id, "productDetailsRead", user, ct))
            {
                var name = await _db.Products.Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync(ct);
                return $"This table is restricted by the data product \"{name}\". Ask its owner for access.";
            }
        }
        return null;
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
