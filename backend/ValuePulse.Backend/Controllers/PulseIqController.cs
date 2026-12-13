using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// PulseIQ answer feedback (any reader rates an answer) and the data team's Monitor and Benchmark for a data product
/// (people who can update the product).
/// </summary>
[Route("pulseiq")]
[ApiController]
public class PulseIqController : ControllerBase
{
    private readonly PulseIqFeedbackService _feedback;
    private readonly ICurrentUserContext _current;
    private readonly IResourceAccessEvaluator _access;

    private readonly PulseIqEvalService _evals;

    public PulseIqController(PulseIqFeedbackService feedback, PulseIqEvalService evals, ICurrentUserContext current, IResourceAccessEvaluator access)
    {
        _feedback = feedback;
        _evals = evals;
        _current = current;
        _access = access;
    }

    private async Task<bool> CanManage(long productId) =>
        await _access.HasProductPermissionAsync(productId, "productUpdate", User);

    /// <summary>Rate an answer: 👍 / 👎 with an optional comment.</summary>
    [HttpPost("feedback")]
    public async Task<ActionResult<AnswerFeedbackDoc>> Rate([FromBody] AnswerFeedbackDoc body)
    {
        if (body.ProductId <= 0 || string.IsNullOrWhiteSpace(body.Question)) return BadRequest(new { message = "Which answer is this about?" });
        if (!await _access.HasProductPermissionAsync(body.ProductId, "productAIChat", User)) return StatusCode(403, new { message = "You can't use PulseIQ on this data product." });
        body.CompanyId = _current.CompanyId;
        body.UserId = _current.UserId;
        body.Status = "new";
        body.CreatedAt = DateTime.UtcNow;
        return Ok(await _feedback.SaveFeedbackAsync(body));
    }

    /// <summary>Monitor: the ratings people gave this product's answers, newest first.</summary>
    [HttpGet("feedback")]
    public async Task<ActionResult> Monitor([FromQuery] long productId, [FromQuery] string? rating)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its feedback." });
        return Ok(new { data = await _feedback.ListFeedbackAsync(_current.CompanyId, productId, rating is "up" or "down" ? rating : null) });
    }

    [HttpPost("feedback/{key}/review")]
    public async Task<ActionResult> Review([FromRoute] string key, [FromQuery] long productId, [FromQuery] bool reviewed = true)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can review feedback." });
        await _feedback.MarkReviewedAsync(key, reviewed);
        return Ok(new { ok = true });
    }

    /// <summary>Benchmark: questions with the answer the data team accepted.</summary>
    [HttpGet("benchmark")]
    public async Task<ActionResult> Benchmark([FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its benchmark." });
        return Ok(new { data = await _feedback.ListBenchmarkAsync(_current.CompanyId, productId) });
    }

    public sealed class AddBenchmarkBody
    {
        public BenchmarkItemDoc Item { get; set; } = new();
        public string? FeedbackKey { get; set; }
    }

    /// <summary>Adds an eval question: accepted figures (from a rated answer), an expected value with a tolerance, or SQL ground truth.</summary>
    [HttpPost("benchmark")]
    public async Task<ActionResult<BenchmarkItemDoc>> AddBenchmark([FromBody] AddBenchmarkBody body)
    {
        if (!await CanManage(body.Item.ProductId)) return StatusCode(403, new { message = "Only people who manage this data product can add benchmark questions." });
        body.Item.Key = null;
        body.Item.CompanyId = _current.CompanyId;
        body.Item.CreatedBy = _current.UserId;
        body.Item.CreatedAt = DateTime.UtcNow;
        body.Item.LastStatus = null; body.Item.LastNote = null; body.Item.LastRunAt = null; body.Item.LastFigures = null;
        try { return Ok(await _evals.AddQuestionAsync(body.Item, body.FeedbackKey)); }
        catch (EvalRequestException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }

    [HttpDelete("benchmark/{key}")]
    public async Task<ActionResult> DeleteBenchmark([FromRoute] string key, [FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can change its benchmark." });
        // only this product's own questions can be removed
        if (await _feedback.GetBenchmarkAsync(_current.CompanyId, productId, key) == null) return NotFound(new { message = "That question is not in this data product's evals." });
        await _feedback.DeleteBenchmarkAsync(key);
        return Ok(new { ok = true });
    }

    /// <summary>Re-ask every eval question through the agent (in the background; the list shows progress). Also recorded in the run history.</summary>
    [HttpPost("benchmark/run")]
    public async Task<ActionResult> Run([FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can run its benchmark." });
        try
        {
            var run = await _evals.StartRunAsync(_current.CompanyId, productId, User, "manual");
            return Ok(new { started = run.Total, runKey = run.Key });
        }
        catch (EvalRequestException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }

    // ---------------------------------------------------------------- evals: history and schedule

    /// <summary>The run history (newest first, latest 90) with the changes since the previous run; results are included for the two latest runs.</summary>
    [HttpGet("evals/runs")]
    public async Task<ActionResult> EvalRuns([FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its evals." });
        var runs = await _evals.ListRunsAsync(_current.CompanyId, productId);
        var finished = runs.Where(r => r.Status == "done").ToList();
        var changes = PulseIqEvalLogic.Changes(finished.ElementAtOrDefault(0), finished.ElementAtOrDefault(1));
        var shown = runs.Select((r, i) => new
        {
            r.Key, r.Trigger, r.StartedBy, r.StartedAt, r.FinishedAt, r.Status, r.Passed, r.Failed, r.Errors, r.Total,
            results = i < 2 ? r.Results : null,
        });
        return Ok(new { data = shown, changes });
    }

    [HttpGet("evals/runs/{key}")]
    public async Task<ActionResult> EvalRun([FromRoute] string key, [FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its evals." });
        var run = await _evals.GetRunAsync(_current.CompanyId, productId, key);
        return run == null ? NotFound(new { message = "That run is not in this data product's history." }) : Ok(run);
    }

    [HttpGet("evals/schedule")]
    public async Task<ActionResult> EvalSchedule([FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its evals." });
        var s = await _evals.GetScheduleAsync(_current.CompanyId, productId);
        return Ok(new { frequency = s?.Frequency ?? "off", nextRunAt = s?.NextRunAt, lastRunAt = s?.LastRunAt, userId = s?.UserId, pausedReason = s?.PausedReason ?? "" });
    }

    public sealed class EvalScheduleBody { public string Frequency { get; set; } = "off"; }

    [HttpPut("evals/schedule")]
    public async Task<ActionResult> SetEvalSchedule([FromQuery] long productId, [FromBody] EvalScheduleBody body)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can change its evals." });
        try
        {
            var s = await _evals.SetScheduleAsync(_current.CompanyId, productId, body.Frequency, User);
            return Ok(new { frequency = s.Frequency, nextRunAt = s.NextRunAt, lastRunAt = s.LastRunAt, userId = s.UserId, pausedReason = s.PausedReason });
        }
        catch (EvalRequestException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }
}
