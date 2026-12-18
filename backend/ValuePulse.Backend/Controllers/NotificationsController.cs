using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Notifications;

namespace ValuePulse.Backend.API.Controllers;

public sealed record NotificationPreferenceInput(string Type, bool Enabled);
public sealed record NotificationPreferencesInput(List<NotificationPreferenceInput>? Items);

/// <summary>The signed-in person's notification centre. Company and person come from the token; other people's items are "not found".</summary>
[ApiController]
[Route("api/notifications")]
public sealed class NotificationsController : ControllerBase
{
    private readonly NotificationCentre _centre;
    private readonly ICurrentUserContext _me;

    public NotificationsController(NotificationCentre centre, ICurrentUserContext me) { _centre = centre; _me = me; }

    private async Task<IActionResult> Run(Func<Task<IActionResult>> f)
    {
        try { return await f(); }
        catch (NotificationException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet]
    public Task<IActionResult> List([FromQuery] string? type, [FromQuery] bool unreadOnly, [FromQuery] int page = 1, [FromQuery] int size = 20, CancellationToken ct = default) =>
        Run(async () => Ok(await _centre.ListAsync(_me.CompanyId, _me.UserId, User, type, unreadOnly, page, size, ct)));

    [HttpGet("count")]
    public Task<IActionResult> Count(CancellationToken ct) =>
        Run(async () => Ok(new { count = await _centre.CountAsync(_me.CompanyId, _me.UserId, User, ct) }));

    [HttpPost("{id:long}/read")]
    public Task<IActionResult> Read(long id, CancellationToken ct) =>
        Run(async () => Ok(new { count = await _centre.SetReadAsync(_me.CompanyId, _me.UserId, User, id, true, ct) }));

    [HttpPost("{id:long}/unread")]
    public Task<IActionResult> Unread(long id, CancellationToken ct) =>
        Run(async () => Ok(new { count = await _centre.SetReadAsync(_me.CompanyId, _me.UserId, User, id, false, ct) }));

    [HttpPost("read-all")]
    public Task<IActionResult> ReadAll(CancellationToken ct) =>
        Run(async () => Ok(new { count = await _centre.ReadAllAsync(_me.CompanyId, _me.UserId, User, ct) }));

    [HttpGet("preferences")]
    public Task<IActionResult> Preferences(CancellationToken ct) =>
        Run(async () => Ok(new { items = (await _centre.PreferencesAsync(_me.CompanyId, _me.UserId, ct)).Select(p => new { type = p.Type, enabled = p.Enabled }) }));

    [HttpPut("preferences")]
    public Task<IActionResult> SetPreferences([FromBody] NotificationPreferencesInput input, CancellationToken ct) =>
        Run(async () =>
        {
            await _centre.SetPreferencesAsync(_me.CompanyId, _me.UserId, (input.Items ?? new()).Select(i => (i.Type, i.Enabled)), ct);
            return Ok(new { items = (await _centre.PreferencesAsync(_me.CompanyId, _me.UserId, ct)).Select(p => new { type = p.Type, enabled = p.Enabled }) });
        });
}
