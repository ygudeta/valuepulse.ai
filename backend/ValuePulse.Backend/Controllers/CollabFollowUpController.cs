using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Chat follow-ups: save for later, reminders, mark unread, scheduled messages and drafts. Everything is scoped to the signed-in person.</summary>
[Route("collab")]
[ApiController]
[CollabScope("collabAccess")]
public class CollabFollowUpController : ControllerBase
{
    private readonly ICurrentUserContext _user;
    private readonly IServiceProvider _services;
    private CollabFollowUpService? _svc;

    public CollabFollowUpController(ICurrentUserContext user, IServiceProvider services) { _user = user; _services = services; }

    // built from the request's services (no startup registration needed); the Hangfire job is created the same way
    private CollabFollowUpService Svc => _svc ??= ActivatorUtilities.CreateInstance<CollabFollowUpService>(_services);
    private long C => _user.CompanyId;
    private long U => _user.UserId;

    private async Task<ActionResult> Run<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (CollabException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpPost("chat/messages/{id:long}/save")]
    public Task<ActionResult> Save(long id, CancellationToken ct) => Run(() => Svc.SaveAsync(C, U, id, ct));

    [HttpPost("chat/messages/{id:long}/remind")]
    public Task<ActionResult> Remind(long id, [FromBody] CollabRemindInput p, CancellationToken ct) => Run(() => Svc.RemindAsync(C, U, id, p, ct));

    [HttpPost("chat/messages/{id:long}/unread")]
    public Task<ActionResult> MarkUnread(long id, CancellationToken ct) => Run(() => Svc.MarkUnreadAsync(C, U, id, ct));

    [HttpGet("chat/later")]
    public Task<ActionResult> Later(CancellationToken ct) => Run(() => Svc.LaterAsync(C, U, ct));

    [HttpGet("chat/channels/{id:guid}/saved")]
    public Task<ActionResult> Saved(Guid id, CancellationToken ct) => Run(() => Svc.SavedIdsAsync(C, U, id, ct));

    [HttpPost("chat/later/{id:long}/done")]
    public Task<ActionResult> Done(long id, CancellationToken ct) => Run(() => Svc.DoneAsync(C, U, id, ct));

    [HttpPost("chat/channels/{id:guid}/scheduled")]
    public Task<ActionResult> Schedule(Guid id, [FromBody] CollabScheduleInput p, CancellationToken ct) => Run(() => Svc.ScheduleAsync(C, U, id, p, ct));

    [HttpGet("chat/scheduled")]
    public Task<ActionResult> Scheduled(CancellationToken ct) => Run(() => Svc.ScheduledAsync(C, U, ct));

    [HttpPut("chat/scheduled/{id:long}")]
    public Task<ActionResult> EditScheduled(long id, [FromBody] CollabScheduleInput p, CancellationToken ct) => Run(() => Svc.EditScheduledAsync(C, U, id, p, ct));

    [HttpPost("chat/scheduled/{id:long}/send")]
    public Task<ActionResult> SendNow(long id, CancellationToken ct) => Run(() => Svc.SendNowAsync(C, U, id, ct));

    [HttpDelete("chat/scheduled/{id:long}")]
    public Task<ActionResult> CancelScheduled(long id, CancellationToken ct) => Run(() => Svc.CancelScheduledAsync(C, U, id, ct));

    [HttpGet("chat/drafts")]
    public Task<ActionResult> Drafts(CancellationToken ct) => Run(() => Svc.DraftsAsync(C, U, ct));

    [HttpPut("chat/channels/{id:guid}/draft")]
    public Task<ActionResult> SaveDraft(Guid id, [FromBody] ChatDraftInput p, CancellationToken ct) => Run(() => Svc.SaveDraftAsync(C, U, id, p.Body, ct));
}
