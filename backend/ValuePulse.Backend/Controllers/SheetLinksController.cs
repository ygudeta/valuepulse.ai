using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

public sealed class SheetLinkSchedulePayload { public string Kind { get; set; } = "off"; }
public sealed class SheetLinkAppliedPayload { public int Version { get; set; } }

/// <summary>Spreadsheet ranges linked to a warehouse query: link, refresh, schedule, lineage.</summary>
[Route("workiq/files/{id:guid}/links")]
[ApiController]
[WorkIqScope("workiqAccess")]
[WorkIqUtcDates]
public class SheetLinksController : ControllerBase
{
    private readonly SheetLinkService _links;
    private readonly ICurrentUserContext _user;
    public SheetLinksController(SheetLinkService links, ICurrentUserContext user) { _links = links; _user = user; }

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (SheetLinkException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (WorkIqException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet]
    public Task<ActionResult> List(Guid id, CancellationToken ct) => Run(async () =>
    {
        await HttpContext.RequestServices.GetRequiredService<WorkIqService>().GetAsync(_user.CompanyId, _user.UserId, id, ct); // must be able to open the file
        return (await _links.ListAsync(_user.CompanyId, id)).Select(_links.View).ToList();
    });

    /// <summary>Who the file is shared with (told to the person before the range is linked).</summary>
    [HttpGet("share-notice")]
    public Task<ActionResult> ShareNotice(Guid id, CancellationToken ct) => Run(() => _links.ShareNoticeAsync(_user.CompanyId, _user.UserId, id, ct));

    [HttpPost]
    public Task<ActionResult> Create(Guid id, [FromBody] SheetLinkCreate p, CancellationToken ct) =>
        Run(() => _links.CreateAsync(_user.CompanyId, _user.UserId, User, id, p, ct));

    /// <summary>The rows stored by the latest run (what a scheduled refresh left for the sheet).</summary>
    [HttpGet("{key}/data")]
    public Task<ActionResult> Data(Guid id, string key, CancellationToken ct) => Run(async () =>
    {
        await HttpContext.RequestServices.GetRequiredService<WorkIqService>().GetAsync(_user.CompanyId, _user.UserId, id, ct);
        return await _links.DataAsync(_user.CompanyId, id, key);
    });

    /// <summary>Refresh now: runs with the refresher's own access to the source.</summary>
    [HttpPost("{key}/refresh")]
    public Task<ActionResult> Refresh(Guid id, string key, CancellationToken ct) =>
        Run(() => _links.RefreshAsync(_user.CompanyId, _user.UserId, User, id, key, ct));

    [HttpPut("{key}/schedule")]
    public Task<ActionResult> Schedule(Guid id, string key, [FromBody] SheetLinkSchedulePayload p, CancellationToken ct) =>
        Run(() => _links.ScheduleAsync(_user.CompanyId, _user.UserId, id, key, p.Kind, ct));

    /// <summary>Runs the schedule's turn now, exactly as the scheduler would: with the owner's access, never the caller's. Owner only.</summary>
    [HttpPost("{key}/run-scheduled")]
    public Task<ActionResult> RunScheduled(Guid id, string key, CancellationToken ct) => Run(async () =>
    {
        await HttpContext.RequestServices.GetRequiredService<WorkIqService>().GetAsync(_user.CompanyId, _user.UserId, id, ct);
        return await _links.RunScheduledAsync(key, ct, _user.UserId);
    });

    /// <summary>The sheet now shows this version of the stored rows (so a scheduled run's rows are applied once).</summary>
    [HttpPost("{key}/applied")]
    public Task<ActionResult> Applied(Guid id, string key, [FromBody] SheetLinkAppliedPayload p, CancellationToken ct) =>
        Run(() => _links.MarkAppliedAsync(_user.CompanyId, _user.UserId, id, key, p.Version, ct));

    [HttpGet("{key}/lineage")]
    public Task<ActionResult> Lineage(Guid id, string key, CancellationToken ct) => Run(async () =>
    {
        await HttpContext.RequestServices.GetRequiredService<WorkIqService>().GetAsync(_user.CompanyId, _user.UserId, id, ct);
        return await _links.LineageAsync(_user.CompanyId, id, key);
    });

    [HttpDelete("{key}")]
    public Task<ActionResult> Unlink(Guid id, string key, CancellationToken ct) =>
        Run(async () => { await _links.UnlinkAsync(_user.CompanyId, _user.UserId, id, key, ct); return new { unlinked = true }; });
}
