namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>GitHub OAuth: the SPA completes the OAuth code flow and sends the user access token here; we call the GitHub user API.</summary>
    public sealed class GitHubAuthOptions
    {
        public const string SectionName = "Authentication:GitHub";

        /// <summary>Required User-Agent for api.github.com (GitHub rejects missing or generic agents).</summary>
        public string UserAgent { get; set; } = "ValuePulse.Backend/1.0";
    }
}
