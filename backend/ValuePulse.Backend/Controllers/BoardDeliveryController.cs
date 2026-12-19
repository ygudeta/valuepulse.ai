using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.BoardDelivery;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Dashboard KPI alerts and email subscriptions. Anyone who can open the dashboard can set up their own and see the
/// others; only the person who set one up changes, runs or deletes it.
/// </summary>
[ApiController]
[Authorize]
public sealed class BoardDeliveryController : ControllerBase
{
    private readonly BoardDeliveryService _delivery;
    private readonly IResourceAccessEvaluator _access;

    public BoardDeliveryController(BoardDeliveryService delivery, IResourceAccessEvaluator access)
    {
        _delivery = delivery; _access = access;
    }

    [HttpGet("/bi/{id}/deliveries")]
    public Task<IActionResult> List(string id, CancellationToken ct) => Guard(id, async () => Ok(await _delivery.ListAsync(id, ct)));

    /// <summary>Teams and roles that can be chosen as recipients, with how many people each reaches.</summary>
    [HttpGet("/bi/{id}/delivery-groups")]
    public Task<IActionResult> Groups(string id, CancellationToken ct) => Guard(id, async () => Ok(await _delivery.GroupsAsync(ct)));

    public sealed class DeckInput
    {
        [System.Text.Json.Serialization.JsonPropertyName("filters")] public Dictionary<string, List<string>>? Filters { get; set; }
        /// <summary>The filters in words ("Region = West"), shown on the summary slide.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("filterNote")] public string? FilterNote { get; set; }
    }

    /// <summary>The dashboard as a WorkIQ deck (KPI tiles, native charts, tables) for PowerPoint, PDF and images.</summary>
    [HttpPost("/bi/{id}/deck")]
    public Task<IActionResult> Deck(string id, [FromBody] DeckInput? body, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.DeckAsync(id, body?.Filters, body?.FilterNote)));

    [HttpGet("/bi/{id}/widgets/{widgetId}/value")]
    public Task<IActionResult> Value(string id, string widgetId, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.CurrentValueAsync(id, widgetId, ct)));

    [HttpPost("/bi/{id}/alerts")]
    public Task<IActionResult> CreateAlert(string id, [FromBody] BoardAlertInput body, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.SaveAlertAsync(id, null, body, ct)));

    [HttpPut("/bi/{id}/alerts/{key}")]
    public Task<IActionResult> UpdateAlert(string id, string key, [FromBody] BoardAlertInput body, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.SaveAlertAsync(id, key, body, ct)));

    [HttpDelete("/bi/{id}/alerts/{key}")]
    public Task<IActionResult> DeleteAlert(string id, string key, CancellationToken ct) =>
        Guard(id, async () => { await _delivery.DeleteAsync("alert", id, key, ct); return NoContent(); });

    [HttpPost("/bi/{id}/alerts/{key}/run")]
    public Task<IActionResult> RunAlert(string id, string key, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.RunAlertNowAsync(id, key, ct)));

    [HttpPost("/bi/{id}/subscriptions")]
    public Task<IActionResult> CreateSubscription(string id, [FromBody] BoardSubscriptionInput body, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.SaveSubscriptionAsync(id, null, body, ct)));

    [HttpPut("/bi/{id}/subscriptions/{key}")]
    public Task<IActionResult> UpdateSubscription(string id, string key, [FromBody] BoardSubscriptionInput body, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.SaveSubscriptionAsync(id, key, body, ct)));

    [HttpDelete("/bi/{id}/subscriptions/{key}")]
    public Task<IActionResult> DeleteSubscription(string id, string key, CancellationToken ct) =>
        Guard(id, async () => { await _delivery.DeleteAsync("subscription", id, key, ct); return NoContent(); });

    [HttpPost("/bi/{id}/subscriptions/{key}/send")]
    public Task<IActionResult> Send(string id, string key, CancellationToken ct) =>
        Guard(id, async () => Ok(await _delivery.SendNowAsync(id, key, ct)));

    // ---- personal saved views: each belongs to its creator; another user's view is "not found" ----

    [HttpGet("/bi/{id}/views")]
    public Task<IActionResult> Views(string id) => Guard(id, async () => Ok(await _delivery.ListViewsAsync(id)));

    [HttpPost("/bi/{id}/views")]
    public Task<IActionResult> CreateView(string id, [FromBody] BoardViewInput body) =>
        Guard(id, async () => Ok(await _delivery.SaveViewAsync(id, null, body)));

    [HttpPut("/bi/{id}/views/{key}")]
    public Task<IActionResult> UpdateView(string id, string key, [FromBody] BoardViewInput body) =>
        Guard(id, async () => Ok(await _delivery.SaveViewAsync(id, key, body)));

    [HttpGet("/bi/{id}/views/{key}/usage")]
    public Task<IActionResult> ViewUsage(string id, string key) =>
        Guard(id, async () => Ok(await _delivery.ViewUsageAsync(id, key)));

    [HttpDelete("/bi/{id}/views/{key}")]
    public Task<IActionResult> DeleteView(string id, string key) =>
        Guard(id, async () => { await _delivery.DeleteViewAsync(id, key); return NoContent(); });

    private async Task<IActionResult> Guard(string boardId, Func<Task<IActionResult>> action)
    {
        if (!await _access.HasBiBoardPermissionAsync(boardId, "biBoardDetailsRead", User))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "You can't open this dashboard." });
        try { return await action(); }
        catch (DeliveryException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }
}
