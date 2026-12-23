using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Company-wide governance switches (Governance page). Reading needs the governance page; changing also needs role administration.</summary>
[ApiController]
[GovernanceSettingsUnavailableFilter]
[ValuePulse.Backend.API.Services.ResourceGrants.AuditChanges("Governance")]
[Route("governance/settings")]
public sealed class GovernanceSettingsController : ControllerBase
{
    private readonly GovernanceSettingsService _settings;
    private readonly ICurrentUserContext _current;

    public GovernanceSettingsController(GovernanceSettingsService settings, ICurrentUserContext current) { _settings = settings; _current = current; }

    public sealed record SettingsPayload(string AccessDefault);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        if (!JwtScopeClaims.HasScope(User, "governance", "governancePage")) return StatusCode(403, new { message = "You don't have access to governance settings." });
        var d = await _settings.GetAsync(_current.CompanyId);
        return Ok(new { accessDefault = d.AccessDefault, updatedBy = d.UpdatedBy, updatedAt = d.UpdatedAt });
    }

    /// <summary>accessDefault: "open" (resources nobody restricted are open to every role with the area's permission) or "closed" (owner and access managers only).</summary>
    [HttpPut]
    public async Task<IActionResult> Put([FromBody] SettingsPayload payload)
    {
        if (!JwtScopeClaims.HasScope(User, "governance", "governancePage") || !JwtScopeClaims.HasScope(User, "roles", "roleUpdate"))
            return StatusCode(403, new { message = "Only governance administrators can change the access default." });
        if (payload.AccessDefault is not ("open" or "closed")) return BadRequest(new { message = "accessDefault is open or closed." });
        // name the audit row (the route has no id, so it read "-")
        HttpContext.Items[AuditChangesFilter.AuditIdItem] = "settings";
        HttpContext.Items[AuditChangesFilter.AuditNameItem] = "Governance settings";
        var d = await _settings.SaveAsync(_current.CompanyId, payload.AccessDefault, User.Identity?.Name);
        return Ok(new { accessDefault = d.AccessDefault, updatedBy = d.UpdatedBy, updatedAt = d.UpdatedAt });
    }
}
