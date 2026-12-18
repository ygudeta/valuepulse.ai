using Anthropic;
using Anthropic.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Search;
using ValuePulse.Backend.Models.Logging;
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

        private readonly IAiModelSelectionResolver? _resolver;
        private readonly IAiUsageLogger? _usage;
        private readonly IAiCallerContext? _caller;
        private readonly ValuePulse.Backend.API.Services.Auth.AgentAiGate? _gate;

        public ClaudeWebSearch(IConfiguration configuration, ILogger<ClaudeWebSearch> logger,
            IAiModelSelectionResolver? resolver = null, IAiUsageLogger? usage = null, IAiCallerContext? caller = null,
            ValuePulse.Backend.API.Services.Auth.AgentAiGate? gate = null)
        {
            _gate = gate;
            _logger = logger;
            _resolver = resolver;
            _usage = usage;
            _caller = caller;
            _apiKey = Program.ResolveAnthropicApiKey(configuration);
            var defaultProvider = configuration["Ai:Defaults:Chat:ProviderId"];
            var defaultModel = configuration["Ai:Defaults:Chat:ModelId"];
            _model = defaultProvider == Program.AnthropicProviderId && !string.IsNullOrWhiteSpace(defaultModel)
                ? defaultModel
                : "claude-opus-5-5";
        }

        /// <summary>
        /// Models that support web_search_20260209 (dynamic filtering): Fable / Mythos, Opus 4.6 and later, Sonnet 4.6 and
        /// later. Haiku and older models take the basic web_search_20250305.
        /// </summary>
        public static bool SupportsDynamicFiltering(string? model)
        {
            var m = (model ?? "").Trim().ToLowerInvariant();
            if (m.StartsWith("anthropic.")) m = m["anthropic.".Length..];
            if (m.StartsWith("claude-fable") || m.StartsWith("claude-mythos")) return true;
            var v = System.Text.RegularExpressions.Regex.Match(m, @"^claude-(opus|sonnet)-(\d+)(?:-(\d{1,2}))?(?:$|[-@])");
            if (!v.Success) return false;
            var major = int.Parse(v.Groups[2].Value);
            var minor = v.Groups[3].Success ? int.Parse(v.Groups[3].Value) : 0;
            return major > 4 || (major == 4 && minor >= 6);
        }

        /// <param name="basic">the plain web search tool (a query string only), used as the retry when the newer tool rejects the model's calls</param>
        public Task<List<SourceReference>> SearchAsync(string query) => SearchAsync(query, basic: false);

        public async Task<List<SourceReference>> SearchAsync(string query, bool basic)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
                throw new InvalidOperationException("Anthropic API key is not configured (Anthropic:ApiKey or ANTHROPIC_API_KEY).");

            if (_gate != null) await _gate.CheckAsync(_caller?.UserId);
            var client = Clients.GetOrAdd(_apiKey, k => new AnthropicClient { ApiKey = k });

            // "Web Search" on the AI Models page: the company can override the model (Claude only: the web search
            // tool is Anthropic's) or cap its output; usage is logged like every other AI component.
            var context = new AiModelRequestContext { ComponentId = "web-search", ComponentName = "Web Search", TierKey = "tier2" };
            try { context.CompanyId = AiCallScope.CompanyId ?? _caller?.CompanyId; context.UserId = _caller?.UserId; } catch { }
            string model = _model;
            int maxTokens = 16000;
            if (_resolver != null && context.CompanyId is > 0)
            {
                context = await _resolver.ResolveChatAsync(context);
                if (context.ProviderId == Program.AnthropicProviderId && !string.IsNullOrWhiteSpace(context.ModelId)) model = context.ModelId!;
                maxTokens = context.MaxTokens ?? maxTokens;
            }
            // the dynamic-filtering tool (web_search_20260209) works only on the larger models; on others (Haiku, the
            // usual default) the model's calls come back as invalid_tool_input, so the plain tool is used from the start
            if (!basic && !SupportsDynamicFiltering(model)) basic = true;
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Beta.BetaMessage response;
            try
            {
                response = await client.Beta.Messages.Create(new Beta.MessageCreateParams
                {
                    Model = model,
                    MaxTokens = maxTokens,
                    OutputConfig = new Beta.BetaOutputConfig { Effort = Beta.Effort.Medium },
                    Betas = ["server-side-fallback-2026-07-01"],
                    Fallbacks = new Beta.Default(),
                    Tools = basic ? [new Beta.BetaWebSearchTool20250305 { MaxUses = 5 }] : [new Beta.BetaWebSearchTool20260209 { MaxUses = 5 }],
                    Messages =
                    [
                        new Beta.BetaUserMessageParam
                        {
                            Content = "Search the web and report the most relevant, current findings for this query. " +
                                      "Prefer authoritative and primary sources: major news organizations (Reuters, AP, BBC, Bloomberg, " +
                                      "the Financial Times, the Wall Street Journal and the like), official and company sites, and regulators; " +
                                      "avoid aggregators, encyclopedias and SEO pages when better sources exist. For news, prefer pages from " +
                                      "the last 24-48 hours. Name the sources you relied on.\n\nQuery: " + query,
                        },
                    ],
                });
            }
            catch (AnthropicApiException ex)
            {
                _logger.LogError(ex, "Claude web search failed for query {Query}", LogSafe.Clean(query));
                if (_usage != null) await _usage.LogAsync(new AiUsageLogEntry { Context = context, Succeeded = false, ErrorCode = ex.GetType().Name });
                throw;
            }
            if (_usage != null)
                await _usage.LogAsync(new AiUsageLogEntry
                {
                    Context = context,
                    Usage = new AiTokenUsage
                    {
                        InputTokens = (int)response.Usage.InputTokens,
                        OutputTokens = (int)response.Usage.OutputTokens,
                        CacheReadTokens = (int)(response.Usage.CacheReadInputTokens ?? 0),
                    },
                    LatencyMs = watch.ElapsedMilliseconds,
                    Succeeded = true,
                });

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
            var failed = 0;
            foreach (var block in response.Content)
            {
                if (!block.TryPickWebSearchToolResult(out var toolResult) || toolResult is null)
                    continue;

                if (toolResult.Content.TryPickError(out var error))
                {
                    // Server-tool errors arrive as a result block, not an exception.
                    // what the search model sent (to see why the tool rejected it)
                    var sent = response.Content.Select(b => b.TryPickServerToolUse(out var u) && u != null && u.ID == toolResult.ToolUseID ? System.Text.Json.JsonSerializer.Serialize(u.Input) : null).FirstOrDefault(x => x != null);
                    _logger.LogWarning("Claude web search tool error: {Error} for input {Input}", error?.ErrorCode.ToString(), sent);
                    failed++;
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
                        Age = hit.PageAge,
                    });
                }
            }

            // the model's searches were rejected and few pages came back: once more with the plain search tool
            var pages = results.Count(r => !string.IsNullOrEmpty(r.Url));
            if (!basic && failed > 0 && pages < 4)
            {
                _logger.LogInformation("Web search: {Failed} searches rejected, {Pages} pages; retrying with the basic tool", failed, pages);
                try
                {
                    var retry = await SearchAsync(query, basic: true);
                    if (retry.Count(r => !string.IsNullOrEmpty(r.Url)) > pages) return retry;
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Basic web search retry failed"); }
            }
            return results;
        }
    }
}
