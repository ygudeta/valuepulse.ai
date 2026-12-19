using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.AppBuilder;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Apps on a data product's ontology. Building (draft, publish, restore, share, delete) needs the product's edit permission; opening a
/// published app needs read access to the product's ontology AND the app being shared with you; running an action needs the same
/// permission as running it anywhere else. Losing read access to the product ends access to its apps at once.
/// </summary>
[ApiController]
[Authorize]
public sealed class AppBuilderController : ControllerBase
{
    private readonly AppBuilderService _apps;
    private readonly IResourceAccessEvaluator _access;

    public AppBuilderController(AppBuilderService apps, IResourceAccessEvaluator access) { _apps = apps; _access = access; }

    private const string Read = "productOntologyRead", Edit = "productUpdate", Query = "productQuery";
    private Task<bool> Can(long id, string permission) => _access.HasProductPermissionAsync(id, permission, User);

    /// <summary>What the caller may do on the product, asked fresh on every request; the service applies the one app access rule to it.</summary>
    private async Task<AppCaller> Caller(long id) => new(await Can(id, Read), await Can(id, Edit), await Can(id, Query));

    [HttpGet("/products/{id:long}/apps")]
    public Task<IActionResult> List(long id, CancellationToken ct) => Guard(id, Read, async () => Ok(await _apps.ListAsync(id, await Caller(id), ct)));

    [HttpGet("/products/{id:long}/apps/options")]
    public Task<IActionResult> Options(long id, [FromQuery] string entity, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.OptionsAsync(id, entity ?? "", ct)));

    [HttpGet("/products/{id:long}/apps/suggest")]
    public Task<IActionResult> Suggest(long id, [FromQuery] string entity, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.SuggestAsync(id, entity ?? "", ct)));

    /// <summary>"Describe your app": a proposal only, nothing is saved.</summary>
    [HttpPost("/products/{id:long}/apps/describe")]
    public Task<IActionResult> Describe(long id, [FromBody] AppDescribeRequest request, CancellationToken ct) =>
        Guard(id, Edit, async () => Ok(await _apps.DescribeAsync(id, request ?? new(), ct)));

    [HttpPost("/products/{id:long}/apps")]
    public Task<IActionResult> Create(long id, [FromBody] AppSaveRequest request, CancellationToken ct) =>
        Guard(id, Edit, async () => Ok(await _apps.CreateAsync(id, request ?? new(), ct)));

    [HttpGet("/products/{id:long}/apps/{appId:long}/draft")]
    public Task<IActionResult> Draft(long id, long appId, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.DraftOfAsync(id, appId, ct)));

    [HttpPut("/products/{id:long}/apps/{appId:long}")]
    public Task<IActionResult> Update(long id, long appId, [FromBody] AppSaveRequest request, CancellationToken ct) =>
        Guard(id, Edit, async () => Ok(await _apps.UpdateAsync(id, appId, request ?? new(), ct)));

    [HttpDelete("/products/{id:long}/apps/{appId:long}")]
    public Task<IActionResult> Delete(long id, long appId, CancellationToken ct) =>
        Guard(id, Edit, async () => { await _apps.DeleteAsync(id, appId, ct); return NoContent(); });

    [HttpPost("/products/{id:long}/apps/{appId:long}/publish")]
    public Task<IActionResult> Publish(long id, long appId, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.PublishAsync(id, appId, ct)));

    [HttpGet("/products/{id:long}/apps/{appId:long}/versions")]
    public Task<IActionResult> Versions(long id, long appId, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.VersionsAsync(id, appId, ct)));

    [HttpPost("/products/{id:long}/apps/{appId:long}/versions/{number:int}/restore")]
    public Task<IActionResult> Restore(long id, long appId, int number, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.RestoreAsync(id, appId, number, ct)));

    [HttpGet("/products/{id:long}/apps/{appId:long}/candidates")]
    public Task<IActionResult> Candidates(long id, long appId, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.CandidatesAsync(id, appId, await Caller(id), ct)));

    [HttpGet("/products/{id:long}/apps/{appId:long}/shares")]
    public Task<IActionResult> Shares(long id, long appId, CancellationToken ct) => Guard(id, Edit, async () => Ok(await _apps.SharesAsync(id, appId, await Caller(id), ct)));

    [HttpPost("/products/{id:long}/apps/{appId:long}/share")]
    public Task<IActionResult> Share(long id, long appId, [FromBody] AppShareRequest request, CancellationToken ct) =>
        Guard(id, Edit, async () => Ok(await _apps.ShareAsync(id, appId, request ?? new(), await Caller(id), ct)));

    [HttpDelete("/products/{id:long}/apps/{appId:long}/share/{userId:long}")]
    public Task<IActionResult> Unshare(long id, long appId, long userId, CancellationToken ct) =>
        Guard(id, Edit, async () => { await _apps.UnshareAsync(id, appId, userId, await Caller(id), ct); return NoContent(); });

    /// <summary>Open an app: the published copy (or, for builders, the draft with preview=true, optionally viewAs another person).</summary>
    [HttpGet("/products/{id:long}/apps/{appId:long}")]
    public Task<IActionResult> Open(long id, long appId, [FromQuery] bool preview, [FromQuery] long? viewAs, CancellationToken ct) =>
        Guard(id, Read, async () => Ok(await _apps.OpenAsync(id, appId, preview, viewAs, await Caller(id), ct)));

    [HttpPost("/products/{id:long}/apps/{appId:long}/blocks/{blockId}/data")]
    public Task<IActionResult> Block(long id, long appId, string blockId, [FromBody] AppBlockRequest request, CancellationToken ct) =>
        Guard(id, Read, async () => Ok(await _apps.BlockAsync(id, appId, blockId, request ?? new(), await Caller(id), ct)));

    /// <summary>Runs an app's action button: needs app access (as Open) and the action's own permission (productQuery), both checked by the service.</summary>
    [HttpPost("/products/{id:long}/apps/{appId:long}/blocks/{blockId}/run")]
    public Task<IActionResult> Run(long id, long appId, string blockId, [FromBody] AppActionRunRequest request, CancellationToken ct) =>
        Guard(id, Read, async () => Ok(await _apps.RunAsync(id, appId, blockId, request ?? new(), await Caller(id), ct)));

    [HttpGet("/products/{id:long}/apps/{appId:long}/history")]
    public Task<IActionResult> History(long id, long appId, CancellationToken ct) =>
        Guard(id, Read, async () => Ok(await _apps.HistoryAsync(id, appId, await Caller(id), ct)));

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await Can(productId, permission))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You don't have permission to do this." });
        try { return await action(); }
        catch (ExploreException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (ActionException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
