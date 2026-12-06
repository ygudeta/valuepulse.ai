using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// First sign-in without Google, Microsoft or GitHub: a sign-in link with a long random token, for the one email
/// configured as the installation's administrator (like a notebook server's token link). setup.sh generates both values:
/// <c>Authentication:SetupSignIn:Email</c> and <c>Authentication:SetupSignIn:Token</c> (at least 32 characters). Without
/// both the endpoint is 404. The email signs in as an account of its own (provider "setup"); when no user has that email
/// yet and it is listed in <c>Authentication:Provisioning:BootstrapSuperadminEmails</c> with "setup" among the
/// <c>BootstrapProviders</c>, it becomes the Superadmin of a new company. Remove the token once a real identity
/// provider is configured.
/// </summary>
[ApiController]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class SetupSignInController : ControllerBase
{
    public const string Provider = "setup";
    private const int MinTokenLength = 32;

    private readonly IConfiguration _cfg;
    private readonly ILogger<SetupSignInController> _log;

    public SetupSignInController(IConfiguration cfg, ILogger<SetupSignInController> log)
    {
        _cfg = cfg;
        _log = log;
    }

    [HttpGet("bff/setup-signin")]
    public async Task<IActionResult> SignIn(
        [FromQuery] string? token,
        [FromServices] IExternalAccountLinker linker,
        [FromServices] IBffReturnUrlValidator returnUrls)
    {
        var email = _cfg["Authentication:SetupSignIn:Email"]?.Trim();
        var expected = _cfg["Authentication:SetupSignIn:Token"];
        if (string.IsNullOrEmpty(email) || !email.Contains('@') || string.IsNullOrEmpty(expected) || expected.Length < MinTokenLength)
            return NotFound();

        if (string.IsNullOrEmpty(token) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(expected)))
        {
            _log.LogWarning("Setup sign-in refused: wrong token from {Ip}", HttpContext.Connection.RemoteIpAddress);
            await Task.Delay(Random.Shared.Next(300, 900));
            return Unauthorized(new { message = "This sign-in link is not valid. Run ./setup.sh signin-link to print the current one." });
        }

        try
        {
            var linked = await linker.LinkOrGetUserAsync(Provider, $"{Provider}:{email.ToLowerInvariant()}", email, null, null,
                HttpContext.RequestAborted, new IdpFacts(EmailVerified: true));
            var principal = ApplicationSessionPrincipalFactory.Create(linked.User, linked.Role);
            if (principal.Identity is System.Security.Claims.ClaimsIdentity id)
                id.AddClaim(new System.Security.Claims.Claim("vp_idp", Provider));
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }

        return Redirect(returnUrls.GetSafeReturnUrl(null) ?? "/");
    }
}
