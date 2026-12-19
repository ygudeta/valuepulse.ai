using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// The REST door of the agent tool set: the same catalogue and the same call as POST /mcp (tools/list, tools/call), so an
/// integration that cannot speak MCP gets the same tools, the same permission checks, the same caps and the same audit rows.
/// Also the agent page's Tools panel and the data behind the API reference page.
/// </summary>
[ApiController]
[Authorize]
public sealed class AgentToolsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _me;

    public AgentToolsController(AppDbContext db, ICurrentUserContext me) { _db = db; _me = me; }

    public sealed record ToolDto(string Name, string Description, JsonNode InputSchema, string Module, string Access, bool New);

    private static IEnumerable<ToolDto> Catalogue() => OntologyMcpController.AllTools.Select(t =>
    {
        var m = AgentToolCatalogue.MetaFor(t.Name);
        return new ToolDto(t.Name, t.Description, t.Schema.DeepClone(), m.Module, m.Write ? "write" : "read", AgentToolCatalogue.IsNew(t.Name));
    });

    /// <summary>The catalogue: the same names and schemas as MCP tools/list, with module and read/write, the caps and the error codes.</summary>
    [HttpGet("/api/agent-tools")]
    public IActionResult List() => Ok(new
    {
        endpoint = "/mcp", rest = "/api/agent-tools/{name}",
        caps = new { maxRows = AgentToolCatalogue.MaxRows, maxKilobytes = AgentToolCatalogue.MaxBytes / 1024, maxDocumentKilobytes = AgentToolCatalogue.MaxDocumentBytes / 1024, queryTimeoutSeconds = AgentToolCatalogue.QueryTimeoutSeconds, maxMessageCharacters = AgentToolCatalogue.MaxMessageChars, callsPerMinute = AgentToolCatalogue.CallsPerMinute },
        errorCodes = AgentToolCatalogue.ErrorCodes.Select(c => new { code = c.Key, status = c.Value }),
        tools = Catalogue(),
    });

    /// <summary>Calls one tool; the answer is the tool's result, or { error, code } with the code's HTTP status.</summary>
    [HttpPost("/api/agent-tools/{name}")]
    public async Task<IActionResult> Call(string name, [FromBody] JsonElement? arguments, CancellationToken ct)
    {
        var mcp = ActivatorUtilities.CreateInstance<OntologyMcpController>(HttpContext.RequestServices);
        mcp.ControllerContext = ControllerContext;
        var result = await mcp.InvokeToolAsync(name, arguments ?? default, ct);
        var text = result["content"]?[0]?["text"]?.GetValue<string>() ?? "{}";
        var body = JsonNode.Parse(text);
        if (result["isError"]?.GetValue<bool>() != true) return Content(text, "application/json");
        var code = body?["code"]?.GetValue<string>();
        // every code a call can answer is in the catalogue; anything else would be a server fault, not the caller's
        var status = code != null && AgentToolCatalogue.ErrorCodes.TryGetValue(code, out var s) ? s : 500;
        return new ContentResult { Content = text, ContentType = "application/json", StatusCode = status };
    }

    public sealed record PanelTool(string Name, string Description, string Module, string Access, bool Usable, string? Reason, DateTime? LastUsed);

    /// <summary>The agent page's Tools panel: each tool, whether this agent's role lets it use it (and why not), and when it last did.</summary>
    [HttpGet("/access/agents/{id:long}/tools")]
    public async Task<IActionResult> ForAgent(long id, CancellationToken ct)
    {
        // the Agents page's own rule (AgentsController.List / Get): the panel shows no more than the agent's page does
        if (!AgentRules.CanViewAgents(User)) return StatusCode(403, new { message = "You don't have access to agents." });
        var agent = await AgentRules.Agents(_db, _me.CompanyId).AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (agent == null) return NotFound(new { message = "Agent not found." });
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == agent.RoleId && r.CompanyId == _me.CompanyId, ct);
        var last = await _db.AccessEvents.AsNoTracking().Where(e => e.CompanyId == _me.CompanyId && e.UserId == id && e.Action.StartsWith("mcp."))
            .GroupBy(e => e.Action).Select(g => new { g.Key, At = g.Max(e => e.AtUtc) }).ToListAsync(ct);
        var lastBy = last.ToDictionary(x => x.Key, x => (DateTime?)x.At);
        var tools = Catalogue().Select(t =>
        {
            var why = AgentToolCatalogue.Unavailable(t.Name, role?.Scopes);
            return new PanelTool(t.Name, t.Description, t.Module, t.Access, why == null, why, lastBy.GetValueOrDefault("mcp." + t.Name));
        }).ToList();
        return Ok(new { agent = agent.Name, role = role?.Name, usable = tools.Count(t => t.Usable), tools });
    }
}
