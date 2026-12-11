using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.Auth;

public sealed class BffAuthDiagnostics : IBffAuthDiagnostics
{
    private readonly ILogger<BffAuthDiagnostics> _logger;

    public BffAuthDiagnostics(ILogger<BffAuthDiagnostics> logger)
    {
        _logger = logger;
    }

    public void LogMicrosoftMessageReceived(MessageReceivedContext context)
    {
        var request = context.Request;
        _logger.LogInformation(
            "[BFF-DIAG] Microsoft /signin-microsoft hit: Scheme={Scheme}, Host={Host}, Path={Path}, Query={Query}, HasCorrelationCookie={HasCorrelationCookie}",
            LogSafe.Clean(request.Scheme),
            LogSafe.Clean(request.Host),
            LogSafe.Clean(request.Path),
            LogSafe.Clean(request.QueryString),
            request.Cookies.Any(c => c.Key.StartsWith(".AspNetCore.Correlation.", StringComparison.OrdinalIgnoreCase)));
    }

    public void LogMicrosoftTokenValidated(TokenValidatedContext context)
    {
        var claims = context.Principal?.Claims.Select(c => $"{c.Type}={c.Value}").ToList() ?? [];
        _logger.LogInformation(
            "[BFF-DIAG] Microsoft token validated. Subject={Subject}, Email={Email}, Claims=[{Claims}]",
            context.Principal?.FindFirstValue("oid")
                ?? context.Principal?.FindFirstValue("sub")
                ?? "(missing)",
            context.Principal?.FindFirstValue(ClaimTypes.Email)
                ?? context.Principal?.FindFirstValue("preferred_username")
                ?? "(missing)",
            string.Join("; ", claims));
    }

    public void LogMicrosoftRemoteFailure(RemoteFailureContext context)
    {
        _logger.LogError(
            context.Failure,
            "[BFF-DIAG] Microsoft remote login failure. Message={Message}, RequestPath={RequestPath}, Query={Query}",
            context.Failure?.Message,
            LogSafe.Clean(context.Request.Path),
            LogSafe.Clean(context.Request.QueryString));
    }

    public void LogMicrosoftAccessDenied(AccessDeniedContext context)
    {
        _logger.LogWarning(
            "[BFF-DIAG] Microsoft access denied. RequestPath={RequestPath}, Query={Query}",
            LogSafe.Clean(context.Request.Path),
            LogSafe.Clean(context.Request.QueryString));
    }

    public void LogGitHubRedirectToAuthorizationEndpoint(RedirectContext<OAuthOptions> context)
    {
        var request = context.Request;
        _logger.LogInformation(
            "[BFF-DIAG] GitHub redirect to authorization endpoint. RequestScheme={Scheme}, Host={Host}, RedirectUri={RedirectUri}, Scope={Scope}",
            LogSafe.Clean(request.Scheme),
            LogSafe.Clean(request.Host),
            context.RedirectUri,
            string.Join(",", context.Options.Scope));
    }

    public void LogGitHubCreatingTicket(OAuthCreatingTicketContext context)
    {
        var principal = context.Principal;
        _logger.LogInformation(
            "[BFF-DIAG] GitHub creating ticket. ProviderKey={ProviderKey}, Email={Email}, Name={Name}, AccessTokenPresent={AccessTokenPresent}",
            principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal?.FindFirstValue("id") ?? "(missing)",
            principal?.FindFirstValue(ClaimTypes.Email)
                ?? principal?.FindFirstValue("email")
                ?? "(missing)",
            principal?.FindFirstValue(ClaimTypes.Name)
                ?? principal?.FindFirstValue("login")
                ?? "(missing)",
            !string.IsNullOrEmpty(context.AccessToken));
    }

    public void LogGitHubRemoteFailure(RemoteFailureContext context)
    {
        _logger.LogError(
            context.Failure,
            "[BFF-DIAG] GitHub remote login failure. Message={Message}, RequestPath={RequestPath}, Query={Query}",
            context.Failure?.Message,
            LogSafe.Clean(context.Request.Path),
            LogSafe.Clean(context.Request.QueryString));
    }

    public void LogGitHubAccessDenied(AccessDeniedContext context)
    {
        _logger.LogWarning(
            "[BFF-DIAG] GitHub access denied. RequestPath={RequestPath}, Query={Query}",
            LogSafe.Clean(context.Request.Path),
            LogSafe.Clean(context.Request.QueryString));
    }
}
