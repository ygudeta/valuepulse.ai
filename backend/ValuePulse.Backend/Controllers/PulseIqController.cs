using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;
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

    public PulseIqController(PulseIqFeedbackService feedback, ICurrentUserContext current, IResourceAccessEvaluator access)
    {
        _feedback = feedback;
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

    /// <summary>
    /// Answer insights for the people who manage a data product: top questions, answers with no data or low confidence,
    /// thumbs-down feedback, glossary gaps and the trend. Threads they may not open are counted but never linked.
    /// </summary>
    [HttpGet("insights")]
    public async Task<ActionResult> Insights([FromQuery] long productId, [FromQuery] int days, [FromServices] AppDbContext db, [FromServices] PulseIqInsightsService insights)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can see its answer insights." });
        // the product must be this company's: another company's product id gets nothing, not even an empty list
        var product = await db.Products.AsNoTracking().Where(p => p.Id == productId && p.CompanyId == _current.CompanyId)
            .Select(p => new { p.Name, p.Glossary }).FirstOrDefaultAsync();
        if (product == null) return NotFound(new { message = "This data product wasn't found." });
        return Ok(new { data = await insights.GetAsync(_current.CompanyId, productId, _current.UserId, days <= 0 ? 30 : days, product.Glossary, product.Name) });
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

    [HttpPost("benchmark")]
    public async Task<ActionResult<BenchmarkItemDoc>> AddBenchmark([FromBody] AddBenchmarkBody body)
    {
        if (!await CanManage(body.Item.ProductId)) return StatusCode(403, new { message = "Only people who manage this data product can add benchmark questions." });
        body.Item.CompanyId = _current.CompanyId;
        body.Item.CreatedBy = _current.UserId;
        body.Item.CreatedAt = DateTime.UtcNow;
        return Ok(await _feedback.AddBenchmarkAsync(body.Item, body.FeedbackKey));
    }

    [HttpDelete("benchmark/{key}")]
    public async Task<ActionResult> DeleteBenchmark([FromRoute] string key, [FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can change its benchmark." });
        await _feedback.DeleteBenchmarkAsync(key);
        return Ok(new { ok = true });
    }

    /// <summary>Re-ask every benchmark question through the agent (in the background; the list shows progress).</summary>
    [HttpPost("benchmark/run")]
    public async Task<ActionResult> Run([FromQuery] long productId)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = "Only people who manage this data product can run its benchmark." });
        var count = await _feedback.StartRunAsync(_current.CompanyId, productId, User);
        return Ok(new { started = count });
    }
}
