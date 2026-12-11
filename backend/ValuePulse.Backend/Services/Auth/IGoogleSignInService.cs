using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IGoogleSignInService
    {
        Task<AuthTokensResponse> SignInWithGoogleAsync(string idToken, CancellationToken cancellationToken = default);
    }
}
