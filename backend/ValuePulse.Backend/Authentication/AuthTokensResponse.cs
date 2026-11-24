namespace ValuePulse.Backend.API.Authentication
{
    public sealed class AuthTokensResponse
    {
        public string AccessToken { get; set; } = string.Empty;
        public string TokenType { get; set; } = "Bearer";
        public int ExpiresInSeconds { get; set; }
        public long UserId { get; set; }
    }
}
