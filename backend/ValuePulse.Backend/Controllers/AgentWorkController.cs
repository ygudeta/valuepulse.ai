using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkTracker;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Read APIs of the agent profile and the "Agent work" dashboard.</summary>
[ApiController]
[Authorize]
[Route("work-tracker")]
[WorkTrackerBadRequest]
public sealed class AgentWorkController(AgentWorkService agentWork, WorkTrackerService work, ICurrentUserContext current) : ControllerBase
{
    private async Task<IActionResult> Run(Func<WorkActor, Task<object>> what, CancellationToken ct)
    {
        try
        {
            var actor = await work.ActorAsync(User, current.CompanyId, current.UserId,
                Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);
            return Ok(await what(actor));
        }
        catch (WorkTrackerException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }

    [HttpGet("agent-work")]
    public Task<IActionResult> Dashboard([FromQuery] int weeks, [FromQuery] string? team, [FromQuery] string? who, [FromQuery] long? agent, CancellationToken ct) =>
        Run(a => agentWork.DashboardAsync(a, weeks, team, who, agent, ct), ct);

    [HttpGet("agents/{userId:long}")]
    public Task<IActionResult> Profile(long userId, [FromQuery] int? days, CancellationToken ct) =>
        Run(a => agentWork.ProfileAsync(a, userId, days ?? 30, ct), ct);
}
