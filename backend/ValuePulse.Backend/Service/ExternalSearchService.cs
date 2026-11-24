using ValuePulse.Backend.Models.API.Search;
﻿using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Connectors.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Connectors.VectorDB;

namespace ValuePulse.Backend.API.Service
{
    public class ExternalSearchService
    {
        private readonly HttpClient _httpClient;
        private readonly OpenAIService _chat;
        private readonly string _exaApiKey;
        private readonly ILogger<ExternalSearchService> _logger;
        private readonly ClaudeWebSearch _webSearch;

        public ExternalSearchService(
            IOptions<ExternalSearchOptions> options,
            IHttpClientFactory httpClientFactory,
            ILogger<ExternalSearchService> logger,
            ClaudeWebSearch webSearch,
            OpenAIService chat)
        {
            _logger = logger;
            _httpClient = httpClientFactory.CreateClient();
            _exaApiKey = options.Value.ExaApiKey;

            // Search runs through Claude's web search tool; synthesis uses the shared AI layer (Claude by default).
            _webSearch = webSearch;
            _chat = chat;
        }

        /// <summary>The web search as it came back: the search model's findings text and every page it read (title, link, age).</summary>
        public async Task<List<SourceReference>> SearchRawAsync(string query)
        {
            try { return await _webSearch.SearchAsync(query) ?? new List<SourceReference>(); }
            catch (Exception ex) { _logger.LogError(ex, "Web search failed"); return new List<SourceReference>(); }
        }

        public async Task<List<UniversalSearchDocument>> ExecuteWebSearchAsync(string userQuery, string schemaContext = null, bool useOpenAi = false)
        {
            try
            {
                string rawResult;

                // 1. Switch between Exa and OpenAI based on the flag
                if (true)
                {
                    rawResult = await CallOpenAI(userQuery);
                }
                else
                {
                    rawResult = await CallExaApi(userQuery);
                }

                if (string.IsNullOrWhiteSpace(rawResult))
                    return new List<UniversalSearchDocument>();

                // 2. Synthesize using Azure OpenAI (Agentic Step)
                return await SynthesizeToUniversalDoc(userQuery, rawResult, schemaContext);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "External Search Flow Failed");
                return new List<UniversalSearchDocument>();
            }
        }

        private async Task<string> CallExaApi(string query)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "https://api.exa.ai/search");

                request.Headers.Add("x-api-key", _exaApiKey);

                var payload = new
                {
                    query = query,
                    useAutoprompt = true,
                    numResults = 5,
                    contents = new { text = true }
                };

                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exa API Call Failed");
                return null;
            }
        }

        // FIXED: Now uses the injected OpenAISearch provider
        private async Task<string> CallOpenAI(string query)
        {
            try
            {
                // Call the injected OpenAISearch provider
                var results = await _webSearch.SearchAsync(query);

                if (results == null || results.Count == 0)
                    return null;

                // Serialize to JSON string so the Synthesizer can read it just like Exa data
                return JsonSerializer.Serialize(results);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OpenAI Search Call Failed");
                return null;
            }
        }

        private async Task<List<UniversalSearchDocument>> SynthesizeToUniversalDoc(string query, string rawJson, string schemaContext)
        {
            // C# Friendly Prompt: Using a verbatim string literal (@"...")
            // This allows the string to be multi-line.
            // All double-quotes (") inside the string must be escaped by doubling them ("").
            var prompt = $@"
You are a Market Intelligence Analyst.
Your task is to analyze raw web search data and convert it into a structured list of distinct insight documents.

USER QUERY: {query}
CONTEXT SCHEMA: {(string.IsNullOrEmpty(schemaContext) ? "None" : schemaContext)}
RAW DATA: {rawJson}

INSTRUCTIONS:
1.  Carefully analyze the RAW DATA which contains multiple search results.
2.  Identify **2-4 distinct and key findings** that directly address the USER QUERY. Each finding should ideally come from a different source or offer a unique perspective.
3.  For **each distinct finding**, create a separate JSON object within the 'documents' array.
4.  The 'name' for each document should be a concise, compelling title for that specific finding.
5.  The 'description' should be a 1-2 sentence summary, perfect for a preview card. This is what the user will see first.
6.  The 'full_analysis' must be formatted as **PURE HTML**. This can be a more detailed version of the description or include bullet points for clarity.
    - Use <h4> for any headers.
    - Use <ul class='mb-2'> and <li> for lists.
    - Use <b> and <i> for emphasis on key terms or data points.
    - DO NOT include ```html blocks or markdown. The value must be a raw HTML string.
7.  Populate the 'source_urls' array with the direct URL(s) that support each specific finding.
8.  Return ONLY a single, valid JSON object matching the structure below. Do not add any text or explanation before or after the JSON.

{{
  ""documents"": [
    {{
      ""id"": ""web_insight_1"",
      ""type"": ""WebInsight"",
      ""name"": ""Title of the First Distinct Finding"",
      ""description"": ""A brief 1-2 sentence summary of the first key insight."",
      ""additionalPayload"": {{
         ""source_urls"": [""url_of_source_1""],
         ""full_analysis"": ""<h5>Detailed HTML Analysis</h5><p>More details about the first finding...</p>"",
         ""schema_data"": {{}}
      }}
    }},
    {{
      ""id"": ""web_insight_2"",
      ""type"": ""WebInsight"",
      ""name"": ""Title of the Second Distinct Finding"",
      ""description"": ""A brief 1-2 sentence summary of the second key insight."",
      ""additionalPayload"": {{
         ""source_urls"": [""url_of_source_2""],
         ""full_analysis"": ""<h5>Another Perspective</h5><ul><li>Point one.</li><li>Point two.</li></ul>"",
         ""schema_data"": {{}}
      }}
    }}
  ]
}}
";

            var completionText = await _chat.GetChatCompletionAsync(
                prompt + "\nRespond with the JSON object only, no prose and no code fences.",
                new AiModelRequestContext { ComponentId = "external-search-synthesizer", ComponentName = "External Search Synthesizer", TierKey = "tier2" });
            completionText = completionText.Replace("```json", "").Replace("```", "").Trim();

            using var doc = JsonDocument.Parse(completionText);
            var root = doc.RootElement.GetProperty("documents");

            return JsonSerializer.Deserialize<List<UniversalSearchDocument>>(root.GetRawText(), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<UniversalSearchDocument>();
        }
    }

    public class ExternalSearchOptions
    {
        public string ExaApiKey { get; set; }
        public string Endpoint { get; set; }
        public string Key { get; set; }
        public string DeploymentName { get; set; }
    }
}