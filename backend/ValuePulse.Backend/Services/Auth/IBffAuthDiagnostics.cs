using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace ValuePulse.Backend.API.Services.Auth;

public interface IBffAuthDiagnostics
{
    void LogMicrosoftMessageReceived(MessageReceivedContext context);
    void LogMicrosoftTokenValidated(TokenValidatedContext context);
    void LogMicrosoftRemoteFailure(RemoteFailureContext context);
    void LogMicrosoftAccessDenied(AccessDeniedContext context);
    void LogGitHubRedirectToAuthorizationEndpoint(RedirectContext<OAuthOptions> context);
    void LogGitHubCreatingTicket(OAuthCreatingTicketContext context);
    void LogGitHubRemoteFailure(RemoteFailureContext context);
    void LogGitHubAccessDenied(AccessDeniedContext context);
}
