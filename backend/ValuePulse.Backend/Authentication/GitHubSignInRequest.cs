using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.API.Authentication
{
    public sealed class GitHubSignInRequest
    {
        /// <summary>OAuth user access token from the GitHub authorization code flow (not the GitHub ID token).</summary>
        [Required]
        public string AccessToken { get; set; } = string.Empty;
    }
}
