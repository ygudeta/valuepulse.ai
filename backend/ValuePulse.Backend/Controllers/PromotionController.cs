using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Promotion;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Promotion between environments (dev → test → prod) or companies: export dashboards and data products as an
/// environment-neutral bundle, plan it against this environment (what would be created / updated / is missing),
/// and apply it. Apply refuses a bundle whose plan has errors, so nothing is promoted half-way.
/// Used by the vpctl command line (local-dev/promotion/vpctl.py) with an integration's token.
/// </summary>
[ApiController]
[Route("promotion")]
public sealed class PromotionController : ControllerBase
{
    private readonly PromotionService _promotion;
    public PromotionController(PromotionService promotion) => _promotion = promotion;

    public sealed record ExportRequest(List<string>? Boards, List<long>? Products);
    public sealed record ApplyRequest(JsonObject Bundle, PromotionService.Mapping? Mapping);

    private async Task<IActionResult> Run(Func<Task<IActionResult>> f)
    {
        try { return await f(); }
        catch (PromotionService.PromotionException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }

    [HttpPost("export")]
    public Task<IActionResult> Export([FromBody] ExportRequest r, CancellationToken ct) => Run(async () =>
    {
        if ((r.Boards?.Count ?? 0) + (r.Products?.Count ?? 0) == 0) return BadRequest(new { message = "Choose dashboards or data products to export." });
        return Ok(await _promotion.ExportAsync(r.Boards ?? new(), r.Products ?? new(), User, ct));
    });

    /// <summary>What applying the bundle would do here; changes nothing.</summary>
    [HttpPost("plan")]
    public Task<IActionResult> Plan([FromBody] ApplyRequest r, CancellationToken ct) => Run(async () =>
        Ok(await _promotion.RunAsync(r.Bundle, r.Mapping ?? new(), apply: false, User, ct)));

    [HttpPost("apply")]
    public Task<IActionResult> Apply([FromBody] ApplyRequest r, CancellationToken ct) => Run(async () =>
    {
        var plan = await _promotion.RunAsync(r.Bundle, r.Mapping ?? new(), apply: false, User, ct);
        if (plan.Errors > 0) return Conflict(new { message = "The plan has errors; nothing was applied.", plan });
        return Ok(await _promotion.RunAsync(r.Bundle, r.Mapping ?? new(), apply: true, User, ct));
    });
}
