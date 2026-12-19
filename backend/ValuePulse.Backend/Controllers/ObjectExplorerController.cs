using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ObjectExplorer;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The object explorer: object types, search, filters, facets, the object page, saved sets and actions on many objects.
/// Everyone who can read the product's ontology may explore it; what each person sees is decided per property by the
/// ontology's visibility rules, on the server, for every endpoint. Running an action needs the same permission as one run.
/// </summary>
[ApiController]
[Authorize]
public sealed class ObjectExplorerController : ControllerBase
{
    private readonly IObjectExplorerQueries _explorer;
    private readonly ObjectExplorerService _sets;
    private readonly IResourceAccessEvaluator _access;

    public ObjectExplorerController(IObjectExplorerQueries explorer, ObjectExplorerService sets, IResourceAccessEvaluator access)
    {
        _explorer = explorer; _sets = sets; _access = access;
    }

    [HttpGet("/products/{id:long}/ontology/explore/types")]
    public Task<IActionResult> Types(long id) => Guard(id, "productOntologyRead", async () => Ok(await _explorer.ExploreTypesAsync(id.ToString())));

    [HttpGet("/products/{id:long}/ontology/explore/{entity}/meta")]
    public Task<IActionResult> Meta(long id, string entity) => Guard(id, "productOntologyRead", async () => Ok(await _explorer.ExploreMetaAsync(id.ToString(), entity)));

    [HttpPost("/products/{id:long}/ontology/explore/{entity}/query")]
    public Task<IActionResult> Query(long id, string entity, [FromBody] ExploreQuery q) =>
        Guard(id, "productOntologyRead", async () => Ok(await _explorer.ExploreAsync(id.ToString(), entity, q ?? new())));

    [HttpPost("/products/{id:long}/ontology/explore/{entity}/facet/{property}")]
    public Task<IActionResult> Facet(long id, string entity, string property, [FromBody] ExploreQuery q) =>
        Guard(id, "productOntologyRead", async () => Ok(await _explorer.FacetAsync(id.ToString(), entity, property, q ?? new())));

    [HttpGet("/products/{id:long}/ontology/explore/{entity}/objects")]
    public Task<IActionResult> Object(long id, string entity, [FromQuery] string key) =>
        Guard(id, "productOntologyRead", async () => Ok(await _explorer.ObjectAsync(id.ToString(), entity, key ?? "")));

    [HttpPost("/products/{id:long}/ontology/explore/{entity}/run")]
    public Task<IActionResult> Run(long id, string entity, [FromBody] BulkRunRequest request, CancellationToken ct) =>
        Guard(id, "productQuery", async () => Ok(await _sets.RunAsync(id, entity, request, ct)));

    [HttpGet("/products/{id:long}/ontology/explore/sets")]
    public Task<IActionResult> Sets(long id, CancellationToken ct) => Guard(id, "productOntologyRead", async () => Ok(await _sets.ListSetsAsync(id, ct)));

    [HttpPost("/products/{id:long}/ontology/explore/sets")]
    public Task<IActionResult> Save(long id, [FromBody] SavedSetRequest request, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _sets.SaveSetAsync(id, request, ct)));

    [HttpGet("/products/{id:long}/ontology/explore/sets/{setId:long}")]
    public Task<IActionResult> Open(long id, long setId, CancellationToken ct) => Guard(id, "productOntologyRead", async () => Ok(await _sets.OpenSetAsync(id, setId, ct)));

    [HttpDelete("/products/{id:long}/ontology/explore/sets/{setId:long}")]
    public Task<IActionResult> Delete(long id, long setId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => { await _sets.DeleteSetAsync(id, setId, ct); return NoContent(); });

    [HttpPost("/products/{id:long}/ontology/explore/sets/{setId:long}/share")]
    public Task<IActionResult> Share(long id, long setId, [FromBody] SavedSetShareRequest request, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _sets.ShareSetAsync(id, setId, request, ct)));

    [HttpDelete("/products/{id:long}/ontology/explore/sets/{setId:long}/share/{userId:long}")]
    public Task<IActionResult> Unshare(long id, long setId, long userId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => { await _sets.UnshareSetAsync(id, setId, userId, ct); return NoContent(); });

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try { return await action(); }
        catch (ExploreException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (ActionException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
