using System.Security.Claims;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IMicrosoftIdTokenValidator
    {
        Task<ClaimsPrincipal?> ValidateAsync(string idToken, CancellationToken cancellationToken = default);
    }
}
