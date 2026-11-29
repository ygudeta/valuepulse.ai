using System.Text;
using Microsoft.Extensions.Options;

namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>
    /// Refuses to start with a signing key anyone could know: empty, the repository placeholder, shorter than 32 bytes,
    /// or (outside Development) a guessable one. A forged token with a known key would sign in as anyone.
    /// Make one with: <c>openssl rand -base64 48</c> and set it as <c>Jwt__SigningKey</c> (env, user-secrets or a vault).
    /// </summary>
    public sealed class ApiJwtOptionsValidator : IValidateOptions<ApiJwtOptions>
    {
        private static readonly string[] Guessable =
            { "change", "secret", "example", "placeholder", "password", "default", "valuepulse", "dev", "test", "sample", "your", "1234", "abcd" };

        private readonly IHostEnvironment _env;
        private readonly ILogger<ApiJwtOptionsValidator> _log;

        public ApiJwtOptionsValidator(IHostEnvironment env, ILogger<ApiJwtOptionsValidator> log)
        {
            _env = env;
            _log = log;
        }

        /// <summary>Why the key is unsafe, or null. <paramref name="strict"/> adds the guessable-key checks.</summary>
        public static string? Problem(string? key, bool strict)
        {
            if (string.IsNullOrWhiteSpace(key)) return "Jwt:SigningKey is not set.";
            if (key.StartsWith("__") || key.Contains("SET_VIA_ENV", StringComparison.OrdinalIgnoreCase))
                return "Jwt:SigningKey is still the repository placeholder.";
            if (Encoding.UTF8.GetByteCount(key) < 32) return "Jwt:SigningKey must be at least 32 bytes.";
            if (!strict) return null;
            var lower = key.ToLowerInvariant();
            var word = Guessable.FirstOrDefault(w => lower.Contains(w));
            if (word != null) return $"Jwt:SigningKey looks guessable (contains \"{word}\").";
            if (key.Distinct().Count() < 16) return "Jwt:SigningKey has too few distinct characters to be random.";
            return null;
        }

        public ValidateOptionsResult Validate(string? name, ApiJwtOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.Issuer))
                return ValidateOptionsResult.Fail("Jwt:Issuer is required.");
            if (string.IsNullOrWhiteSpace(options.Audience))
                return ValidateOptionsResult.Fail("Jwt:Audience is required.");
            var strict = !_env.IsDevelopment();
            var problem = Problem(options.SigningKey, strict);
            if (problem != null)
                return ValidateOptionsResult.Fail(problem + " Generate one with `openssl rand -base64 48` and set Jwt__SigningKey.");
            if (!strict && Problem(options.SigningKey, strict: true) is { } weak)
                _log.LogWarning("Development only: {Problem} Production refuses to start with a key like this.", weak);
            if (options.AccessTokenExpirationMinutes < 1 || options.AccessTokenExpirationMinutes > 24 * 60)
                return ValidateOptionsResult.Fail("Jwt:AccessTokenExpirationMinutes must be between 1 and 1440.");
            return ValidateOptionsResult.Success;
        }
    }
}
