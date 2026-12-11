using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// One gate for every semantics/ontology route (SemanticViewController), so a new route can't forget its check:
/// <list type="bullet">
/// <item>/products/{id}/… : the product must be in the caller's company and readable (semantics or ontology read;
///   /semantics/ossie/… is semantics);
///   routes that change the ontology need productUpdate on that product.</item>
/// <item>/explorer/{id}/semantics : the explorer must be in the caller's company.</item>
/// <item>tables/{key}/latest and generate?id= : the table must be on one of the company's connections.</item>
/// <item>regenerate-all (every table of every company): back-office (platform operator) only.</item>
/// </list>
/// A resource of another company answers 404, as if it didn't exist.
/// </summary>
public sealed class SemanticAccessFilter : IAsyncActionFilter
{
    private static readonly Regex Changes = new(@"/(ontology|ontology/rules|ontology/template/apply|ontology/review|ontology/certify|ontology/uncertify|ontology/import|ontology/constraints/generate|ontology/rules/extract|semantics/ossie/certify|semantics/ossie/assist|semantics/ossie/draft)$", RegexOptions.IgnoreCase);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var sp = http.RequestServices;
        var user = http.User;
        var path = http.Request.Path.Value ?? "";
        var method = http.Request.Method;
        var current = sp.GetRequiredService<ICurrentUserContext>();
        var ct = http.RequestAborted;
        string? Route(string k) => context.RouteData.Values.TryGetValue(k, out var v) ? v?.ToString() : null;

        IActionResult? refuse = null;
        if (path.StartsWith("/products/", StringComparison.OrdinalIgnoreCase))
        {
            var access = sp.GetRequiredService<IResourceAccessEvaluator>();
            if (!long.TryParse(Route("id"), out var productId)) refuse = new NotFoundResult();
            else
            {
                var change = !HttpMethods.IsGet(method) && (HttpMethods.IsPut(method) || HttpMethods.IsDelete(method) || Changes.IsMatch(path));
                var semantics = path.EndsWith("/semantics", StringComparison.OrdinalIgnoreCase) || path.Contains("/semantics/ossie", StringComparison.OrdinalIgnoreCase);
                var permission = change ? "productUpdate" : semantics ? "productSemanticsRead" : "productOntologyRead";
                if (!await access.HasProductPermissionAsync(productId, permission, user, ct))
                {
                    // another company's product is "not found"; one of ours without the permission is forbidden
                    var db = sp.GetRequiredService<AppDbContext>();
                    refuse = await db.Products.AnyAsync(p => p.Id == productId && p.CompanyId == current.CompanyId, ct)
                        ? new ObjectResult(new { message = "You don't have access to this product's model." }) { StatusCode = 403 }
                        : new NotFoundResult();
                }
            }
        }
        else if (path.StartsWith("/explorer/", StringComparison.OrdinalIgnoreCase))
        {
            var db = sp.GetRequiredService<AppDbContext>();
            if (!long.TryParse(Route("id"), out var explorerId) || !await db.Explorers.AnyAsync(e => e.Id == explorerId && e.CompanyId == current.CompanyId, ct))
                refuse = new NotFoundResult();
        }
        else if (path.EndsWith("/regenerate-all", StringComparison.OrdinalIgnoreCase))
        {
            // every company's tables: the platform operator's (back office) job, never a tenant's
            var auth = sp.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
            if (!(await auth.AuthorizeAsync(user, null, "BackofficeAdmin")).Succeeded) refuse = new NotFoundResult();
        }
        else
        {
            var tableKey = Route("tableKey") ?? http.Request.Query["id"].ToString();
            if (!string.IsNullOrWhiteSpace(tableKey) &&
                !await sp.GetRequiredService<TenantScope>().CatalogBelongsAsync(current.CompanyId, tableKey, ct))
                refuse = new NotFoundResult();
        }

        if (refuse != null)
        {
            context.Result = refuse;
            return;
        }
        await next();
    }
}
