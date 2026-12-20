using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SharedObjects;

namespace ValuePulse.Backend.API.Controllers;

public sealed class SharedObjectInput
{
    public string? Name { get; set; }
    public List<SoSideInput>? Sides { get; set; }
    public string? PreviewToken { get; set; }
}

/// <summary>
/// Shared business objects across data products. Reading the links of a product needs its ontology read right; picking
/// products, previewing and saving need update rights (owner) on every product named, checked before anything is read.
/// A link never grants access: questions run on each product as the person asking.
/// </summary>
[ApiController]
[Authorize]
public sealed class SharedObjectsController : ControllerBase
{
    private readonly SharedObjectService _service;
    private readonly IResourceAccessEvaluator _access;

    public SharedObjectsController(SharedObjectService service, IResourceAccessEvaluator access) { _service = service; _access = access; }

    private async Task<IActionResult> Run(Func<Task<object>> action)
    {
        try { return Ok(await action()); }
        catch (SharedObjectException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet("/products/{id:long}/shared-objects")]
    public async Task<IActionResult> List(long id, CancellationToken ct)
    {
        if (!await _access.HasProductPermissionAsync(id, "productOntologyRead", User, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        return await Run(async () => await _service.ListForProductAsync(id, User, ct));
    }

    [HttpGet("/shared-objects/products")]
    public Task<IActionResult> Products(CancellationToken ct) => Run(async () => await _service.CandidatesAsync(User, ct));

    [HttpGet("/shared-objects/products/{id:long}/entities")]
    public Task<IActionResult> Entities(long id, CancellationToken ct) => Run(async () => await _service.EntitiesAsync(id, User, ct));

    [HttpPost("/shared-objects/preview")]
    public Task<IActionResult> Preview([FromBody] SharedObjectInput input, CancellationToken ct) =>
        Run(async () => await _service.PreviewAsync(input?.Sides, User, ct));

    [HttpPost("/shared-objects")]
    public Task<IActionResult> Save([FromBody] SharedObjectInput input, CancellationToken ct) =>
        Run(async () => await _service.SaveAsync(input?.Name, input?.Sides, input?.PreviewToken, User, ct));
}
