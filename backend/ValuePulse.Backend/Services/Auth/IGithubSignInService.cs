using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IGithubSignInService
    {
        Task<AuthTokensResponse> SignInWithGithubAsync(string accessToken, CancellationToken cancellationToken = default);
    }
}
