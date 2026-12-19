using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Import;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Import a zip of HTML or Markdown pages into a wiki space: preview first, then import, then undo if needed.</summary>
[ApiController]
[Authorize]
[WorkIqScope("workiqAccess")]
public sealed class WikiImportController(ImportService import, ICurrentUserContext user) : ControllerBase
{
    private bool Admin => JwtScopeClaims.HasScope(User, "company", "companyUpdate");

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (ImportRefusedException ex) { return BadRequest(new { message = ex.Message }); }
        catch (ImportNotFoundException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("wiki/spaces/{id:long}/import/preview")]
    [RequestSizeLimit(30 << 20)]
    [RequestFormLimits(MultipartBodyLengthLimit = 30 << 20)]
    public Task<ActionResult> Preview(long id, IFormFile? file, CancellationToken ct) => Run(async () =>
    {
        if (file == null || file.Length == 0) throw new ImportRefusedException("Choose a zip file to import.");
        if (file.Length > ZipLimits.Default.MaxUploadBytes) throw new ImportRefusedException($"That file is larger than {ZipLimits.Default.MaxUploadBytes >> 20} MB. {ZipLimits.Default.Describe()}");
        await using var s = file.OpenReadStream();
        return await import.WikiPreviewAsync(user.CompanyId, user.UserId, Admin, id, s, file.FileName, ct);
    });

    [HttpPost("wiki/import/{runId:guid}/commit")]
    public Task<ActionResult> Commit(Guid runId, CancellationToken ct) => Run(() => import.WikiCommitAsync(user.CompanyId, user.UserId, Admin, runId, ct));

    [HttpGet("wiki/import/{runId:guid}")]
    public Task<ActionResult> Status(Guid runId, CancellationToken ct) => Run(() => import.WikiRunAsync(user.CompanyId, user.UserId, Admin, runId, ct));

    [HttpGet("wiki/spaces/{id:long}/imports")]
    public Task<ActionResult> List(long id, CancellationToken ct) => Run(() => import.WikiListAsync(user.CompanyId, user.UserId, Admin, id, ct));

    [HttpPost("wiki/import/{runId:guid}/undo")]
    public Task<ActionResult> Undo(Guid runId, CancellationToken ct) => Run(() => import.WikiUndoAsync(user.CompanyId, user.UserId, Admin, runId, ct));
}

/// <summary>Import work items from a CSV into a project: map columns, preview every row, import, undo.</summary>
[ApiController]
[Authorize]
[Route("work-tracker")]
[WorkTrackerBadRequest]
public sealed class WorkImportController(ImportService import, WorkTrackerService work, ICurrentUserContext current) : ControllerBase
{
    private Task<WorkActor> Me(CancellationToken ct) => work.ActorAsync(User, current.CompanyId, current.UserId,
        Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);

    private async Task<IActionResult> Run<T>(Func<WorkActor, Task<T>> what, CancellationToken ct)
    {
        try { return Ok(await what(await Me(ct))); }
        catch (WorkTrackerException e) { return StatusCode(e.Status, new { message = e.Message }); }
        catch (ImportRefusedException e) { return BadRequest(new { message = e.Message }); }
        catch (ImportNotFoundException e) { return NotFound(new { message = e.Message }); }
        catch (Exception e) when (WorkTrackerException.From(e) != null) { var r = work.Refuse(e); return StatusCode(r.Status, new { message = r.Message }); }
    }

    [HttpPost("projects/{id:long}/import")]
    [RequestSizeLimit(8 << 20)]
    [RequestFormLimits(MultipartBodyLengthLimit = 8 << 20)]
    public Task<IActionResult> Upload(long id, IFormFile? file, CancellationToken ct) => Run(async a =>
    {
        // the refusal for a person without rights comes before the file is read
        await work.RequireImportAsync(a, id, ct);
        if (file == null || file.Length == 0) throw new ImportRefusedException("Choose a CSV file to import.");
        if (file.Length > ImportCsv.MaxBytes) throw new ImportRefusedException($"That file is larger than {ImportCsv.MaxBytes >> 20} MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        return await import.WorkUploadAsync(a, id, ms.ToArray(), file.FileName, ct);
    }, ct);

    [HttpPost("import/{runId:guid}/preview")]
    public Task<IActionResult> Preview(Guid runId, [FromBody] WorkMapping? mapping, CancellationToken ct) => Run(a => import.WorkPreviewAsync(a, runId, mapping, ct), ct);

    [HttpPost("import/{runId:guid}/commit")]
    public Task<IActionResult> Commit(Guid runId, CancellationToken ct) => Run(a => import.WorkCommitAsync(a, runId, ct), ct);

    [HttpGet("import/{runId:guid}")]
    public Task<IActionResult> Status(Guid runId, CancellationToken ct) => Run(a => import.WorkRunAsync(a, runId, ct), ct);

    [HttpGet("projects/{id:long}/imports")]
    public Task<IActionResult> List(long id, CancellationToken ct) => Run(a => import.WorkListAsync(a, id, ct), ct);

    [HttpPost("import/{runId:guid}/undo")]
    public Task<IActionResult> Undo(Guid runId, CancellationToken ct) => Run(a => import.WorkUndoAsync(a, runId, ct), ct);

    /// <summary>The per-row report as a CSV file; formula-like cells carry a leading apostrophe so a spreadsheet never runs them.</summary>
    [HttpGet("import/{runId:guid}/report.csv")]
    public async Task<IActionResult> Report(Guid runId, CancellationToken ct)
    {
        try
        {
            var csv = await import.WorkReportCsvAsync(await Me(ct), runId, ct);
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", "import-report.csv");
        }
        catch (WorkTrackerException e) { return StatusCode(e.Status, new { message = e.Message }); }
        catch (ImportNotFoundException e) { return NotFound(new { message = e.Message }); }
    }
}
