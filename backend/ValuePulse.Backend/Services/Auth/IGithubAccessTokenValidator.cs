namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class GithubUserInfo
    {
        public required string ProviderKey { get; init; }
        public required string Email { get; init; }
        public string? Name { get; init; }
        public string? AvatarUrl { get; init; }
    }

    public interface IGithubAccessTokenValidator
    {
        Task<GithubUserInfo?> ValidateAndGetUserAsync(string accessToken, CancellationToken cancellationToken = default);
    }
}
