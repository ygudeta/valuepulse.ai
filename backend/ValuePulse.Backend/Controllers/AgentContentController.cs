using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.WorkIq;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// AI agents write documents, decks and wiki pages from markdown, as themselves. The permission checks (agent account,
/// WorkIQ scopes, edit access) are in <see cref="AgentContentService"/> so the same ones guard the MCP tools, and so a
/// refused call is recorded in the audit log.
/// </summary>
[Route("workiq/agent")]
[ApiController]
[Authorize]
public sealed class AgentContentController : ControllerBase
{
    private readonly AgentContentService _svc;
    public AgentContentController(AgentContentService svc) => _svc = svc;

    private async Task<ActionResult> Run(Func<Task<AgentContentResult>> f)
    {
        try { return Ok(await f()); }
        catch (AgentContentException e) { return StatusCode(e.Status, new { message = e.Message, version = e.Version }); }
    }

    [HttpPost("documents")]
    public Task<ActionResult> CreateDocument([FromBody] AgentContentInput input, CancellationToken ct) =>
        Run(() => _svc.CreateAsync(AgentContentService.Document, input, User, ct));

    [HttpPost("decks")]
    public Task<ActionResult> CreateDeck([FromBody] AgentContentInput input, CancellationToken ct) =>
        Run(() => _svc.CreateAsync(AgentContentService.Deck, input, User, ct));

    [HttpPost("wiki-pages")]
    public Task<ActionResult> CreateWikiPage([FromBody] AgentContentInput input, CancellationToken ct) =>
        Run(() => _svc.CreateAsync(AgentContentService.WikiPage, input, User, ct));

    [HttpPut("content/{kind}/{id}")]
    public Task<ActionResult> Update(string kind, string id, [FromBody] AgentContentInput input, CancellationToken ct) =>
        Run(() => _svc.UpdateAsync(kind, id, input, User, ct));
}
