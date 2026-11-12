using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using ValuePulse.Backend.Models.AI;
using global::ValuePulse.Backend.Models.API.Search;

namespace ValuePulse.Backend.Connectors.AI
{
    public interface IWebSearchProvider
    {
        Task<List<SourceReference>> SearchAsync(string query);
    }


    public class ExaSearchProvider : IWebSearchProvider
    {
        private readonly HttpClient _httpClient;
        private readonly string _apiKey;

        public ExaSearchProvider(HttpClient httpClient, IConfiguration config)
        {
            _httpClient = httpClient;
            _apiKey = config["Exa:ApiKey"]; // Ensure this is in appsettings
        }

        public async Task<List<SourceReference>> SearchAsync(string query)
        {
            var requestPayload = new
            {
                query = query,
                numResults = 5,
                useAutoprompt = true, // Exa feature: optimizes user queries automatically
                contents = new { text = true } // We need the text for the LLM to read
            };

            var request = new HttpRequestMessage(HttpMethod.Post, "https://api.exa.ai/search");
            request.Headers.Add("x-api-key", _apiKey);
            request.Content = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");

            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) return new List<SourceReference>();

            var jsonString = await response.Content.ReadAsStringAsync();
            var exaData = JsonSerializer.Deserialize<ExaResponse>(jsonString);

            // Map to our standard SourceReference
            var sources = new List<SourceReference>();
            int idCounter = 1;

            if (exaData?.Results != null)
            {
                foreach (var r in exaData.Results)
                {
                    sources.Add(new SourceReference
                    {
                        Id = idCounter++,
                        Title = r.Title ?? "Unknown",
                        Url = r.Url,
                        Snippet = r.Text?.Length > 400 ? r.Text.Substring(0, 400) + "..." : r.Text
                    });
                }
            }
            return sources;
        }

        // Internal mapping classes
        private class ExaResponse { [JsonPropertyName("results")] public List<ExaResult>? Results { get; set; } }
        private class ExaResult { [JsonPropertyName("title")] public string? Title { get; set; } [JsonPropertyName("url")] public string Url { get; set; } [JsonPropertyName("text")] public string? Text { get; set; } }
    }
}
