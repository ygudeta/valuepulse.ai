using ValuePulse.Backend.API.Authentication;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class GoogleSignInService : IGoogleSignInService
    {
        private readonly IGoogleIdTokenValidator _googleValidator;
        private readonly IUserExternalSignInOrchestrator _orchestrator;

        public GoogleSignInService(
            IGoogleIdTokenValidator googleValidator,
            IUserExternalSignInOrchestrator orchestrator)
        {
            _googleValidator = googleValidator;
            _orchestrator = orchestrator;
        }

        public async Task<AuthTokensResponse> SignInWithGoogleAsync(string idToken, CancellationToken cancellationToken = default)
        {
            var payload = await _googleValidator.ValidateAsync(idToken, cancellationToken);
            if (payload is null)
                throw new UnauthorizedAccessException("Invalid Google ID token.");

            if (payload.EmailVerified != true || string.IsNullOrWhiteSpace(payload.Email))
                throw new UnauthorizedAccessException("Google account email is not verified.");

            var providerKey = payload.Subject;
            var email = payload.Email;
            var name = payload.Name;
            var picture = payload.Picture;

            return await _orchestrator.SignInAsync(
                AuthProviders.Google,
                providerKey,
                email,
                name,
                picture,
                cancellationToken);
        }
    }
}
