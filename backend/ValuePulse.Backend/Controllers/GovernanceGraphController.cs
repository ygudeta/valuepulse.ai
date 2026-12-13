using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.GovernanceGraph;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

[ApiController]
[Authorize]
public sealed class GovernanceGraphController : ControllerBase
{
    private readonly GovernanceGraphService _graph;
    private readonly ICurrentUserContext _me;
    private readonly IWebHostEnvironment _env;
    public GovernanceGraphController(GovernanceGraphService graph, ICurrentUserContext me, IWebHostEnvironment env) { _graph = graph; _me = me; _env = env; }

    private bool Admin => JwtScopeClaims.HasScope(User, "governance", "governancePage") && JwtScopeClaims.HasScope(User, "roles", "roleUpdate");

    /// <summary>Is the sidecar up, and when was it last synced (counts and skipped items: admins only).</summary>
    [HttpGet("/governance-graph/status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var last = _graph.LastSync(_me.CompanyId);
        return Ok(new { up = await _graph.IsUpAsync(ct), syncedAt = last?.At, last = Admin ? last : null, rules = Gov.Rules });
    }

    /// <summary>Writes every graph of the caller's own company again.</summary>
    [HttpPost("/governance-graph/rebuild")]
    public async Task<IActionResult> Rebuild(CancellationToken ct)
    {
        if (!Admin) return StatusCode(403, new { message = "Only an admin can rebuild the governance graph." });
        if (!await _graph.IsUpAsync(ct)) return StatusCode(503, new { message = "The graph service is not running." });
        return Ok(await _graph.SyncAsync(_me.CompanyId, true, ct));
    }

    /// <summary>Development only: adds (or removes) the synthetic metadata the governance journey uses.</summary>
    [HttpPost("/governance-graph/demo-seed")]
    public async Task<IActionResult> Seed([FromServices] GovernanceDemoSeed seed, [FromQuery] long product = 295, [FromQuery] long viewer = 13,
        [FromQuery] bool remove = false, CancellationToken ct = default)
    {
        if (!_env.IsDevelopment()) return NotFound();
        if (!Admin) return StatusCode(403, new { message = "Only an admin can add the demo metadata." });
        return Ok(remove ? await seed.RemoveAsync(_me.CompanyId, ct) : await seed.AddAsync(_me.CompanyId, _me.UserId, product, viewer, ct));
    }
}
