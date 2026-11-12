using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class GithubSignInService : IGithubSignInService
    {
        private readonly IGithubAccessTokenValidator _githubValidator;
        private readonly IUserExternalSignInOrchestrator _orchestrator;

        public GithubSignInService(
            IGithubAccessTokenValidator githubValidator,
            IUserExternalSignInOrchestrator orchestrator)
        {
            _githubValidator = githubValidator;
            _orchestrator = orchestrator;
        }

        public async Task<AuthTokensResponse> SignInWithGithubAsync(string accessToken, CancellationToken cancellationToken = default)
        {
            var info = await _githubValidator.ValidateAndGetUserAsync(accessToken, cancellationToken);
            if (info is null)
                throw new UnauthorizedAccessException("Invalid GitHub access token or no verified email available.");

            return await _orchestrator.SignInAsync(
                AuthProviders.GitHub,
                info.ProviderKey,
                info.Email,
                info.Name,
                info.AvatarUrl,
                cancellationToken);
        }
    }
}
