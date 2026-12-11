using System.Net.Http.Headers;
using System.Text.Json;
using System.Text;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Search;

namespace ValuePulse.Backend.API.Service
{
    public class OpenAISearch : IWebSearchProvider
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<OpenAISearch> _logger;
        private readonly string _apiKey;
        private readonly string _modelId;
        private const string Endpoint = "https://api.openai.com/v1/responses";

        public OpenAISearch(
            IHttpClientFactory httpClientFactory,
            IConfiguration config,
            ILogger<OpenAISearch> logger)
        {

            _httpClient = httpClientFactory.CreateClient();

            _logger = logger;

            _apiKey = config["OpenAi:Key"]
                ?? throw new ArgumentNullException("OpenAi:Key is missing");
            _modelId = config["OpenAi:ModelId"] ?? "gpt-4o";
        }

        public async Task<List<SourceReference>> SearchAsync(string query)
        {
            _logger.LogInformation($"Executing OpenAI Native Web Search: {query}");

            var requestBody = new
            {
                model = _modelId,
                input = query,
                tools = new[]
                {
                    new
                    {
                        type = "web_search",
                        //type = "web_search_preview",
                        search_context_size = "medium"
                    }
                }
            };

            try
            {
                var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

                // FIX: Experimental endpoints often require this header
                request.Headers.Add("OpenAI-Beta", "assistants=v2");

                request.Content = new StringContent(
                    JsonSerializer.Serialize(requestBody),
                    Encoding.UTF8,
                    "application/json");

                var response = await _httpClient.SendAsync(request);

                // Detailed error logging
                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogError($"OpenAI API Error ({response.StatusCode}): {error}");
                    return new List<SourceReference>();
                }

                var json = await response.Content.ReadAsStringAsync();
                return ParseResponse(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OpenAI native web search failed");
                return new List<SourceReference>();
            }
        }

        private List<SourceReference> ParseResponse(string json)
        {
            var results = new List<SourceReference>();

            try
            {
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("output", out var outputArray))
                    return results;

                var sb = new StringBuilder();

                foreach (var output in outputArray.EnumerateArray())
                {
                    // Check if 'type' exists before accessing
                    if (output.TryGetProperty("type", out var type) && type.GetString() == "message")
                    {
                        if (output.TryGetProperty("content", out var contentArray))
                        {
                            foreach (var content in contentArray.EnumerateArray())
                            {
                                // FIX: The API returns "text", not "output_text" in most versions
                                var contentType = content.GetProperty("type").GetString();
                                if (contentType == "text" || contentType == "output_text")
                                {
                                    if (content.TryGetProperty("text", out var textVal))
                                    {
                                        sb.AppendLine(textVal.GetString());
                                    }
                                }
                            }
                        }
                    }
                }

                if (sb.Length > 0)
                {
                    results.Add(new SourceReference
                    {
                        Id = 1,
                        Title = "OpenAI Native Web Search",
                        Url = "https://openai.com", // Native search hides URLs in this mode
                        Snippet = sb.ToString()
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse OpenAI response JSON");
            }

            return results;
        }
    }

}

