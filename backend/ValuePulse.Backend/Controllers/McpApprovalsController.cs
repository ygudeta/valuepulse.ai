using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The owner's side of the MCP build tools: items an outside AI client asked to share wait here. Approving applies
/// exactly the recorded change; rejecting or letting it expire applies nothing.
/// </summary>
[ApiController]
[Authorize]
[Route("mcp-approvals")]
public sealed class McpApprovalsController : ControllerBase
{
    private readonly McpApprovalService _approvals;
    public McpApprovalsController(McpApprovalService approvals) => _approvals = approvals;

    public sealed class DecisionInput { public string? Note { get; set; } }

    private static object Shape(McpPendingDoc d) => new
    {
        id = d.Key, kind = d.Kind, d.ResourceId, d.ResourceName, d.ProductId, d.Change, d.Status, d.RequestedAt, d.ExpiresAt, d.DecidedAt,
        url = OntologyMcpController.UrlFor(d.Kind == "dashboard_share" ? "dashboard" : "document", d.ResourceId),
    };

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int limit = MaxList, CancellationToken ct = default) =>
        Ok((await _approvals.ListAsync(ct)).Take(Math.Clamp(limit, 1, MaxList)).Select(Shape));

    /// <summary>The most requests one call returns (a missing or huge limit gets this many).</summary>
    public const int MaxList = 200;

    // Deciding needs the person's own signed-in app session (the cookie). Bearer tokens (what MCP clients and
    // integrations hold) are never accepted here, so a client can't approve what it asked for.
    [HttpPost("{id}/approve")]
    [Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
    public Task<IActionResult> Approve(string id, [FromBody] DecisionInput? body, CancellationToken ct) => Decide(id, true, body, ct);

    [HttpPost("{id}/reject")]
    [Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
    public Task<IActionResult> Reject(string id, [FromBody] DecisionInput? body, CancellationToken ct) => Decide(id, false, body, ct);

    /// <summary>True only for a person's cookie session: not a bearer token, not a service principal.</summary>
    public static bool IsAppSession(HttpRequest request, System.Security.Claims.ClaimsPrincipal user) =>
        string.IsNullOrEmpty(request.Headers.Authorization.ToString())
        && user.Identity?.AuthenticationType == CookieAuthenticationDefaults.AuthenticationScheme
        && user.FindFirst("principal_type")?.Value == "user";

    private async Task<IActionResult> Decide(string id, bool approve, DecisionInput? body, CancellationToken ct)
    {
        var viaIntegration = !IsAppSession(Request, User);
        try
        {
            // sharing a file takes the same role permission here as in WorkIQ itself
            if (approve && !viaIntegration && !JwtScopeClaims.HasScope(User, "workiq", "workiqFileShare")
                && (await _approvals.GetAsync(id)).Kind == "document_share")
                return StatusCode(403, new { message = "Your role doesn't allow sharing files with people, so nothing was shared. You can reject this request, or ask an admin to update your role." });
            return Ok(Shape(await _approvals.DecideAsync(id, approve, viaIntegration, body?.Note, ct)));
        }
        catch (McpApprovalException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }
}
