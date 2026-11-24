using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>BFF entrypoints: OAuth/OIDC challenges, antiforgery token for cookie-authenticated API calls, logout.</summary>
[ApiController]
[Route("bff")]
[AllowAnonymous]
public sealed class BffAuthController : ControllerBase
{
    [HttpGet("antiforgery")]
    [IgnoreAntiforgeryToken]
    public IActionResult GetAntiforgeryToken([FromServices] IAntiforgery antiforgery, [FromServices] IOptions<AntiforgeryOptions> antiforgeryOptions)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { headerName = antiforgeryOptions.Value.HeaderName, token = tokens.RequestToken });
    }

    [HttpGet("login/{provider}")]
    [IgnoreAntiforgeryToken]
    public IActionResult Login(
        string provider,
        [FromQuery] string? returnUrl,
        [FromServices] IBffReturnUrlValidator returnUrls,
        [FromServices] IOptions<BffAuthenticationOptions> bffOptions)
    {
        var providerKey = provider.Trim().ToLowerInvariant();
        var scheme = providerKey switch
        {
            AuthProviders.Google => GoogleDefaults.AuthenticationScheme,
            AuthProviders.Microsoft => ValuePulseAuthSchemes.Microsoft,
            AuthProviders.GitHub => ValuePulseAuthSchemes.GitHub,
            _ => null,
        };

        if (scheme is null)
            return NotFound(new { message = "Unknown provider. Use google, microsoft, or github." });

        var bff = bffOptions.Value;
        var configured = providerKey switch
        {
            AuthProviders.Google => !string.IsNullOrWhiteSpace(bff.Google.ClientId),
            AuthProviders.Microsoft => !string.IsNullOrWhiteSpace(bff.Microsoft.ClientId),
            AuthProviders.GitHub => !string.IsNullOrWhiteSpace((bff.UseProductionGitHub ? bff.GitHubProduction : bff.GitHub).ClientId),
            _ => false,
        };
        if (!configured)
        {
            var sectionName = providerKey switch
            {
                AuthProviders.Google => "Google",
                AuthProviders.Microsoft => "Microsoft",
                AuthProviders.GitHub => bff.UseProductionGitHub ? "GitHubProduction" : "GitHub",
                _ => providerKey,
            };
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = $"BFF login for '{providerKey}' is not configured. Set Authentication:Bff:{sectionName}:ClientId and ClientSecret (e.g. user secrets).",
            });
        }

        var safe = returnUrls.GetSafeReturnUrl(returnUrl);
        if (string.IsNullOrEmpty(safe))
            return BadRequest(new { message = "No allowlisted return URL. Set Authentication:Bff:AllowedReturnUrlHosts / DefaultReturnUrl or Cors:PlatformOrigins." });

        return Challenge(new AuthenticationProperties { RedirectUri = safe }, scheme);
    }

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new { message = "Signed out." });
    }

    /// <summary>Development/testing logout without antiforgery validation. Not for production use.</summary>
    [HttpPost("logout-unsafe")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> LogoutUnsafe()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new { message = "Signed out (development mode)." });
    }

    /// <summary>Probe cookie session (for SPA / demo after redirect from IdP).</summary>
    [HttpGet("session")]
    [Authorize]
    public IActionResult Session()
    {
        return Ok(new
        {
            userId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            email = User.FindFirstValue(ClaimTypes.Email),
            name = User.FindFirstValue(ClaimTypes.Name),
            companyId = User.FindFirstValue("company_id"),
            roleId = User.FindFirstValue("role_id"),
        });
    }

    /// <summary>Development diagnostic: dumps all claims including scope claims.</summary>
    [HttpGet("debug/claims")]
    [Authorize]
    [IgnoreAntiforgeryToken]
    public IActionResult DebugClaims()
    {
        return Ok(new
        {
            isAuthenticated = User.Identity?.IsAuthenticated ?? false,
            authType = User.Identity?.AuthenticationType,
            userId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            companyId = User.FindFirstValue("company_id"),
            roleId = User.FindFirstValue("role_id"),
            roleName = User.FindFirstValue("role_name"),
            scopes = User.Claims
                .Where(c => c.Type == "scope")
                .Select(c => c.Value)
                .ToList(),
            allClaims = User.Claims.Select(c => new { c.Type, c.Value }).ToList(),
        });
    }
}
