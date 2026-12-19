using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

public sealed class BranchStartInput { public string? Name { get; set; } }
public sealed class BranchProposeInput { public string? Note { get; set; } }
public sealed class BranchReviewInput { public string? Action { get; set; } public string? Text { get; set; } }
public sealed class VersionRestoreInput { public string? Reason { get; set; } }

/// <summary>
/// Ontology versions and branches. Anyone who can read the ontology sees branches and versions; editing a branch and
/// proposing need product update; approving, merging and restoring need product certify (manage rights). The live
/// ontology is only written by Merge and Restore.
/// </summary>
[ApiController]
[Authorize]
public sealed class OntologyBranchesController : ControllerBase
{
    private readonly OntologyBranchService _branches;
    private readonly OntologyEditService _edits;
    private readonly IResourceAccessEvaluator _access;

    public OntologyBranchesController(OntologyBranchService branches, OntologyEditService edits, IResourceAccessEvaluator access)
    { _branches = branches; _edits = edits; _access = access; }

    private async Task<IActionResult> Guard(long productId, string permission, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasProductPermissionAsync(productId, permission, User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = permission == "productCertify" ? "You need manage rights on this product to do this." : "You don't have permission to do this." });
        try { return await action(); }
        catch (OntologyEditException ex) { return StatusCode(ex.Status, new { message = ex.Message, details = ex.Details }); }
    }

    [HttpGet("/products/{id:long}/ontology/branches")]
    public Task<IActionResult> List(long id, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.ListAsync(id, ct)));

    [HttpPost("/products/{id:long}/ontology/branches")]
    public Task<IActionResult> Start(long id, [FromBody] BranchStartInput input, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _branches.StartAsync(id, input?.Name, ct)));

    /// <summary>One level only: a branch cannot have branches.</summary>
    [HttpPost("/products/{id:long}/ontology/branches/{branchId:long}/branches")]
    public Task<IActionResult> StartFromBranch(long id, long branchId) =>
        Guard(id, "productUpdate", () => Task.FromResult<IActionResult>(
            StatusCode(StatusCodes.Status409Conflict, new { message = "A branch cannot be started from a branch. Merge or close this one first." })));

    [HttpGet("/products/{id:long}/ontology/branches/{branchId:long}")]
    public Task<IActionResult> Detail(long id, long branchId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.DetailAsync(id, branchId, ct)));

    [HttpGet("/products/{id:long}/ontology/branches/{branchId:long}/graph")]
    public Task<IActionResult> Graph(long id, long branchId, [FromServices] ValuePulse.Backend.API.Service.OntologyGrounding grounding, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.GraphAsync(id, branchId, grounding, ct)));

    /// <summary>The branch's action types, in the shape the Actions panel reads (no runs: nothing runs on a branch).</summary>
    [HttpGet("/products/{id:long}/ontology/branches/{branchId:long}/actions")]
    public Task<IActionResult> Actions(long id, long branchId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () =>
        {
            var b = await _branches.GetAsync(id, branchId, ct);
            return Ok(new { version = b.WorkVersion, actions = OntologyBranchService.Read(b.ContentJson).Actions, runs = Array.Empty<object>() });
        });

    [HttpGet("/products/{id:long}/ontology/branches/{branchId:long}/compare")]
    public Task<IActionResult> Compare(long id, long branchId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.CompareAsync(id, branchId, ct)));

    [HttpGet("/products/{id:long}/ontology/branches/{branchId:long}/impact")]
    public Task<IActionResult> Impact(long id, long branchId, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.ImpactAsync(id, branchId, ct)));

    // ---- edits on the branch (same checks and shapes as the live edit endpoints)

    [HttpPut("/products/{id:long}/ontology/branches/{branchId:long}/ontology")]
    public Task<IActionResult> Save(long id, long branchId, [FromBody] OntologySaveRequest request, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => { _edits.Branch = await _branches.GetAsync(id, branchId, ct); return Ok(await _edits.SaveAsync(id, request, ct)); });

    [HttpPut("/products/{id:long}/ontology/branches/{branchId:long}/actions")]
    public Task<IActionResult> SaveActions(long id, long branchId, [FromBody] OntologyActionsSaveRequest request, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => { _edits.Branch = await _branches.GetAsync(id, branchId, ct); return Ok(await _edits.SaveActionsAsync(id, request, ct)); });

    [HttpPut("/products/{id:long}/ontology/branches/{branchId:long}/rules")]
    public Task<IActionResult> SaveRules(long id, long branchId, [FromBody] OntologyRulesSaveRequest request, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => { _edits.Branch = await _branches.GetAsync(id, branchId, ct); return Ok(await _edits.SaveRulesAsync(id, request, ct)); });

    // ---- proposal, review, merge

    [HttpPost("/products/{id:long}/ontology/branches/{branchId:long}/propose")]
    public Task<IActionResult> Propose(long id, long branchId, [FromBody] BranchProposeInput input, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => Ok(await _branches.ProposeAsync(id, branchId, input?.Note, ct)));

    [HttpPost("/products/{id:long}/ontology/branches/{branchId:long}/review")]
    public Task<IActionResult> Review(long id, long branchId, [FromBody] BranchReviewInput input, CancellationToken ct) =>
        Guard(id, "productCertify", async () => Ok(await _branches.ReviewAsync(id, branchId, input?.Action, input?.Text, ct)));

    [HttpPost("/products/{id:long}/ontology/branches/{branchId:long}/merge")]
    public Task<IActionResult> Merge(long id, long branchId, [FromBody] MergeRequest input, [FromServices] ValuePulse.Backend.API.Service.OntologyGrounding grounding, CancellationToken ct) =>
        Guard(id, "productCertify", async () => Ok(await _branches.MergeAsync(id, branchId, input ?? new(), ct, grounding)));

    [HttpPost("/products/{id:long}/ontology/branches/{branchId:long}/close")]
    public Task<IActionResult> Close(long id, long branchId, CancellationToken ct) =>
        Guard(id, "productUpdate", async () => { await _branches.CloseAsync(id, branchId, ct); return Ok(new { closed = true }); });

    // ---- versions

    [HttpGet("/products/{id:long}/ontology/versions")]
    public Task<IActionResult> Versions(long id, CancellationToken ct) =>
        Guard(id, "productOntologyRead", async () => Ok(await _branches.VersionsAsync(id, ct)));

    [HttpPost("/products/{id:long}/ontology/versions/{version:int}/restore")]
    public Task<IActionResult> Restore(long id, int version, [FromBody] VersionRestoreInput input, CancellationToken ct) =>
        Guard(id, "productCertify", async () => Ok(await _branches.RestoreAsync(id, version, input?.Reason, ct)));
}
