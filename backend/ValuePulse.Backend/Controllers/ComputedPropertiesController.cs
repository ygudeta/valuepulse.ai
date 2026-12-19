using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.API.Controllers;

public sealed class ComputedDraftRequest { public string Sentence { get; set; } = ""; }

/// <summary>
/// Computed properties and business rules on an ontology entity: draft from a sentence, preview, check against a direct count,
/// save (cycles and type errors refused with a plain message), and the reason for one object. Reading follows the ontology's
/// visibility rules; changing needs the same permission as editing the ontology.
/// </summary>
[ApiController]
[Authorize]
public sealed class ComputedPropertiesController : ControllerBase
{
    private readonly IComputedQueries _computed;
    private readonly OntologyEditService _edits;
    private readonly IResourceAccessEvaluator _access;

    public ComputedPropertiesController(IOntologyGraphExplorerService explorer, OntologyEditService edits, IResourceAccessEvaluator access)
    {
        _computed = (IComputedQueries)explorer; _edits = edits; _access = access;
    }

    [HttpGet("/products/{id:long}/ontology/computed/{entity}")]
    public Task<IActionResult> List(long id, string entity) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var canEdit = await _access.HasProductPermissionAsync(id, "productUpdate", User);
            var list = await _computed.ComputedListAsync(id.ToString(), entity, canEdit);
            return Ok(new { list.EntityId, list.EntityName, list.Rules, canEdit });
        });

    [HttpGet("/products/{id:long}/ontology/computed/{entity}/why")]
    public Task<IActionResult> Why(long id, string entity, [FromQuery] string rule, [FromQuery] string key) =>
        Guard(id, "productOntologyRead", async () => Ok(await _computed.ComputedExplainAsync(id.ToString(), entity, rule ?? "", key ?? "")));

    [HttpPost("/products/{id:long}/ontology/computed/{entity}/draft")]
    public Task<IActionResult> Draft(long id, string entity, [FromBody] ComputedDraftRequest body, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _computed.ComputedDraftAsync(id.ToString(), entity, body?.Sentence ?? "", ct)));

    [HttpPost("/products/{id:long}/ontology/computed/{entity}/preview")]
    public Task<IActionResult> Preview(long id, string entity, [FromBody] ComputedProperty rule) =>
        Guard(id, "productUpdate", async () => Ok(await _computed.ComputedPreviewAsync(id.ToString(), entity, rule ?? new())));

    [HttpPost("/products/{id:long}/ontology/computed/{entity}/check")]
    public Task<IActionResult> Check(long id, string entity, [FromBody] ComputedProperty rule) =>
        Guard(id, "productUpdate", async () => Ok(await _computed.ComputedCheckAsync(id.ToString(), entity, rule ?? new())));

    [HttpPost("/products/{id:long}/ontology/computed/{entity}")]
    public Task<IActionResult> Save(long id, string entity, [FromBody] ComputedProperty rule, CancellationToken ct) =>
        Guard(id, "productUpdate", async () =>
        {
            var (clean, sql, entityId) = await _computed.ComputedValidateAsync(id.ToString(), entity, rule ?? new());
            await _edits.SaveComputedAsync(id, entityId, clean, null, ct);
            return Ok(new { rule = clean, sql });
        });

    [HttpDelete("/products/{id:long}/ontology/computed/{entity}/{ruleId}")]
    public Task<IActionResult> Delete(long id, string entity, string ruleId, CancellationToken ct) =>
        Guard(id, "productUpdate", async () =>
        {
            var (entityId, rule) = await _computed.ComputedForRemovalAsync(id.ToString(), entity, ruleId);
            await _edits.SaveComputedAsync(id, entityId, null, rule.Id, ct);
            return NoContent();
        });

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try { return await action(); }
        catch (ExploreException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (OntologyEditException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
