using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Connectors;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>A person's connected apps for PulseIQ (Gmail, Drive, Calendar, Microsoft 365, MCP servers).</summary>
[ApiController]
[Route("connectors")]
public class ConnectorsController : ControllerBase
{
    private readonly ConnectorService _svc;
    private readonly ICurrentUserContext _user;

    public ConnectorsController(ConnectorService svc, ICurrentUserContext user)
    {
        _svc = svc; _user = user;
    }

    public sealed class ConnectInput
    {
        /// <summary>the API root as the browser sees it (the OAuth redirect comes back through it)</summary>
        public string RedirectBase { get; set; } = "";
        /// <summary>where to send the person after signing in (a path on the same site)</summary>
        public string? ReturnPath { get; set; }
        public string? ServerUrl { get; set; }
        public string? Token { get; set; }
        public string? Name { get; set; }
        /// <summary>a vendor app's credentials (Slack, Salesforce …) when the server has none configured</summary>
        public string? ClientId { get; set; }
        public string? ClientSecret { get; set; }
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var mine = await _svc.MineAsync(_user.CompanyId, _user.UserId, ct);
        return Ok(new
        {
            catalog = ConnectorService.Catalog.Select(k => new
            {
                key = k.Key, name = k.Name, description = k.Description, group = k.Group, auth = k.Auth, tokenHelp = k.TokenHelp,
                available = _svc.Available(k),
                // a vendor app: how to create it, whether the company already configured one, the server URL when it can change
                appHelp = k.AppHelp, appConfigured = k.Auth == "mcp-app" && _svc.AppConfigured(k), serverUrl = k.EditableUrl ? k.ServerUrl : null,
            }),
            connected = mine.Select(c => new
            {
                id = c.Id, provider = c.Provider, name = c.Name, account = c.Account, status = c.Status, error = c.LastError,
                serverUrl = c.Provider == "custom" ? c.ServerUrl : null,
                // Google permissions the person left unticked
                missing = ConnectorService.Kind(c.Provider) is { } kind ? ConnectorService.Missing(kind, c.Scopes) : new List<string>(),
                tools = string.IsNullOrEmpty(c.ToolsJson) ? 0 : System.Text.Json.JsonDocument.Parse(c.ToolsJson).RootElement.GetArrayLength(),
                lastUsed = c.LastUsedAt,
            }),
        });
    }

    [HttpPost("{provider}/connect")]
    public async Task<IActionResult> Connect(string provider, [FromBody] ConnectInput input, CancellationToken ct)
    {
        if (!Uri.TryCreate(input.RedirectBase, UriKind.Absolute, out var b) || b.Scheme is not ("https" or "http"))
            return BadRequest(new { message = "Missing redirect base." });
        // the redirect must come back to the site that asked
        var origin = Request.Headers.Origin.FirstOrDefault();
        if (!string.IsNullOrEmpty(origin) && !string.Equals(new Uri(origin).Authority, b.Authority, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "The redirect must point to this site." });
        var site = $"{b.Scheme}://{b.Authority}";
        var path = input.ReturnPath is { } p && p.StartsWith('/') && !p.StartsWith("//") ? p : "/";
        try
        {
            var url = await _svc.ConnectAsync(_user.CompanyId, _user.UserId, provider, $"{input.RedirectBase.TrimEnd('/')}/connectors/oauth/callback",
                site + path, input.ServerUrl, input.Token, input.Name, ct, input.ClientId, input.ClientSecret);
            return Ok(url == null ? new { connected = true, authorizeUrl = (string?)null } : new { connected = false, authorizeUrl = (string?)url });
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>The OAuth redirect. The one-time state identifies the person, so no session is needed here.</summary>
    [AllowAnonymous]
    [HttpGet("oauth/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? state, [FromQuery] string? code, [FromQuery] string? error,
        [FromServices] IBffReturnUrlValidator returnUrls, CancellationToken ct)
    {
        var back = await _svc.CompleteAsync(state ?? "", code, error, ct);
        // the return URL was built from what the browser sent at connect time: follow it only to this site or an
        // allowlisted origin, never to another host (open redirect)
        return Redirect(returnUrls.IsAllowed(back) ? back : "/?connector=error");
    }

    [HttpPost("{id:long}/refresh")]
    public async Task<IActionResult> Refresh(long id, CancellationToken ct)
    {
        var c = (await _svc.MineAsync(_user.CompanyId, _user.UserId, ct)).FirstOrDefault(x => x.Id == id);
        if (c == null) return NotFound();
        try { return Ok(new { tools = (await _svc.ToolsAsync(c, refresh: true, ct)).Select(t => new { t.Name, t.Description }) }); }
        catch (Exception ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Development only: call one of the person's connector tools directly (testing connectors).</summary>
    [HttpPost("{id:long}/call/{tool}")]
    public async Task<IActionResult> Call(long id, string tool, [FromBody] System.Text.Json.Nodes.JsonObject args,
        [FromServices] IWebHostEnvironment env, CancellationToken ct)
    {
        if (!env.IsDevelopment()) return NotFound();
        var c = (await _svc.MineAsync(_user.CompanyId, _user.UserId, ct)).FirstOrDefault(x => x.Id == id);
        if (c == null) return NotFound();
        return Content(await _svc.CallAsync(c, tool, args, ct), "text/plain");
    }

    /// <summary>"Needs your attention" on the PulseIQ page.</summary>
    [HttpGet("/pulseiq/attention")]
    public async Task<IActionResult> Attention([FromServices] AttentionService attention, [FromQuery] bool refresh, CancellationToken ct) =>
        Ok(await attention.ListAsync(refresh, ct));

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Remove(long id, CancellationToken ct) =>
        await _svc.RemoveAsync(_user.CompanyId, _user.UserId, id, ct) ? NoContent() : NotFound();
}
