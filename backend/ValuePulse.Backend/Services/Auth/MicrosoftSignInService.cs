using System.Security.Claims;
using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class MicrosoftSignInService : IMicrosoftSignInService
    {
        private readonly IMicrosoftIdTokenValidator _microsoftValidator;
        private readonly IUserExternalSignInOrchestrator _orchestrator;

        public MicrosoftSignInService(
            IMicrosoftIdTokenValidator microsoftValidator,
            IUserExternalSignInOrchestrator orchestrator)
        {
            _microsoftValidator = microsoftValidator;
            _orchestrator = orchestrator;
        }

        public async Task<AuthTokensResponse> SignInWithMicrosoftAsync(string idToken, CancellationToken cancellationToken = default)
        {
            var principal = await _microsoftValidator.ValidateAsync(idToken, cancellationToken);
            if (principal is null)
                throw new UnauthorizedAccessException("Invalid Microsoft ID token.");

            var providerKey =
                GetFirstClaim(principal, "oid", "http://schemas.microsoft.com/identity/claims/objectidentifier")
                ?? GetFirstClaim(principal, "sub")
                ?? throw new UnauthorizedAccessException("Microsoft token is missing subject (oid/sub).");

            var email =
                GetFirstClaim(principal, "preferred_username", ClaimTypes.Email, "email", "upn")
                ?? throw new UnauthorizedAccessException("Microsoft token is missing an email or UPN claim.");

            var name = GetFirstClaim(principal, "name", ClaimTypes.Name);
            var picture = GetFirstClaim(principal, "picture");

            return await _orchestrator.SignInAsync(
                AuthProviders.Microsoft,
                providerKey,
                email,
                name,
                picture,
                cancellationToken);
        }

        private static string? GetFirstClaim(ClaimsPrincipal principal, params string[] claimTypes)
        {
            foreach (var t in claimTypes)
            {
                var c = principal.FindFirst(t);
                if (c != null && !string.IsNullOrWhiteSpace(c.Value))
                    return c.Value.Trim();
            }
            return null;
        }
    }
}
