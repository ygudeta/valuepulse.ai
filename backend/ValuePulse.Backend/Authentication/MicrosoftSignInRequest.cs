using System.ComponentModel.DataAnnotations;

namespace ValuePulse.Backend.API.Authentication
{
    public sealed class MicrosoftSignInRequest
    {
        /// <summary>Microsoft Entra ID ID token (JWT) from MSAL / SPA.</summary>
        [Required]
        public string IdToken { get; set; } = string.Empty;
    }
}
