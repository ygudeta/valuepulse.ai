using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ScheduledAi;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// PulseIQ questions that run on a schedule and send their answer. A person sees and manages only their own tasks;
/// anyone else's is "not found" (404), in the same or another organization.
/// </summary>
[Route("pulseiq/scheduled-tasks")]
[ApiController]
[Authorize]
public sealed class ScheduledAiTasksController : ControllerBase
{
    private readonly ScheduledAiTaskService _tasks;
    private readonly ScheduledAiTaskRunner _runner;
    private readonly ICurrentUserContext _me;

    public ScheduledAiTasksController(ScheduledAiTaskService tasks, ScheduledAiTaskRunner runner, ICurrentUserContext me)
    { _tasks = tasks; _runner = runner; _me = me; }

    private async Task<ActionResult> Guard<T>(Func<Task<T>> f)
    {
        try { return Ok(await f()); }
        catch (ScheduledAiException ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
    }

    [HttpGet]
    public Task<ActionResult> List() => Guard(async () => new { data = (await _tasks.ListAsync(_me.CompanyId, _me.UserId)).Select(View).ToList() });

    [HttpPost]
    public Task<ActionResult> Create([FromBody] ScheduledAiTaskInput body, CancellationToken ct) =>
        Guard(async () => View(await _tasks.SaveAsync(_me.CompanyId, _me.UserId, null, body, ct)));

    [HttpGet("{key}")]
    public Task<ActionResult> Get(string key) => Guard(async () => View(await _tasks.GetAsync(_me.CompanyId, _me.UserId, key)));

    [HttpPut("{key}")]
    public Task<ActionResult> Update(string key, [FromBody] ScheduledAiTaskInput body, CancellationToken ct) =>
        Guard(async () => View(await _tasks.SaveAsync(_me.CompanyId, _me.UserId, key, body, ct)));

    [HttpDelete("{key}")]
    public Task<ActionResult> Delete(string key) => Guard(async () => { await _tasks.DeleteAsync(_me.CompanyId, _me.UserId, key); return new { ok = true }; });

    [HttpPost("{key}/pause")]
    public Task<ActionResult> Pause(string key) => Guard(async () => View(await _tasks.SetPausedAsync(_me.CompanyId, _me.UserId, key, true)));

    [HttpPost("{key}/resume")]
    public Task<ActionResult> Resume(string key) => Guard(async () => View(await _tasks.SetPausedAsync(_me.CompanyId, _me.UserId, key, false)));

    /// <summary>Asks the question now, as the creator, and delivers it; returns the stored run.</summary>
    [HttpPost("{key}/run")]
    public Task<ActionResult> RunNow(string key, CancellationToken ct) => Guard(() => _runner.RunNowAsync(_me.CompanyId, _me.UserId, key, ct));

    /// <summary>The task's runs, newest first, with their answers and SQL.</summary>
    [HttpGet("{key}/runs")]
    public Task<ActionResult> Runs(string key) => Guard(async () => new { data = await _tasks.RunsAsync(_me.CompanyId, _me.UserId, key) });

    private static object View(ScheduledAiTaskDoc t) => new
    {
        t.Key, t.Name, t.Question, t.ProductId, t.ProductName, t.Kind, t.Frequency, t.Hour, t.Minute, t.Weekday, t.Day, t.TimeZone,
        t.ConditionOp, t.ConditionValue, t.CheckEvery, t.DestKind, t.ChannelId, t.PersonId, t.DestName, t.Paused, t.PausedReason,
        t.NextAt, t.LastRunAt, t.LastStatus, t.LastError, t.CreatedAt, cadence = ScheduledAiRules.Cadence(t),
        status = t.Paused ? (t.PausedReason?.StartsWith("Paused: no access") == true ? "Paused: no access" : "Paused") : t.LastStatus == "failed" || t.LastStatus == "delivery-failed" ? "Last run failed" : "Active",
    };
}
