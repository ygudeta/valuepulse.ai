using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Microsoft.SemanticKernel.Embeddings;

namespace ValuePulse.Backend.Connectors.AI;

public sealed class AiDefaultProviderOptions
{
    /// <summary>Default chat provider: Anthropic (see AiProviderCatalog id "bkx4e4x0gr").</summary>
    public string ProviderId { get; set; } = "bkx4e4x0gr";
    public string ModelId { get; set; } = "claude-opus-5-5";
    public string? DeploymentName { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public int MaxTokens { get; set; } = 16000;
    public double Temperature { get; set; } = 0.3;
    public double TopP { get; set; } = 0.95;
}

/// <summary>
/// Config-driven model routing (<c>Ai:Routing</c>). When a call names a component and the caller did not pin a
/// model, the model comes from <see cref="Components"/>[componentId], else <see cref="Tiers"/>[component tier],
/// else the default chat model. A company's own per-component choice in AI Models settings still wins.
/// </summary>
public sealed class AiModelRoutingOptions
{
    /// <summary>Provider for routed models; empty = the default chat provider.</summary>
    public string? ProviderId { get; set; }
    /// <summary>tier1 | tier2 | tier3 -> model id.</summary>
    public Dictionary<string, string> Tiers { get; set; } = new();
    /// <summary>component id (see AiComponentCatalog) -> model id. Overrides the tier mapping.</summary>
    public Dictionary<string, string> Components { get; set; } = new();
}

public sealed class AiEmbeddingOptions
{
    public string ProviderId { get; set; } = "wfrdzzmkiy";
    public string ModelId { get; set; } = "text-embedding-3-small";
    public string? DeploymentName { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
}

public sealed class AiProviderRuntimeOptions
{
    public Dictionary<string, string> OpenAiCompatibleEndpoints { get; set; } = new();
    /// <summary>Local model servers (Ollama, LM Studio) answer one or two requests at a time: calls beyond this wait in the backend.</summary>
    public int LocalModelConcurrency { get; set; } = 2;
    /// <summary>A local model can take minutes per answer; the default 100s HTTP limit would cancel queued work.</summary>
    public int LocalModelTimeoutMinutes { get; set; } = 15;
    public string AzureApiVersion { get; set; } = "2024-10-21";
    public string AnthropicVersion { get; set; } = "2023-06-01";
    /// <summary>Claude effort level: low | medium | high | xhigh | max. Claude Opus 5.5 and Haiku 5.5 default to medium.</summary>
    public string AnthropicEffort { get; set; } = "medium";
    /// <summary>Default max_tokens for Claude when the caller sets none. Thinking tokens count toward this limit.</summary>
    public int AnthropicDefaultMaxTokens { get; set; } = 16000;
}

public sealed class AiModelRequestContext
{
    public long? CompanyId { get; set; }
    public long? UserId { get; set; }
    public string? SessionId { get; set; }
    public string? ThreadId { get; set; }
    public string? ComponentId { get; set; }
    public string? ComponentName { get; set; }
    public string? TierKey { get; set; }
    /// <summary>Output limit for this call when it needs more than the default (a long multi-page plan).</summary>
    public int? MaxTokens { get; set; }
    public string? ProviderId { get; set; }
    public AiProviderKind ProviderKind { get; set; } = AiProviderKind.Unsupported;
    public string? ModelId { get; set; }
    public string? DeploymentName { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public Dictionary<string, string?> ProviderSettings { get; set; } = new();
}

public sealed class AiChatCompletionRequest
{
    public string Prompt { get; set; } = "";
    /// <summary>Optional text sent before <see cref="Prompt"/> that many calls share (a schema, rules): cached by providers
    /// that support prompt caching (Anthropic: an ephemeral cache breakpoint), simply prepended for the others.</summary>
    public string? CachePrefix { get; set; }
    /// <summary>Optional system prompt. Sent natively to Anthropic; prepended to <see cref="Prompt"/> for other providers.</summary>
    public string? SystemPrompt { get; set; }
    public int? MaxTokens { get; set; }
    public double? Temperature { get; set; }
    public double? TopP { get; set; }
    public long? Seed { get; set; }
    /// <summary>When set, providers that can stream call it with each piece of text as it is generated (the full text is still returned).</summary>
    public Func<string, Task>? OnDelta { get; set; }
    /// <summary>Images (PNG, JPEG, GIF, WebP) and PDFs the model reads with the prompt (a dashboard screenshot to rebuild).</summary>
    public List<AiAttachment>? Attachments { get; set; }
}

/// <summary>A file sent to the model with the prompt: base64 data and its media type.</summary>
public sealed class AiAttachment
{
    public string MediaType { get; set; } = "image/png";
    public string Base64 { get; set; } = "";
    public string? Name { get; set; }
    public bool IsPdf => MediaType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
}

public sealed class AiTokenUsage
{
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int ReasoningTokens { get; set; }
    public int CacheReadTokens { get; set; }
    public int CacheWriteTokens { get; set; }
    public bool IsEstimated { get; set; }
    public int TotalTokens => InputTokens + OutputTokens + ReasoningTokens + CacheReadTokens + CacheWriteTokens;
}

public sealed class AiChatCompletionResult
{
    public string Text { get; set; } = "";
    public AiTokenUsage Usage { get; set; } = new();
    public long LatencyMs { get; set; }
}

public sealed class AiUsageLogEntry
{
    public AiModelRequestContext Context { get; set; } = new();
    public AiTokenUsage Usage { get; set; } = new();
    public long LatencyMs { get; set; }
    public bool Succeeded { get; set; }
    public string? ErrorCode { get; set; }
}

public interface IAiChatCompletionClient
{
    Task<AiChatCompletionResult> CompleteAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default);
}

public interface IAiEmbeddingClient
{
    Task<IList<float>> GetEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default);
}

public interface IAiRuntimeServiceFactory
{
    Task<AiChatCompletionResult> CompleteChatAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default);

