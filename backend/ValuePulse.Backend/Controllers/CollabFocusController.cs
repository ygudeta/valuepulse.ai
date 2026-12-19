using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Chat focus: status, Do not disturb, notification level per conversation, stars and sidebar sections. Settings are scoped to the signed-in person.</summary>
[Route("collab")]
[ApiController]
[CollabScope("collabAccess")]
public class CollabFocusController : ControllerBase
{
    private readonly ICurrentUserContext _user;
    private readonly IServiceProvider _services;
    private CollabFocusService? _svc;

    public CollabFocusController(ICurrentUserContext user, IServiceProvider services) { _user = user; _services = services; }

    private CollabFocusService Svc => _svc ??= ActivatorUtilities.CreateInstance<CollabFocusService>(_services);
    private long C => _user.CompanyId;
    private long U => _user.UserId;

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>Everyone's status (what others may see): emoji, text, until, Do not disturb, in a meeting.</summary>
    [HttpGet("chat/status")]
    public Task<ActionResult> Statuses(CancellationToken ct) => Run(() => Svc.StatusesAsync(C, ct));

    /// <summary>The signed-in person's own status, settings, levels, stars and sections.</summary>
    [HttpGet("chat/focus")]
    public Task<ActionResult> Mine(CancellationToken ct) => Run(() => Svc.MineAsync(C, U, ct));

    [HttpPut("chat/focus/status")]
    public Task<ActionResult> SetStatus([FromBody] CollabStatusInput p, CancellationToken ct) => Run(() => Svc.SetStatusAsync(C, U, p, ct));

    [HttpDelete("chat/focus/status")]
    public Task<ActionResult> ClearStatus(CancellationToken ct) => Run(() => Svc.ClearStatusAsync(C, U, ct));

    [HttpPut("chat/focus/calendar-status")]
    public Task<ActionResult> CalendarStatus([FromBody] CollabFlagInput p, CancellationToken ct) => Run(() => Svc.SetCalendarStatusAsync(C, U, p.On, ct));

    [HttpPut("chat/channels/{id:guid}/level")]
    public Task<ActionResult> Level(Guid id, [FromBody] CollabLevelInput p, CancellationToken ct) => Run(() => Svc.SetLevelAsync(C, U, id, p.Level, ct));

    [HttpPut("chat/channels/{id:guid}/star")]
    public Task<ActionResult> Star(Guid id, [FromBody] CollabFlagInput p, CancellationToken ct) => Run(() => Svc.SetStarAsync(C, U, id, p.On, ct));

    [HttpPut("chat/channels/{id:guid}/section")]
    public Task<ActionResult> Move(Guid id, [FromBody] CollabSectionMoveInput p, CancellationToken ct) => Run(() => Svc.MoveAsync(C, U, id, p.SectionId, ct));

    [HttpPost("chat/sections")]
    public Task<ActionResult> CreateSection([FromBody] CollabSectionInput p, CancellationToken ct) => Run(() => Svc.CreateSectionAsync(C, U, p.Name, ct));

    [HttpPut("chat/sections/{id:long}")]
    public Task<ActionResult> RenameSection(long id, [FromBody] CollabSectionInput p, CancellationToken ct) => Run(() => Svc.RenameSectionAsync(U, id, p.Name, ct));

    [HttpPut("chat/sections/{id:long}/collapsed")]
    public Task<ActionResult> Collapse(long id, [FromBody] CollabFlagInput p, CancellationToken ct) => Run(() => Svc.CollapseSectionAsync(U, id, p.On, ct));

    [HttpDelete("chat/sections/{id:long}")]
    public Task<ActionResult> DeleteSection(long id, CancellationToken ct) => Run(() => Svc.DeleteSectionAsync(U, id, ct));
}
