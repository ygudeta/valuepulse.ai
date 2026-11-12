using Google.Apis.Auth;

namespace ValuePulse.Backend.API.Services.Auth
{
    public interface IGoogleIdTokenValidator
    {
        /// <summary>Validates a Google ID token and returns the payload, or null if invalid.</summary>
        Task<GoogleJsonWebSignature.Payload?> ValidateAsync(string idToken, CancellationToken cancellationToken = default);
    }
}
