using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Downstream lineage beyond tables and jobs: WorkIQ files, wiki pages and PulseBI boards built on a data product,
/// asset or table. Needs the same lineage permission as the lineage view; lists only what the viewer can open.
/// </summary>
[Route("lineage/usage")]
[ApiController]
public class LineageUsageController : ControllerBase
{
    private readonly AssetLinksService _links;
    private readonly IResourceAccessEvaluator _access;
    private readonly ITableAccessGuard _tables;
    private readonly ICurrentUserContext _user;
    public LineageUsageController(AssetLinksService links, IResourceAccessEvaluator access, ITableAccessGuard tables, ICurrentUserContext user)
    { _links = links; _access = access; _tables = tables; _user = user; }

    /// <summary>The data products / assets a dashboard was built on (to open its lineage).</summary>
    [HttpGet("dashboard/{key}/sources")]
    public async Task<ActionResult> DashboardSources(string key, CancellationToken ct)
    {
        var r = await _links.BoardSourcesAsync(_user.CompanyId, User, key, ct);
        return r == null ? NotFound(new { message = "Dashboard not found." }) : Ok(r);
    }

    [HttpGet]
    public async Task<ActionResult> Get([FromQuery] string kind, [FromQuery] string id, CancellationToken ct)
    {
        id = (id ?? "").Trim();
        if (kind == "product")
        {
            if (!long.TryParse(id, out var pid) || !await _access.HasProductPermissionAsync(pid, "productLineageRead", User, ct)) return StatusCode(403, new { message = "You can't see this product's lineage." });
        }
        else if (kind == "table")
        {
            if (id.StartsWith("Table/")) id = id[6..];
            var reason = await _tables.DenyReasonAsync(id, "repositoryLineageRead", User, ct);
            if (reason != null) return StatusCode(403, new { message = reason });
        }
        else return BadRequest(new { message = "kind must be product or table." });
        return Ok(await _links.UsageAsync(_user.CompanyId, _user.UserId, User, kind, id, ct));
    }
}
