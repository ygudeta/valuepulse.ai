using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Enterprise search as JSON (what the search hub shows, without the AI summary): for integrations, and for the
/// relevance evaluation, which compares ranking variants (engine, authority, rerank) on the same questions.
/// Results are what the caller may open, as everywhere.
/// </summary>
[ApiController]
[Route("search/everything")]
public sealed class EnterpriseSearchController : ControllerBase
{
    private readonly InternalSearchService _search;
    private readonly ICurrentUserContext _me;
    private readonly IConfiguration _cfg;

    public EnterpriseSearchController(InternalSearchService search, ICurrentUserContext me, IConfiguration cfg)
    {
        _search = search;
        _me = me;
        _cfg = cfg;
    }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string q, [FromQuery] string? focus, [FromQuery] string? engine, [FromQuery] bool? authority,
        [FromQuery] string? rerank, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q)) return BadRequest(new { message = "q is required." });
        var options = new SearchOptions
        {
            Engine = engine ?? _cfg["Search:Engine"] ?? "arangosearch",
            Authority = authority ?? _cfg.GetValue("Search:Authority", true),
            Rerank = (rerank ?? _cfg["Search:Rerank"] ?? "auto").ToLowerInvariant(),
        };
        var focusList = string.IsNullOrWhiteSpace(focus) ? null : focus.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var r = await _search.SearchEverythingAsync(q, focusList, _me.CompanyId, _me.UserId, ct, options);
        var ranked = r.Groups.SelectMany(g => g.Hits.Select(h => new { group = g.Key, h.Kind, h.Name, h.Id, h.Route, score = Math.Round(h.Score, 3) }))
            .OrderByDescending(h => h.score).ToList();
        return Ok(new
        {
            terms = r.Terms,
            display = r.Display,
            correctedFrom = r.CorrectedFrom,
            options,
            total = r.Total,
            groups = r.Groups.Select(g => new
            {
                key = g.Key,
                title = g.Title,
                hits = g.Hits.Select(h => new { h.Kind, h.Name, h.Id, h.Route, h.Open, h.Tab, h.Subtitle, h.Snippet, h.Badge, h.Matches, score = Math.Round(h.Score, 3), trust = h.Trust }),
            }),
            ranked,
        });
    }
}