    Task<IList<float>> GenerateEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default);
}

public interface IAiWebSearchClient
{
}

public interface IAiModelSelectionResolver
{
    Task<AiModelRequestContext> ResolveChatAsync(AiModelRequestContext context, CancellationToken cancellationToken = default);
    Task<AiModelRequestContext> ResolveEmbeddingAsync(AiModelRequestContext context, CancellationToken cancellationToken = default);
}

public interface IAiUsageLogger
{
    Task LogAsync(AiUsageLogEntry entry, CancellationToken cancellationToken = default);
}

public sealed class NoopAiUsageLogger : IAiUsageLogger
{
    public Task LogAsync(AiUsageLogEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class DefaultAiChatCompletionClient : IAiChatCompletionClient
{
    private readonly IAiRuntimeServiceFactory _runtimeFactory;
    private readonly AiDefaultProviderOptions _defaults;

    public DefaultAiChatCompletionClient(
        IAiRuntimeServiceFactory runtimeFactory,
        Microsoft.Extensions.Options.IOptions<AiDefaultProviderOptions> defaults)
    {
        _runtimeFactory = runtimeFactory;
        _defaults = defaults.Value;
    }

    public async Task<AiChatCompletionResult> CompleteAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default)
    {
        var enriched = new AiModelRequestContext
        {
            CompanyId = context.CompanyId,
            UserId = context.UserId,
            SessionId = context.SessionId,
            ThreadId = context.ThreadId,
            ComponentId = context.ComponentId,
            ComponentName = context.ComponentName,
            TierKey = context.TierKey,
            ProviderId = context.ProviderId ?? _defaults.ProviderId,
            ProviderKind = context.ProviderKind,
            ModelId = context.ModelId ?? _defaults.ModelId,
            DeploymentName = context.DeploymentName ?? _defaults.DeploymentName ?? context.ModelId ?? _defaults.ModelId,
            Endpoint = context.Endpoint ?? _defaults.Endpoint,
            ApiKey = context.ApiKey ?? _defaults.ApiKey,
            ProviderSettings = new Dictionary<string, string?>(context.ProviderSettings)
        };

        return await _runtimeFactory.CompleteChatAsync(request, enriched, cancellationToken);
    }
}

public sealed class DefaultAiEmbeddingClient : IAiEmbeddingClient
{
    private readonly IAiRuntimeServiceFactory _runtimeFactory;
    private readonly AiEmbeddingOptions _defaults;

    public DefaultAiEmbeddingClient(
        IAiRuntimeServiceFactory runtimeFactory,
        Microsoft.Extensions.Options.IOptions<AiEmbeddingOptions> defaults)
    {
        _runtimeFactory = runtimeFactory;
        _defaults = defaults.Value;
    }

    public async Task<IList<float>> GetEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default)
    {
        var enriched = new AiModelRequestContext
        {
            CompanyId = context.CompanyId,
            UserId = context.UserId,
            SessionId = context.SessionId,
            ThreadId = context.ThreadId,
            ComponentId = context.ComponentId,
            ComponentName = context.ComponentName,
            TierKey = context.TierKey,
            ProviderId = context.ProviderId ?? _defaults.ProviderId,
            ProviderKind = context.ProviderKind,
            ModelId = context.ModelId ?? _defaults.ModelId,
            DeploymentName = context.DeploymentName ?? _defaults.DeploymentName ?? context.ModelId ?? _defaults.ModelId,
            Endpoint = context.Endpoint ?? _defaults.Endpoint,
            ApiKey = context.ApiKey ?? _defaults.ApiKey,
            ProviderSettings = new Dictionary<string, string?>(context.ProviderSettings)
        };

        return await _runtimeFactory.GenerateEmbeddingAsync(text, enriched, cancellationToken);
    }
}
