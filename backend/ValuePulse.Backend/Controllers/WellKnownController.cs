using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Discovery documents so API and MCP clients find how to authenticate without being told:
/// OAuth 2.0 Protected Resource Metadata (RFC 9728) for /mcp and the API, and Authorization Server Metadata
/// (RFC 8414) for the client-credentials token endpoint used by integrations.
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class WellKnownController : ControllerBase
{
    private string Base => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    [HttpGet("/.well-known/oauth-protected-resource")]
    [HttpGet("/.well-known/oauth-protected-resource/mcp")]
    public IActionResult ProtectedResource() => Ok(new
    {
        resource = Request.Path.Value!.EndsWith("/mcp") ? $"{Base}/mcp" : Base,
        authorization_servers = new[] { Base },
        bearer_methods_supported = new[] { "header" },
        resource_name = "ValuePulse",
        resource_documentation = $"{Base}/openapi/v1.json",
    });

    [HttpGet("/.well-known/oauth-authorization-server")]
    public IActionResult AuthorizationServer() => Ok(new
    {
        issuer = Base,
        token_endpoint = $"{Base}/oauth/token",
        grant_types_supported = new[] { "client_credentials" },
        token_endpoint_auth_methods_supported = new[] { "client_secret_basic", "client_secret_post" },
        response_types_supported = Array.Empty<string>(),
        service_documentation = $"{Base}/openapi/v1.json",
    });
}
