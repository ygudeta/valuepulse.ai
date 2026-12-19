using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SystemHealth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Admin, System health. The same permission as AI Models and AI usage (no new permission). Read-only: it reports and
/// re-checks, it never changes a setting or restarts anything. Only fixed plain causes leave the server.
/// </summary>
[ApiController]
[Route("system/health")]
public sealed class SystemHealthController : ControllerBase
{
    private readonly SystemHealthService _health;
    private readonly ICurrentUserContext _me;
    private readonly AccessEventLog _audit;

    public SystemHealthController(SystemHealthService health, ICurrentUserContext me, AccessEventLog audit)
    {
        _health = health; _me = me; _audit = audit;
    }

    public sealed record CheckRequest(string? Key);

    private bool Allowed => JwtScopeClaims.HasScope(User, "aimodels", "aimodelsList");

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!Allowed) return StatusCode(403, new { message = "You don't have access to System health." });
        return Ok(await _health.ReportAsync(_me.CompanyId, ct));
    }

    [HttpPost("check")]
    public async Task<IActionResult> Check([FromBody] CheckRequest request, CancellationToken ct)
    {
        if (!Allowed) return StatusCode(403, new { message = "You don't have access to System health." });
        if (string.IsNullOrWhiteSpace(request?.Key) || request.Key.Length > 200) return BadRequest(new { message = "Say which row to check." });
        var row = await _health.CheckNowAsync(_me.CompanyId, request.Key, ct);
        if (row == null) return NotFound(new { message = "That row is not on this page." });
        await _audit.WriteAsync(_me.CompanyId, "company", _me.CompanyId.ToString(), _me.UserId, "health.check", true, "system-health", detail: row.Key, ct: ct);
        return Ok(row);
    }
}
