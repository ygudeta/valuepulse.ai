using Anthropic;
using Anthropic.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Search;
using Beta = Anthropic.Models.Beta.Messages;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Web search through Claude's server-side web search tool (replaces the OpenAI Responses web_search call).
    /// Returns Claude's written findings as the first reference, followed by one reference per source URL,
    /// matching the shape <see cref="OpenAISearch"/> produced so the synthesis step is unchanged.
    /// </summary>
    public sealed class ClaudeWebSearch : IWebSearchProvider
    {
        // Shared across requests so HTTP connections are pooled.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnthropicClient> Clients = new();
        private readonly ILogger<ClaudeWebSearch> _logger;
        private readonly string? _apiKey;
        private readonly string _model;

        public ClaudeWebSearch(IConfiguration configuration, ILogger<ClaudeWebSearch> logger)
        {
            _logger = logger;
            _apiKey = Program.ResolveAnthropicApiKey(configuration);
            var defaultProvider = configuration["Ai:Defaults:Chat:ProviderId"];
            var defaultModel = configuration["Ai:Defaults:Chat:ModelId"];
            _model = defaultProvider == Program.AnthropicProviderId && !string.IsNullOrWhiteSpace(defaultModel)
                ? defaultModel
                : "claude-opus-5-5";
        }

        public async Task<List<SourceReference>> SearchAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
                throw new InvalidOperationException("Anthropic API key is not configured (Anthropic:ApiKey or ANTHROPIC_API_KEY).");

            var client = Clients.GetOrAdd(_apiKey, k => new AnthropicClient { ApiKey = k });

            Beta.BetaMessage response;
            try
            {
                response = await client.Beta.Messages.Create(new Beta.MessageCreateParams
                {
                    Model = _model,
                    MaxTokens = 16000,
                    OutputConfig = new Beta.BetaOutputConfig { Effort = Beta.Effort.Medium },
                    Betas = ["server-side-fallback-2026-07-01"],
                    Fallbacks = new Beta.Default(),
                    Tools = [new Beta.BetaWebSearchTool20260209 { MaxUses = 5 }],
                    Messages =
                    [
                        new Beta.BetaUserMessageParam
                        {
                            Content = "Search the web and report the most relevant, current findings for this query. " +
                                      "Name the sources you relied on.\n\nQuery: " + query,
                        },
                    ],
                });
            }
            catch (AnthropicApiException ex)
            {
                _logger.LogError(ex, "Claude web search failed for query {Query}", query);
                throw;
            }

            if (response.StopReason == "refusal")
            {
                _logger.LogWarning("Claude declined web search ({Category})", response.StopDetails?.Category?.ToString());
                return new List<SourceReference>();
            }
            if (response.StopReason == "pause_turn")
                _logger.LogInformation("Claude web search paused before finishing; using the results gathered so far.");

            var findings = string.Concat(response.Content
                .Select(b => b.Value)
                .OfType<Beta.BetaTextBlock>()
                .Select(t => t.Text));

            var results = new List<SourceReference>();
            if (!string.IsNullOrWhiteSpace(findings))
                results.Add(new SourceReference { Id = 1, Title = "Web search findings", Url = string.Empty, Snippet = findings });

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var block in response.Content)
            {
                if (!block.TryPickWebSearchToolResult(out var toolResult) || toolResult is null)
                    continue;

                if (toolResult.Content.TryPickError(out var error))
                {
                    // Server-tool errors arrive as a result block, not an exception.
                    _logger.LogWarning("Claude web search tool error: {Error}", error?.ErrorCode.ToString());
                    continue;
                }

                if (!toolResult.Content.TryPickBetaWebSearchResultBlocks(out var hits) || hits is null)
                    continue;

                foreach (var hit in hits)
                {
                    if (string.IsNullOrWhiteSpace(hit.Url) || !seen.Add(hit.Url))
                        continue;
                    results.Add(new SourceReference
                    {
                        Id = results.Count + 1,
                        Title = hit.Title ?? hit.Url,
                        Url = hit.Url,
                        Snippet = string.Empty,
                    });
                }
            }

            return results;
        }
    }
}
