using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class MicrosoftIdTokenValidator : IMicrosoftIdTokenValidator
    {
        private readonly MicrosoftAuthOptions _options;
        private ConfigurationManager<OpenIdConnectConfiguration>? _configurationManager;
        private readonly object _configurationLock = new();

        public MicrosoftIdTokenValidator(IOptions<MicrosoftAuthOptions> options)
        {
            _options = options.Value;
        }

        public async Task<System.Security.Claims.ClaimsPrincipal?> ValidateAsync(string idToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(idToken))
                return null;

            var audiences = _options.ClientIds?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            if (audiences is not { Count: > 0 })
                throw new InvalidOperationException(
                    "Authentication:Microsoft:ClientIds must contain at least one application (client) ID.");

            var configurationManager = GetOrCreateConfigurationManager();

            var config = await configurationManager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            var handler = new JwtSecurityTokenHandler();
            var validationParameters = new TokenValidationParameters
            {
                ValidateAudience = true,
                ValidAudiences = audiences,
                ValidateIssuer = true,
                IssuerValidator = ValidateIssuer,
                IssuerSigningKeys = config.SigningKeys,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(5),
            };

            try
            {
                return handler.ValidateToken(idToken, validationParameters, out _);
            }
            catch (SecurityTokenException)
            {
                return null;
            }
        }

        private ConfigurationManager<OpenIdConnectConfiguration> GetOrCreateConfigurationManager()
        {
            if (_configurationManager != null)
                return _configurationManager;

            lock (_configurationLock)
            {
                if (_configurationManager != null)
                    return _configurationManager;

                var tenant = string.IsNullOrWhiteSpace(_options.TenantId) ? "common" : _options.TenantId.Trim();
                var metadataAddress = $"https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration";
                _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    metadataAddress,
                    new OpenIdConnectConfigurationRetriever(),
                    new HttpDocumentRetriever { RequireHttps = true });
                return _configurationManager;
            }
        }

        private static string ValidateIssuer(string issuer, SecurityToken token, TokenValidationParameters parameters)
        {
            if (string.IsNullOrWhiteSpace(issuer))
                throw new SecurityTokenInvalidIssuerException("Issuer is missing.");
            if (!issuer.StartsWith("https://login.microsoftonline.com/", StringComparison.OrdinalIgnoreCase))
                throw new SecurityTokenInvalidIssuerException("Unexpected issuer.");
            return issuer;
        }
    }
}
