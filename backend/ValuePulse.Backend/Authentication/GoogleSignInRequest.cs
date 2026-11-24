using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.API.Authentication
{
    public sealed class GoogleSignInRequest
    {
        /// <summary>Google ID token (JWT) from the client after Google Sign-In.</summary>
        [Required]
        public string IdToken { get; set; } = string.Empty;
    }
}
