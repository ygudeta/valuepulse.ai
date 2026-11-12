using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class UserExternalSignInOrchestrator : IUserExternalSignInOrchestrator
    {
        private readonly IExternalAccountLinker _linker;
        private readonly IAccessTokenIssuer _tokenIssuer;

        public UserExternalSignInOrchestrator(
            IExternalAccountLinker linker,
            IAccessTokenIssuer tokenIssuer)
        {
            _linker = linker;
            _tokenIssuer = tokenIssuer;
        }

        public async Task<AuthTokensResponse> SignInAsync(
            string provider,
            string providerKey,
            string email,
            string? name,
            string? picture,
            CancellationToken cancellationToken = default)
        {
            var linked = await _linker.LinkOrGetUserAsync(provider, providerKey, email, name, picture, cancellationToken);
            var (token, expiresIn) = _tokenIssuer.CreateAccessToken(linked.User, linked.Role);

            return new AuthTokensResponse
            {
                AccessToken = token,
                TokenType = "Bearer",
                ExpiresInSeconds = expiresIn,
                UserId = linked.User.Id,
            };
        }
    }
}
