namespace ValuePulse.Backend.API.Configuration;

/// <summary>Server-side OAuth (BFF) credentials and cookie session settings. Bound from <c>Authentication:Bff</c>.</summary>
public sealed class BffAuthenticationOptions
{
    public const string SectionName = "Authentication:Bff";

    /// <summary>Cookie session settings.</summary>
    public CookieOptions Cookie { get; set; } = new();

    /// <summary>
    /// Host:port or host-only allowlist for <c>returnUrl</c> after login (no scheme). Examples: <c>localhost:5173</c>, <c>app.valuepulse.com</c>.
    /// Prevents open redirects. Must include every SPA origin users return to.
    /// </summary>
    public string[] AllowedReturnUrlHosts { get; set; } = [];

    /// <summary>Optional: require return path to start with one of these (e.g. <c>/</c>, <c>/app</c>). Empty = any path.</summary>
    public string[] AllowedReturnUrlPathPrefixes { get; set; } = [];

    /// <summary>Used when <c>returnUrl</c> is missing or not allowlisted (must itself be allowlisted).</summary>
    public string? DefaultReturnUrl { get; set; }

    public BffGoogleOAuthOptions Google { get; set; } = new();
    public BffMicrosoftOAuthOptions Microsoft { get; set; } = new();
    public BffGitHubOAuthOptions GitHub { get; set; } = new();

    /// <summary>
    /// Production GitHub OAuth app (api.valuepulse.ai). Activated only when
    /// <see cref="UseProductionGitHub"/> is true; otherwise staging (<see cref="GitHub"/>) is used.
    /// Both apps share the <c>/signin-github</c> callback path on different hosts, so only one can be
    /// registered per backend instance.
    /// </summary>
    public BffGitHubOAuthOptions GitHubProduction { get; set; } = new();

    /// <summary>
    /// When true, the active GitHub handler binds credentials from <see cref="GitHubProduction"/>
    /// (api.valuepulse.ai). When false (default), staging credentials from <see cref="GitHub"/>
    /// (apistaging.valuepulse.ai) are used.
    /// </summary>
    public bool UseProductionGitHub { get; set; }

    public sealed class CookieOptions
    {
        public string CookieName { get; set; } = "ValuePulse.Auth";
        public int ExpireMinutes { get; set; } = 480;
        public int SlidingExpirationMinutes { get; set; } = 60;
    }

    public sealed class BffGoogleOAuthOptions
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;
    }

    public sealed class BffMicrosoftOAuthOptions
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;

        /// <summary><c>common</c>, <c>organizations</c>, or tenant GUID.</summary>
        public string TenantId { get; set; } = "common";
    }

    public sealed class BffGitHubOAuthOptions
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientSecret { get; set; } = string.Empty;
    }
}
