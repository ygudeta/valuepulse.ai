using Microsoft.Extensions.Options;

namespace ValuePulse.Backend.API.Configuration
{
    public sealed class ApiJwtOptionsValidator : IValidateOptions<ApiJwtOptions>
    {
        public ValidateOptionsResult Validate(string? name, ApiJwtOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.Issuer))
                return ValidateOptionsResult.Fail("Jwt:Issuer is required.");
            if (string.IsNullOrWhiteSpace(options.Audience))
                return ValidateOptionsResult.Fail("Jwt:Audience is required.");
            if (string.IsNullOrWhiteSpace(options.SigningKey) || options.SigningKey.Length < 32)
                return ValidateOptionsResult.Fail("Jwt:SigningKey must be at least 32 characters (use a cryptographically random secret).");
            if (options.AccessTokenExpirationMinutes < 1 || options.AccessTokenExpirationMinutes > 24 * 60)
                return ValidateOptionsResult.Fail("Jwt:AccessTokenExpirationMinutes must be between 1 and 1440.");
            return ValidateOptionsResult.Success;
        }
    }
}
