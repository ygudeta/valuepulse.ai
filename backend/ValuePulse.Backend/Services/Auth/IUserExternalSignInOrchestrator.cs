using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    /// <summary>Shared link-or-match flow for Google, GitHub, Microsoft, etc.</summary>
    public interface IUserExternalSignInOrchestrator
    {
        Task<AuthTokensResponse> SignInAsync(
            string provider,
            string providerKey,
            string email,
            string? name,
            string? picture,
            CancellationToken cancellationToken = default);
    }
}
