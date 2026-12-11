using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IMicrosoftSignInService
    {
        Task<AuthTokensResponse> SignInWithMicrosoftAsync(string idToken, CancellationToken cancellationToken = default);
    }
}
