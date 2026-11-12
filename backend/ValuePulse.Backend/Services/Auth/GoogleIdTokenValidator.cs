using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class GoogleIdTokenValidator : IGoogleIdTokenValidator
    {
        private readonly GoogleAuthOptions _options;

        public GoogleIdTokenValidator(IOptions<GoogleAuthOptions> options)
        {
            _options = options.Value;
        }

        public async Task<GoogleJsonWebSignature.Payload?> ValidateAsync(string idToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(idToken))
                return null;

            var audiences = _options.ClientIds?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (audiences is null || audiences.Count == 0)
                throw new InvalidOperationException("Authentication:Google:ClientIds must be configured with at least one OAuth client ID.");

            var settings = new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = audiences
            };

            try
            {
                return await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            }
            catch (InvalidJwtException)
            {
                return null;
            }
        }
    }
}
