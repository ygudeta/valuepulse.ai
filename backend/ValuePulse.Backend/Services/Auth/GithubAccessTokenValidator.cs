using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;

namespace ValuePulse.Backend.API.Services.Auth
{
    public sealed class GithubAccessTokenValidator : IGithubAccessTokenValidator
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly GitHubAuthOptions _options;

        public GithubAccessTokenValidator(IHttpClientFactory httpClientFactory, IOptions<GitHubAuthOptions> options)
        {
            _httpClientFactory = httpClientFactory;
            _options = options.Value;
        }

        public async Task<GithubUserInfo?> ValidateAndGetUserAsync(string accessToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(accessToken))
                return null;

            var client = _httpClientFactory.CreateClient("github-auth");
            var user = await GetUserAsync(client, accessToken, cancellationToken);
            if (user is null)
                return null;

            var email = user.Email;
            if (string.IsNullOrWhiteSpace(email))
            {
                email = await GetPrimaryVerifiedEmailAsync(client, accessToken, cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(email))
                return null;

            return new GithubUserInfo
            {
                ProviderKey = user.Id.ToString(CultureInfo.InvariantCulture),
                Email = email.Trim(),
                Name = string.IsNullOrWhiteSpace(user.Name) ? user.Login : user.Name,
                AvatarUrl = user.AvatarUrl,
            };
        }

        private async Task<GithubUserApiModel?> GetUserAsync(HttpClient client, string accessToken, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<GithubUserApiModel>(stream, JsonOptions, ct);
        }

        private async Task<string?> GetPrimaryVerifiedEmailAsync(HttpClient client, string accessToken, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var emails = await JsonSerializer.DeserializeAsync<List<GithubEmailApiModel>>(stream, JsonOptions, ct);
            if (emails is null || emails.Count == 0)
                return null;
            var primaryVerified = emails.FirstOrDefault(e => e.Primary && e.Verified && !string.IsNullOrWhiteSpace(e.Email));
            if (primaryVerified?.Email is not null)
                return primaryVerified.Email;
            var anyVerified = emails.FirstOrDefault(e => e.Verified && !string.IsNullOrWhiteSpace(e.Email));
            return anyVerified?.Email;
        }

        private sealed class GithubUserApiModel
        {
            public long Id { get; set; }
            public string Login { get; set; } = string.Empty;
            public string? Email { get; set; }
            public string? Name { get; set; }

            [JsonPropertyName("avatar_url")]
            public string? AvatarUrl { get; set; }
        }

        private sealed class GithubEmailApiModel
        {
            public string? Email { get; set; }
            public bool Primary { get; set; }
            public bool Verified { get; set; }
        }
    }
}
