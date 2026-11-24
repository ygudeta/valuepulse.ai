namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>First-party API JWT settings (Bearer tokens issued after external login).</summary>
    public sealed class ApiJwtOptions
    {
        public const string SectionName = "Jwt";

        public string Issuer { get; set; } = string.Empty;
        public string Audience { get; set; } = string.Empty;

        /// <summary>Symmetric key for HMAC-SHA256 signing (use a long random secret; prefer user secrets / Key Vault in production).</summary>
        public string SigningKey { get; set; } = string.Empty;

        public int AccessTokenExpirationMinutes { get; set; } = 60;
    }
}
