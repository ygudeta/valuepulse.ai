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

    // ---------------------------------------------------------------- verified answers (people who manage the product)

    public sealed class VerifiedBody
    {
        public long ProductId { get; set; }
        public string? Question { get; set; }
        public List<string>? Phrasings { get; set; }
        public string? Sql { get; set; }
        public string? Source { get; set; }
    }

    private const string VerifiedDenied = "Only people who manage this data product can manage its verified answers.";

    /// <summary>The product must belong to the caller's company; another company's id gets nothing.</summary>
    private async Task<(string? Platform, bool Found)> OwnProductAsync(AppDbContext db, long productId)
    {
        var p = await db.Products.AsNoTracking().Where(x => x.Id == productId && x.CompanyId == _current.CompanyId)
            .Select(x => new { Platform = x.Connection != null ? x.Connection.PlatformName : null }).FirstOrDefaultAsync();
        return (p?.Platform, p != null);
    }

    [HttpGet("verified")]
    public async Task<ActionResult> VerifiedList([FromQuery] long productId, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = VerifiedDenied });
        if (!(await OwnProductAsync(db, productId)).Found) return NotFound(new { message = "This data product wasn't found." });
        return Ok(new { data = await verified.ListAsync(_current.CompanyId, productId) });
    }

    [HttpPost("verified/preview")]
    public async Task<ActionResult> VerifiedPreview([FromBody] VerifiedBody body, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified)
    {
        if (!await CanManage(body.ProductId)) return StatusCode(403, new { message = VerifiedDenied });
        var (previewPlatform, previewFound) = await OwnProductAsync(db, body.ProductId);
        if (!previewFound) return NotFound(new { message = "This data product wasn't found." });
        if ((body.Sql?.Length ?? 0) > VerifiedAnswerService.MaxSql) return BadRequest(new { message = VerifiedAnswerService.TooLong(null, null, body.Sql) });
        // refused before anything runs: one read-only SELECT/WITH statement, nothing hidden in comments or quotes
        if (ReadOnlySqlGuard.Check(body.Sql, previewPlatform) is { } notReadOnly) return BadRequest(new { message = notReadOnly });
        var ctx = await verified.ContextAsync(_current.CompanyId, body.ProductId, _current.UserId);
        var run = await verified.RunAsync(body.Sql ?? "", ctx);
        return Ok(new { data = run });
    }

    private async Task<ActionResult> SaveVerified(VerifiedBody body, string? key, AppDbContext db, VerifiedAnswerService verified)
    {
        if (!await CanManage(body.ProductId)) return StatusCode(403, new { message = VerifiedDenied });
        var (platform, found) = await OwnProductAsync(db, body.ProductId);
        if (!found) return NotFound(new { message = "This data product wasn't found." });
        if (string.IsNullOrWhiteSpace(body.Question) || string.IsNullOrWhiteSpace(body.Sql)) return BadRequest(new { message = "A verified answer needs a question and its SQL." });
        // what is previewed and approved is what is stored: over the storage limits is refused, never cut
        if (VerifiedAnswerService.TooLong(body.Question, body.Phrasings, body.Sql) is { } tooLong) return BadRequest(new { message = tooLong });
        // stored SQL runs for every later asker, so it must be one read-only query before it is run or saved
        if (ReadOnlySqlGuard.Check(body.Sql, platform) is { } notReadOnly) return BadRequest(new { message = notReadOnly });
        var ctx = await verified.ContextAsync(_current.CompanyId, body.ProductId, _current.UserId);
        var run = await verified.RunAsync(body.Sql, ctx);
        if (!run.Ok) return BadRequest(new { message = run.Error ?? "The SQL could not be run, so it can't be verified." });
        var existing = key == null ? null : await verified.GetAsync(_current.CompanyId, body.ProductId, key);
        if (key != null && existing == null) return NotFound(new { message = "This verified answer wasn't found." });
        var name = await db.Users.AsNoTracking().Where(u => u.Id == _current.UserId).Select(u => u.Name).FirstOrDefaultAsync() ?? "A data owner";
        var doc = existing ?? new VerifiedAnswerDoc { Key = null, CompanyId = _current.CompanyId, ProductId = body.ProductId, Source = body.Source is "answer" or "feedback" or "benchmark" ? body.Source : "answer" };
        doc.Question = body.Question;
        doc.Phrasings = body.Phrasings ?? new();
        doc.Sql = body.Sql;
        doc.ApproverId = _current.UserId;
        doc.ApproverName = name;
        doc.ApprovedAt = DateTime.UtcNow;
        doc.Status = "verified";
        doc.StatusNote = null;
        doc.LastCheckedAt = DateTime.UtcNow;
        return Ok(await verified.SaveAsync(doc, await verified.TablesAsync(body.Sql, platform)));
    }

    [HttpPost("verified")]
    public Task<ActionResult> VerifiedCreate([FromBody] VerifiedBody body, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified) =>
        SaveVerified(body, null, db, verified);

    [HttpPut("verified/{key}")]
    public Task<ActionResult> VerifiedUpdate([FromRoute] string key, [FromBody] VerifiedBody body, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified) =>
        SaveVerified(body, key, db, verified);

    [HttpDelete("verified/{key}")]
    public async Task<ActionResult> VerifiedDelete([FromRoute] string key, [FromQuery] long productId, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = VerifiedDenied });
        if (!(await OwnProductAsync(db, productId)).Found) return NotFound(new { message = "This data product wasn't found." });
        // one query that matches key, company and product together: a key of another company or product deletes nothing
        if (!await verified.DeleteAsync(_current.CompanyId, productId, key)) return NotFound(new { message = "This verified answer wasn't found." });
        return Ok(new { ok = true });
    }

    /// <summary>Runs the verified SQL again as the caller; back to Verified when it works, Needs review when it fails.</summary>
    [HttpPost("verified/{key}/recheck")]
    public async Task<ActionResult> VerifiedRecheck([FromRoute] string key, [FromQuery] long productId, [FromServices] AppDbContext db, [FromServices] VerifiedAnswerService verified)
    {
        if (!await CanManage(productId)) return StatusCode(403, new { message = VerifiedDenied });
        var (platform, found) = await OwnProductAsync(db, productId);
        if (!found) return NotFound(new { message = "This data product wasn't found." });
        var doc = await verified.GetAsync(_current.CompanyId, productId, key);
        if (doc == null) return NotFound(new { message = "This verified answer wasn't found." });
        if (ReadOnlySqlGuard.Check(doc.Sql, platform) is { } notReadOnly)
        {
            // stored before this check existed: never run it again, send it back to the owner
            await verified.NeedsReviewAsync(doc, notReadOnly);
            return BadRequest(new { message = notReadOnly });
        }
        var run = await verified.RunAsync(doc.Sql, await verified.ContextAsync(_current.CompanyId, productId, _current.UserId));
        if (run.Ok)
        {
            doc.Tables = await verified.TablesAsync(doc.Sql, platform);
            await verified.SaveAsync(doc, doc.Tables);
            await verified.SetStatusAsync(key, "verified", null);
        }
        else await verified.NeedsReviewAsync(doc, run.Error);
        return Ok(new { data = await verified.GetAsync(_current.CompanyId, productId, key), run = new { run.Ok, run.Error } });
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
