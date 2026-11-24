using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenAI.Chat;

namespace ValuePulse.Backend.Connectors.AI
{

    public class WebSearchToolService
    {
        private readonly IWebSearchProvider _searchProvider;
        private readonly ILogger<WebSearchToolService> _logger;

        public WebSearchToolService(IWebSearchProvider searchProvider, ILogger<WebSearchToolService> logger)
        {
            _searchProvider = searchProvider;
            _logger = logger;
        }

        // 1. Definition: Tells OpenAI "I have a tool called perform_web_search"
        public ChatTool GetToolDefinition()
        {
            return ChatTool.CreateFunctionTool(
                functionName: "perform_web_search",
                functionDescription: "Searches the web for real-time information, news, market data, or external entity details.",
                functionParameters: BinaryData.FromObjectAsJson(new
                {
                    type = "object",
                    properties = new
                    {
                        query = new
                        {
                            type = "string",
                            description = "The search query optimized for a search engine (e.g. 'Snowflake stock price history', 'Oracle latest acquisitions')."
                        }
                    },
                    required = new[] { "query" }
                })
            );
        }

        // 2. Execution: Called when OpenAI decides to use the tool
        public async Task<string> ExecuteSearchToolAsync(string argumentsJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(argumentsJson);
                if (!doc.RootElement.TryGetProperty("query", out var queryProp))
                    return "Error: No query provided.";

                string query = queryProp.GetString() ?? "";

                // Call the real Exa provider
                var results = await _searchProvider.SearchAsync(query);

                // Return raw JSON to the AI so it can read the content
                return JsonSerializer.Serialize(results);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Web search execution failed.");
                return JsonSerializer.Serialize(new { error = "Failed to fetch search results." });
            }
        }
    }

}
