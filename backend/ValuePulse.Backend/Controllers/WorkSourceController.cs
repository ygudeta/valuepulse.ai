using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.WorkTracker;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Work items made from a recording's action items or a chat message, and the previews of typed keys in chat.</summary>
[ApiController]
[Authorize]
[Route("work-tracker/sources")]
[WorkTrackerBadRequest]
public sealed class WorkSourceController(WorkTrackerService work, WorkSourceService sources, ICurrentUserContext current) : ControllerBase
{
    private async Task<IActionResult> Run(Func<WorkActor, Task<object>> what, CancellationToken ct)
    {
        try
        {
            var actor = await work.ActorAsync(User, current.CompanyId, current.UserId,
                Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase), ct);
            return Ok(await what(actor));
        }
        catch (WorkTrackerException e) { return StatusCode(e.Status, new { message = e.Message }); }
        catch (Exception e) when (WorkTrackerException.From(e) != null) { var r = work.Refuse(e); return StatusCode(r.Status, new { message = r.Message }); }
    }

    [HttpGet("recordings/{id:guid}/items")]
    public Task<IActionResult> RecordingItems(Guid id, CancellationToken ct) => Run(a => sources.RecordingItemsAsync(a, id, ct), ct);

    [HttpPost("recordings/{id:guid}/items")]
    public Task<IActionResult> CreateFromRecording(Guid id, [FromBody] RecordingItemsInput input, CancellationToken ct) => Run(a => sources.CreateFromRecordingAsync(a, id, input, ct), ct);

    [HttpGet("messages/{id:long}")]
    public Task<IActionResult> MessageForm(long id, CancellationToken ct) => Run(a => sources.MessageFormAsync(a, id, ct), ct);

    [HttpPost("messages/{id:long}/item")]
    public Task<IActionResult> CreateFromMessage(long id, [FromBody] MessageItemInput input, CancellationToken ct) => Run(a => sources.CreateFromMessageAsync(a, id, input, ct), ct);

    [HttpGet("answers/form")]
    public Task<IActionResult> AnswerForm([FromQuery] string? kind, [FromQuery] string? sourceId, [FromQuery] string? text, [FromQuery] string? owner, [FromQuery] string? due, CancellationToken ct)
        => Run(a => sources.AnswerFormAsync(a, kind, sourceId, text, owner, due, ct), ct);

    [HttpPost("answers/item")]
    public Task<IActionResult> CreateFromAnswer([FromBody] AnswerItemInput input, CancellationToken ct) => Run(a => sources.CreateFromAnswerAsync(a, input, ct), ct);

    [HttpPost("chat/{channelId:guid}/context")]
    public Task<IActionResult> ChatContext(Guid channelId, [FromBody] ChatContextInput input, CancellationToken ct) => Run(a => sources.ChatContextAsync(a, channelId, input.MessageIds ?? new(), ct), ct);
}
