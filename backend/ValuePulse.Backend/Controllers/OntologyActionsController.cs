using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Ontology actions: define them (product owners), request one on a row (people who can read the data), approve,
/// decline or undo (product owners).</summary>
[ApiController]
[Authorize]
public sealed class OntologyActionsController : ControllerBase
{
    private readonly OntologyActionService _actions;
    private readonly IResourceAccessEvaluator _access;

    public OntologyActionsController(OntologyActionService actions, IResourceAccessEvaluator access)
    {
        _actions = actions; _access = access;
    }

    [HttpGet("/products/{id:long}/ontology/actions")]
    public Task<IActionResult> List(long id, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _actions.ListAsync(id, ct)));

    [HttpPut("/products/{id:long}/ontology/actions")]
    public Task<IActionResult> Save(long id, [FromBody] OntologyActionsSaveRequest request, [FromServices] OntologyEditService edits, CancellationToken ct) =>
        Guard(id, "productUpdate", async () =>
        {
            try { return Ok(await edits.SaveActionsAsync(id, request, ct)); }
            catch (OntologyEditException ex) { return StatusCode(ex.Status, new { message = ex.Message, details = ex.Details }); }
        });

    [HttpPost("/products/{id:long}/ontology/actions/{actionId}/run")]
    public Task<IActionResult> Run(long id, string actionId, [FromBody] ActionRunRequest request, CancellationToken ct) =>
        Guard(id, "productQuery", async () =>
        {
            var run = await _actions.RequestAsync(id, actionId, request, ct);
            // an agent's audit row names the action it requested
            if (AgentActionScope.Current is { } audit) audit.ResourceName ??= run.ActionName;
            return Ok(run);
        });

    [HttpPost("/products/{id:long}/ontology/action-runs/{run}/approve")]
    public Task<IActionResult> Approve(long id, string run, [FromBody] ActionDecision d, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _actions.ApproveAsync(id, run, d ?? new(), ct)));

    [HttpPost("/products/{id:long}/ontology/action-runs/{run}/reject")]
    public Task<IActionResult> Reject(long id, string run, [FromBody] ActionDecision d, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _actions.RejectAsync(id, run, d ?? new(), ct)));

    [HttpPost("/products/{id:long}/ontology/action-runs/{run}/undo")]
    public Task<IActionResult> Undo(long id, string run, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _actions.UndoAsync(id, run, ct)));

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try { return await action(); }
        catch (ActionException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }
}
