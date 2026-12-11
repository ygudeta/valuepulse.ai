using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Platform;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>The servers the platform runs on (Connections page): what each module uses and whether it answers.</summary>
[ApiController]
/// <summary>Platform infrastructure is the operator's, not a tenant's: back-office admins only.</summary>
[Authorize(Policy = "BackofficeAdmin")]
public sealed class PlatformController : ControllerBase
{
    /// <summary>Platform services grouped by module, checked live. Addresses only, never credentials.</summary>
    [HttpGet("/platform/services")]
    public async Task<IActionResult> Services([FromServices] PlatformServicesService services, CancellationToken ct)
    {
        return Ok(new { checkedAt = DateTime.UtcNow, groups = await services.ListAsync(ct) });
    }
}
