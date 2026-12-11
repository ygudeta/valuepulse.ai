using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Mcp;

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
    public async Task<IActionResult> List(CancellationToken ct) => Ok((await _approvals.ListAsync(ct)).Select(Shape));

    [HttpPost("{id}/approve")]
    public Task<IActionResult> Approve(string id, [FromBody] DecisionInput? body, CancellationToken ct) => Decide(id, true, body, ct);

    [HttpPost("{id}/reject")]
    public Task<IActionResult> Reject(string id, [FromBody] DecisionInput? body, CancellationToken ct) => Decide(id, false, body, ct);

    private async Task<IActionResult> Decide(string id, bool approve, DecisionInput? body, CancellationToken ct)
    {
        // an API token for an integration (service principal) cannot approve what its own client asked for
        var viaIntegration = User.FindFirst("principal_type")?.Value == "service";
        try { return Ok(Shape(await _approvals.DecideAsync(id, approve, viaIntegration, body?.Note, ct))); }
        catch (McpApprovalException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }
}
