using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Platform;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>The servers the platform runs on (Connections page): what each module uses and whether it answers.</summary>
[ApiController]
[Authorize]
public sealed class PlatformController : ControllerBase
{
    /// <summary>Platform services grouped by module, checked live. Addresses only, never credentials.</summary>
    [HttpGet("/platform/services")]
    public async Task<IActionResult> Services([FromServices] PlatformServicesService services, CancellationToken ct)
    {
        if (!JwtScopeClaims.HasScope(User, "connections", "connectionsList") && !JwtScopeClaims.HasScope(User, "company", "companyUpdate"))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to see the platform's servers." });
        return Ok(new { checkedAt = DateTime.UtcNow, groups = await services.ListAsync(ct) });
    }
}
