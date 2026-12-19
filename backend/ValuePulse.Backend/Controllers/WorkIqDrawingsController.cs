using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

public sealed class WorkIqDocDrawingPayload { public Guid DrawingId { get; set; } }

/// <summary>Drawings, and the pictures of drawings inside documents. Every route runs the file's own access checks.</summary>
[Route("workiq")]
[ApiController]
[Authorize]
[WorkIqScope("workiqAccess")]
[WorkIqUtcDates]
public sealed class WorkIqDrawingsController : ControllerBase
{
    private readonly WorkIqDrawings _drawings;
    private readonly ICurrentUserContext _user;

    public WorkIqDrawingsController(WorkIqDrawings drawings, ICurrentUserContext user) { _drawings = drawings; _user = user; }

    private async Task<ActionResult> Run(Func<Task<ActionResult>> f)
    {
        try { return await f(); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [WorkIqScope("workiqFileCreate")]
    [HttpPost("drawings")]
    [RequestSizeLimit(WorkIqDrawingFile.MaxFileBytes + 1024 * 1024)]
    public Task<ActionResult> Create([FromBody] WorkIqDrawingPayload p, CancellationToken ct) => Run(async () =>
    {
        var d = await _drawings.CreateAsync(_user.CompanyId, _user.UserId, p, ct);
        return StatusCode(201, d);
    });

    [HttpGet("drawings/{id:guid}")]
    public Task<ActionResult> Get(Guid id, CancellationToken ct) => Run(async () => Ok(await _drawings.GetAsync(_user.CompanyId, _user.UserId, id, ct)));

    [HttpPut("drawings/{id:guid}")]
    [RequestSizeLimit(WorkIqDrawingFile.MaxFileBytes + 1024 * 1024)]
    public Task<ActionResult> Update(Guid id, [FromBody] WorkIqDrawingPayload p, CancellationToken ct) =>
        Run(async () => Ok(await _drawings.UpdateAsync(_user.CompanyId, _user.UserId, id, p, ct)));

    [HttpGet("drawings/{id:guid}/export")]
    public Task<ActionResult> Export(Guid id, [FromQuery] string? format, CancellationToken ct) => Run(async () =>
    {
        var (bytes, name, type) = await _drawings.ExportAsync(_user.CompanyId, _user.UserId, id, format, ct);
        // a download, never a page: an SVG opened in the app's origin could otherwise act as the reader
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'; style-src 'unsafe-inline'";
        return File(bytes, type, name);
    });

    [HttpGet("files/{id:guid}/drawings")]
    public Task<ActionResult> InDocument(Guid id, CancellationToken ct) =>
        Run(async () => Ok(await _drawings.InDocumentAsync(_user.CompanyId, _user.UserId, id, ct)));

    [HttpGet("files/{id:guid}/drawings/{drawingId:guid}/image")]
    public Task<ActionResult> Image(Guid id, Guid drawingId, CancellationToken ct) => Run(async () =>
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await _drawings.DocumentImageAsync(_user.CompanyId, _user.UserId, id, drawingId, ct), "image/png");
    });

    [HttpPost("files/{id:guid}/drawings")]
    public Task<ActionResult> Insert(Guid id, [FromBody] WorkIqDocDrawingPayload p, CancellationToken ct) =>
        Run(async () => Ok(await _drawings.PutInDocumentAsync(_user.CompanyId, _user.UserId, id, p.DrawingId, false, ct)));

    [HttpPut("files/{id:guid}/drawings/{drawingId:guid}")]
    public Task<ActionResult> Refresh(Guid id, Guid drawingId, CancellationToken ct) =>
        Run(async () => Ok(await _drawings.PutInDocumentAsync(_user.CompanyId, _user.UserId, id, drawingId, true, ct)));
}
