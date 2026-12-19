using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>CollabIQ Find a time: suggested slots from free/busy, working hours, and availability polls (company members only).</summary>
[Route("collab")]
[ApiController]
[CollabScope("collabAccess")]
public class CollabAvailabilityController : ControllerBase
{
    private readonly CollabAvailabilityService _svc;
    private readonly ICurrentUserContext _user;

    public CollabAvailabilityController(CollabAvailabilityService svc, ICurrentUserContext user) { _svc = svc; _user = user; }

    private long C => _user.CompanyId;
    private long U => _user.UserId;

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    /// <summary>My working hours (9:00-17:00 Monday to Friday until I change them).</summary>
    [HttpGet("working-hours")]
    public Task<ActionResult> Hours([FromQuery] string? timeZone, CancellationToken ct) => Run(() => _svc.HoursAsync(C, U, timeZone, ct));

    [HttpPut("working-hours")]
    public Task<ActionResult> SaveHours([FromBody] CollabWorkingHoursInput p, CancellationToken ct) => Run(() => _svc.SaveHoursAsync(C, U, p, ct));

    /// <summary>Busy start and end of company members: no titles, ever.</summary>
    [HttpGet("availability/busy")]
    public Task<ActionResult> Busy([FromQuery] string[] attendees, [FromQuery] DateTime from, [FromQuery] DateTime to, CancellationToken ct) =>
        Run(() => _svc.BusyForAsync(C, attendees, from, to, ct));

    [HttpPost("availability/find")]
    public Task<ActionResult> Find([FromBody] CollabFindInput p, CancellationToken ct) => Run(() => _svc.FindAsync(C, U, p, ct));

    [HttpGet("polls")]
    public Task<ActionResult> Polls(CancellationToken ct) => Run(() => _svc.ListPollsAsync(C, U, ct));

    [HttpPost("polls")]
    public Task<ActionResult> CreatePoll([FromBody] CollabPollInput p, CancellationToken ct) => Run(() => _svc.CreatePollAsync(C, U, p, ct));

    [HttpGet("polls/{id:guid}")]
    public Task<ActionResult> Poll(Guid id, CancellationToken ct) => Run(() => _svc.GetPollAsync(C, U, id, ct));

    [HttpPut("polls/{id:guid}/votes")]
    public Task<ActionResult> Vote(Guid id, [FromBody] CollabPollVotesInput p, CancellationToken ct) => Run(() => _svc.VoteAsync(C, U, id, p, ct));

    [HttpPost("polls/{id:guid}/pick")]
    public Task<ActionResult> Pick(Guid id, [FromBody] CollabPollPickInput p, CancellationToken ct) => Run(() => _svc.PickAsync(C, U, id, p.SlotId, ct));

    [HttpPost("polls/{id:guid}/close")]
    public Task<ActionResult> Close(Guid id, CancellationToken ct) => Run(() => _svc.ClosePollAsync(C, U, id, ct));
}
