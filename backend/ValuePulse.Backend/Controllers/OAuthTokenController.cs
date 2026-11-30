using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// OAuth 2.0 token endpoint (RFC 6749 §4.4, client credentials) for integrations. Send
/// <c>grant_type=client_credentials</c> with <c>client_id</c>/<c>client_secret</c> as form fields or HTTP Basic;
/// the answer is a bearer token for the API and MCP (<c>Authorization: Bearer …</c>).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("oauth/token")]
public sealed class OAuthTokenController : ControllerBase
{
    private readonly ServicePrincipalService _sp;
    public OAuthTokenController(ServicePrincipalService sp) => _sp = sp;

    [HttpPost]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> Token([FromForm(Name = "grant_type")] string? grantType, [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        var basic = Request.Headers.Authorization.ToString();
        if (basic.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var pair = Encoding.UTF8.GetString(Convert.FromBase64String(basic[6..].Trim())).Split(':', 2);
                clientId = Uri.UnescapeDataString(pair[0]);
                clientSecret = pair.Length > 1 ? Uri.UnescapeDataString(pair[1]) : null;
            }
            catch (FormatException) { return Error(400, "invalid_request", "Malformed Basic authorization."); }
        }
        if (!string.Equals(grantType, "client_credentials", StringComparison.Ordinal))
            return Error(400, "unsupported_grant_type", "Only client_credentials is supported.");
        var r = await _sp.IssueAsync(clientId, clientSecret, HttpContext.Connection.RemoteIpAddress?.ToString());
        if (r.Error != null)
        {
            if (r.Error == "invalid_client") Response.Headers.WWWAuthenticate = "Basic realm=\"ValuePulse\"";
            return Error(r.Error == "invalid_client" ? 401 : 400, r.Error, r.ErrorDescription);
        }
        return Ok(new { access_token = r.AccessToken, token_type = "Bearer", expires_in = r.ExpiresIn });
    }

    private ObjectResult Error(int status, string error, string? description) =>
        StatusCode(status, new { error, error_description = description });
}
