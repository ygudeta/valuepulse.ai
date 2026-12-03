using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.OntologyAutomations;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Ontology automations: monitors on an entity's data that alert people and can propose actions. Anyone who can
/// read the ontology sees them and their history; the product's owners set them up and run them.</summary>
[ApiController]
[Authorize]
public sealed class OntologyAutomationsController : ControllerBase
{
    private readonly OntologyAutomationService _automations;
    private readonly IResourceAccessEvaluator _access;

    public OntologyAutomationsController(OntologyAutomationService automations, IResourceAccessEvaluator access)
    {
        _automations = automations; _access = access;
    }

    [HttpGet("/products/{id:long}/ontology/automations")]
    public Task<IActionResult> List(long id, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _automations.ListAsync(id, ct)));

    [HttpPost("/products/{id:long}/ontology/automations")]
    public Task<IActionResult> Create(long id, [FromBody] OntologyAutomationInput body, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _automations.SaveAsync(id, null, body, ct)));

    [HttpPut("/products/{id:long}/ontology/automations/{key}")]
    public Task<IActionResult> Update(long id, string key, [FromBody] OntologyAutomationInput body, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _automations.SaveAsync(id, key, body, ct)));

    [HttpDelete("/products/{id:long}/ontology/automations/{key}")]
    public Task<IActionResult> Delete(long id, string key, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => { await _automations.DeleteAsync(id, key, ct); return NoContent(); });

    [HttpPost("/products/{id:long}/ontology/automations/{key}/run")]
    public Task<IActionResult> Run(long id, string key, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _automations.RunNowAsync(id, key, ct)));

    /// <summary>What a draft would read right now, without saving or alerting anyone.</summary>
    [HttpPost("/products/{id:long}/ontology/automations/preview")]
    public Task<IActionResult> Preview(long id, [FromBody] OntologyAutomationInput body, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _automations.PreviewAsync(id, body, ct)));

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try { return await action(); }
        catch (AutomationException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }
}
