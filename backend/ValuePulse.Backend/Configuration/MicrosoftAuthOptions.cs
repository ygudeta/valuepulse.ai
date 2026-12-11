namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>Microsoft Entra ID (Azure AD) v2.0 ID tokens from MSAL / SPA.</summary>
    public sealed class MicrosoftAuthOptions
    {
        public const string SectionName = "Authentication:Microsoft";

        /// <summary>Directory tenant: <c>common</c>, <c>organizations</c>, <c>consumers</c>, or a tenant GUID.</summary>
        public string TenantId { get; set; } = "common";

        /// <summary>Application (client) ID(s) allowed as the token audience (<c>aud</c>).</summary>
        public string[] ClientIds { get; set; } = [];
    }
}
