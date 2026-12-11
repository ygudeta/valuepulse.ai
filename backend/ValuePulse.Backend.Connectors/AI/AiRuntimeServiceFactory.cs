using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Anthropic;
using Anthropic.Exceptions;
using AnthropicBeta = Anthropic.Models.Beta.Messages;

namespace ValuePulse.Backend.Connectors.AI;

public sealed class AiRuntimeServiceFactory : IAiRuntimeServiceFactory
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AiProviderRuntimeOptions _options;

    public AiRuntimeServiceFactory(
        IHttpClientFactory httpClientFactory,
        IOptions<AiProviderRuntimeOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    public async Task<AiChatCompletionResult> CompleteChatAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        var runtime = ResolveRuntime(context);

        // Only the Anthropic path caches a shared prefix natively; the others read it as part of the prompt
        // (OpenAI caches long identical prefixes on its own).
        if (runtime.Kind != AiProviderKind.Anthropic && !string.IsNullOrEmpty(request.CachePrefix))
        {
            request.Prompt = request.CachePrefix + request.Prompt;
            request.CachePrefix = null;
        }

        // Only the Anthropic path sends a native system prompt; other providers get it inlined.
        if (runtime.Kind != AiProviderKind.Anthropic && !string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            request = new AiChatCompletionRequest
            {
                Prompt = $"{request.SystemPrompt}\n\n{request.Prompt}",
                MaxTokens = request.MaxTokens,
                Temperature = request.Temperature,
                TopP = request.TopP,
                Seed = request.Seed,
                OnDelta = request.OnDelta,
                Attachments = request.Attachments,
            };
        }

        if (request.Attachments is { Count: > 0 } && runtime.Kind is not (AiProviderKind.Anthropic or AiProviderKind.OpenAi or AiProviderKind.OpenAiCompatible))
            throw new InvalidOperationException("The model picked for this feature can't read images or PDFs. Pick a Claude or OpenAI model for it on the AI Models page.");
        var (text, usage) = runtime.Kind switch
        {
            AiProviderKind.OpenAi or AiProviderKind.OpenAiCompatible => await CompleteOpenAiCompatibleAsync(request, context, runtime, cancellationToken),
            AiProviderKind.Azure => await CompleteAzureAsync(request, context, runtime, cancellationToken),
            AiProviderKind.Anthropic => await CompleteAnthropicAsync(request, context, runtime, cancellationToken),
            AiProviderKind.GoogleVertex => await CompleteGoogleVertexAsync(request, context, runtime, cancellationToken),
            AiProviderKind.AmazonBedrock => await CompleteBedrockAsync(request, context, runtime, cancellationToken),
            AiProviderKind.SapAiCore => await CompleteSapAiCoreAsync(request, context, runtime, cancellationToken),
            _ => throw new InvalidOperationException($"AI provider '{runtime.ProviderId}' is not supported for chat at runtime.")
        };

        return new AiChatCompletionResult
        {
            Text = text,
            Usage = usage,
            LatencyMs = (long)(DateTime.UtcNow - started).TotalMilliseconds
        };
    }

    public Task<IList<float>> GenerateEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        CancellationToken cancellationToken = default)
    {
        var runtime = ResolveRuntime(context);

        return runtime.Kind switch
        {
            AiProviderKind.OpenAi or AiProviderKind.OpenAiCompatible => GenerateOpenAiCompatibleEmbeddingAsync(text, context, runtime, cancellationToken),
            AiProviderKind.Azure => GenerateAzureEmbeddingAsync(text, context, runtime, cancellationToken),
            AiProviderKind.GoogleVertex => GenerateGoogleVertexEmbeddingAsync(text, context, runtime, cancellationToken),
            AiProviderKind.AmazonBedrock => GenerateBedrockEmbeddingAsync(text, context, runtime, cancellationToken),
            AiProviderKind.SapAiCore => GenerateSapAiCoreEmbeddingAsync(text, context, runtime, cancellationToken),
            _ => throw new InvalidOperationException($"AI provider '{runtime.ProviderId}' is not supported for embeddings at runtime.")
        };
    }

    private async Task<IList<float>> GenerateOpenAiCompatibleEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = RequireEndpoint(runtime);
        var apiKey = RequireApiKey(context, runtime);
        var response = await PostJsonAsync(
            $"{endpoint}/embeddings",
            new
            {
                model = RequireModelId(context),
                input = text
            },
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        return ReadOpenAiEmbedding(document.RootElement);
    }

    private async Task<IList<float>> GenerateAzureEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = ResolveAzureEndpoint(context, runtime);
        var apiKey = RequireApiKey(context, runtime);
        var deploymentName = context.DeploymentName ?? RequireModelId(context);
        var response = await PostJsonAsync(
            $"{endpoint}/openai/deployments/{Uri.EscapeDataString(deploymentName)}/embeddings?api-version={Uri.EscapeDataString(_options.AzureApiVersion)}",
            new { input = text },
            message =>
            {
                message.Headers.Add("api-key", apiKey);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        return ReadOpenAiEmbedding(document.RootElement);
    }

    private async Task<IList<float>> GenerateGoogleVertexEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var projectId = RequireSetting(context, "project-id", runtime.ProviderId);
        var location = RequireSetting(context, "location", runtime.ProviderId);
        var modelId = RequireModelId(context);
        var accessToken = await ResolveGoogleAccessTokenAsync(context, cancellationToken);
        var url = $"https://{location}-aiplatform.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/locations/{Uri.EscapeDataString(location)}/publishers/google/models/{Uri.EscapeDataString(modelId)}:predict";
        var response = await PostJsonAsync(
            url,
            new
            {
                instances = new[] { new { content = text } }
            },
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        return ReadGoogleEmbedding(document.RootElement);
    }

    private async Task<IList<float>> GenerateBedrockEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var region = RequireSetting(context, "region", runtime.ProviderId);
        var modelId = RequireModelId(context);
        var response = await PostAwsJsonAsync(
            $"https://bedrock-runtime.{region}.amazonaws.com/model/{Uri.EscapeDataString(modelId)}/invoke",
            region,
            context,
            new { inputText = text },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        return ReadBedrockEmbedding(document.RootElement);
    }

    private async Task<IList<float>> GenerateSapAiCoreEmbeddingAsync(
        string text,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = ResolveSapEndpoint(context, runtime.ProviderId);
        var accessToken = await ResolveSapAccessTokenAsync(context, runtime.ProviderId, cancellationToken);
        var response = await PostJsonAsync(
            $"{endpoint}/embeddings",
            new
            {
                model = RequireModelId(context),
                input = text
            },
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        return ReadOpenAiEmbedding(document.RootElement);
    }

    private async Task<(string Text, AiTokenUsage Usage)> CompleteOpenAiCompatibleAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = RequireEndpoint(runtime);
        var apiKey = RequireApiKey(context, runtime);
        var modelId = RequireModelId(context);
        // local model servers: queue here (a few at a time) with a long timeout instead of flooding the server
        var local = AiProviderIds.IsKeyless(runtime.ProviderId);
        var gate = local ? LocalGates.GetOrAdd(endpoint, _ => new SemaphoreSlim(Math.Max(1, _options.LocalModelConcurrency))) : null;
        if (gate != null) await gate.WaitAsync(cancellationToken);
        try
        {
        // images go as data URLs in a content array (OpenAI vision); PDFs aren't read by this API
        if (request.Attachments?.Any(a => a.IsPdf) == true)
            throw new InvalidOperationException("This model can't read PDF files. Pick a Claude model for dashboards on the AI Models page, or attach images instead.");
        object userContent = request.Attachments is { Count: > 0 }
            ? request.Attachments.Select(a => (object)new { type = "image_url", image_url = new { url = $"data:{a.MediaType};base64,{a.Base64}" } })
                .Append(new { type = "text", text = request.Prompt }).ToArray()
            : request.Prompt;
        // OpenAI reasoning models (o-series, gpt-5, gpt-6...) reject max_tokens and any non-default sampling
        object body = runtime.Kind == AiProviderKind.OpenAi && IsOpenAiReasoningModel(modelId)
            ? new
            {
                model = modelId,
                messages = new[] { new { role = "user", content = userContent } },
                max_completion_tokens = request.MaxTokens,
                seed = request.Seed
            }
            : new
            {
                model = modelId,
                messages = new[] { new { role = "user", content = userContent } },
                max_tokens = request.MaxTokens,
                temperature = request.Temperature,
                // Claude models (on Databricks, Bedrock gateways...) reject temperature and top_p together
                top_p = request.Temperature != null ? null : request.TopP,
                seed = request.Seed
            };
        var response = await PostJsonAsync(
            $"{endpoint}/chat/completions",
            body,
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            },
            cancellationToken,
            local ? TimeSpan.FromMinutes(Math.Max(1, _options.LocalModelTimeoutMinutes)) : null);

        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var text = ReadOpenAiText(root);
        var usage = TryReadOpenAiUsage(root) ?? EstimateUsage(request.Prompt, text);
        return (text, usage);
        }
        finally { gate?.Release(); }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> LocalGates = new();

    /// <summary>OpenAI models that take max_completion_tokens and only default sampling.</summary>
    internal static bool IsOpenAiReasoningModel(string? modelId)
    {
        var m = (modelId ?? "").Trim().ToLowerInvariant();
        if (m.Contains("chat-latest")) return false; // gpt-5-chat-latest is a non-reasoning chat model
        return System.Text.RegularExpressions.Regex.IsMatch(m, @"^(o\d|gpt-5|gpt-6)");
    }

    private async Task<(string Text, AiTokenUsage Usage)> CompleteAzureAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = ResolveAzureEndpoint(context, runtime);
        var apiKey = RequireApiKey(context, runtime);
        var deploymentName = context.DeploymentName ?? RequireModelId(context);
        var response = await PostJsonAsync(
            $"{endpoint}/openai/deployments/{Uri.EscapeDataString(deploymentName)}/chat/completions?api-version={Uri.EscapeDataString(_options.AzureApiVersion)}",
            new
            {
                messages = new[] { new { role = "user", content = request.Prompt } },
                max_tokens = request.MaxTokens,
                temperature = request.Temperature,
                top_p = request.TopP,
                seed = request.Seed
            },
            message =>
            {
                message.Headers.Add("api-key", apiKey);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var text = ReadOpenAiText(root);
        var usage = TryReadOpenAiUsage(root) ?? EstimateUsage(request.Prompt, text);
        return (text, usage);
    }

    private async Task<(string Text, AiTokenUsage Usage)> CompleteAnthropicAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var apiKey = RequireApiKey(context, runtime);
        var model = RequireModelId(context);

        // Official Anthropic SDK. Temperature/TopP/Seed are deliberately not sent: current Claude
        // models reject sampling parameters with a 400. Thinking is left at the model default
        // (adaptive on Claude Opus 5.5 / Haiku 5.5); depth is controlled with effort.
        var client = GetAnthropicClient(apiKey, ToAnthropicBaseUrl(runtime.Endpoint));

        var useFallbacks = SupportsServerSideFallback(model);
        var parameters = new AnthropicBeta.MessageCreateParams
        {
            Model = model,
            MaxTokens = request.MaxTokens is > 0 ? Math.Max(request.MaxTokens.Value, 1024) : _options.AnthropicDefaultMaxTokens,
            OutputConfig = new AnthropicBeta.BetaOutputConfig { Effort = ParseEffort(_options.AnthropicEffort) },
            Messages = [new AnthropicBeta.BetaUserMessageParam { Content = AnthropicContent(request) }],
        };
        // Optional fields are only assigned when used: assigning null would send an explicit JSON null.
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            parameters = parameters with { System = request.SystemPrompt };
        if (useFallbacks)
        {
            // Server-side refusal fallback: if the model declines on policy grounds, Anthropic
            // re-serves the request on a suitable fallback model within the same call.
            parameters = parameters with
            {
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new AnthropicBeta.Default(),
            };
        }

        // streamed when the caller watches the text arrive (Work mode's live writing)
        if (request.OnDelta != null)
            return await StreamAnthropicAsync(client, parameters, model, request.OnDelta, cancellationToken);

        AnthropicBeta.BetaMessage response;
        try
        {
            response = await client.Beta.Messages.Create(parameters, cancellationToken);
        }
        catch (AnthropicApiException ex)
        {
            throw new InvalidOperationException($"Anthropic request failed for model '{model}': {ex.Message}", ex);
        }

        if (response.StopReason == "refusal")
        {
            var category = response.StopDetails?.Category?.ToString() ?? "unspecified";
            throw new InvalidOperationException($"Claude declined this request (refusal category: {category}).");
        }

        var text = string.Concat(response.Content
            .Select(b => b.Value)
            .OfType<AnthropicBeta.BetaTextBlock>()
            .Select(t => t.Text));

        var usage = new AiTokenUsage
        {
            InputTokens = (int)response.Usage.InputTokens,
            OutputTokens = (int)response.Usage.OutputTokens,
            CacheReadTokens = (int)(response.Usage.CacheReadInputTokens ?? 0),
            CacheWriteTokens = (int)(response.Usage.CacheCreationInputTokens ?? 0),
            IsEstimated = false,
        };
        return (text, usage);
    }

    /// <summary>The prompt, with any images and PDFs before it (Claude reads files best placed first).</summary>
    private static AnthropicBeta.BetaMessageContentParam AnthropicContent(AiChatCompletionRequest request)
    {
        if (request.Attachments is not { Count: > 0 } && string.IsNullOrEmpty(request.CachePrefix)) return request.Prompt;
        var blocks = new List<AnthropicBeta.BetaContentBlockParam>();
        foreach (var a in request.Attachments ?? new())
        {
            if (a.IsPdf)
                blocks.Add(new AnthropicBeta.BetaRequestDocumentBlock { Source = new AnthropicBeta.BetaBase64PdfSource { Data = a.Base64 }, Title = a.Name });
            else
                blocks.Add(new AnthropicBeta.BetaImageBlockParam
                {
                    Source = new AnthropicBeta.BetaBase64ImageSource
                    {
                        Data = a.Base64,
                        MediaType = a.MediaType.ToLowerInvariant() switch
                        {
                            "image/jpeg" or "image/jpg" => AnthropicBeta.MediaType.ImageJpeg,
                            "image/gif" => AnthropicBeta.MediaType.ImageGif,
                            "image/webp" => AnthropicBeta.MediaType.ImageWebP,
                            _ => AnthropicBeta.MediaType.ImagePng,
                        },
                    },
                });
        }
        if (!string.IsNullOrEmpty(request.CachePrefix)) // shared prefix: cached for 5 minutes, read back at a tenth of the input price
            blocks.Add(new AnthropicBeta.BetaTextBlockParam { Text = request.CachePrefix, CacheControl = new AnthropicBeta.BetaCacheControlEphemeral() });
        blocks.Add(new AnthropicBeta.BetaTextBlockParam { Text = request.Prompt });
        return blocks;
    }

    // One SDK client per (key, base URL), reused across requests so HTTP connections are pooled
    // instead of paying a new TCP + TLS handshake on every AI call.
    private static async Task<(string Text, AiTokenUsage Usage)> StreamAnthropicAsync(AnthropicClient client, AnthropicBeta.MessageCreateParams parameters, string model,
        Func<string, Task> onDelta, CancellationToken cancellationToken)
    {
        var text = new System.Text.StringBuilder();
        var usage = new AiTokenUsage { IsEstimated = false };
        string? stop = null;
        var starts = 0;
        try
        {
            await foreach (var ev in client.Beta.Messages.CreateStreaming(parameters, cancellationToken))
            {
                if (ev.TryPickContentBlockDelta(out var d) && d != null && d.Delta.TryPickText(out var t) && t != null)
                {
                    text.Append(t.Text);
                    try { await onDelta(t.Text); } catch { /* the listener's problem, not the answer's */ }
                }
                else if (ev.TryPickStart(out var st) && st != null)
                {
                    // a second start: the message began again (a server-side fallback); what came before is not part of it
                    if (++starts > 1) { Console.Error.WriteLine($"Anthropic stream restarted after {text.Length} characters"); text.Clear(); try { await onDelta("\u0000RESTART"); } catch { } }
                    usage.InputTokens = (int)st.Message.Usage.InputTokens;
                    usage.CacheReadTokens = (int)(st.Message.Usage.CacheReadInputTokens ?? 0);
                    usage.CacheWriteTokens = (int)(st.Message.Usage.CacheCreationInputTokens ?? 0);
                }
                else if (ev.TryPickDelta(out var md) && md != null)
                {
                    usage.OutputTokens = (int)md.Usage.OutputTokens;
                    stop = md.Delta.StopReason?.ToString();
                }
            }
        }
        catch (AnthropicApiException ex)
        {
            throw new InvalidOperationException($"Anthropic request failed for model '{model}': {ex.Message}", ex);
        }
        if (stop != null && stop.Contains("refusal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Claude declined this request.");
        return (text.ToString(), usage);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Key, string? BaseUrl), AnthropicClient> AnthropicClients = new();

    internal static AnthropicClient GetAnthropicClient(string apiKey, string? baseUrl) =>
        AnthropicClients.GetOrAdd((apiKey, baseUrl), k => k.BaseUrl is null
            // explicit limits: with the SDK defaults one stalled call could hold a chat or research step ~30 min
            ? new AnthropicClient { ApiKey = k.Key, Timeout = AnthropicCallTimeout, MaxRetries = 1 }
            : new AnthropicClient { ApiKey = k.Key, BaseUrl = k.BaseUrl, Timeout = AnthropicCallTimeout, MaxRetries = 1 });

    /// <summary>Longest a single Anthropic call may take (16K output tokens fit comfortably).</summary>
    internal static readonly TimeSpan AnthropicCallTimeout = TimeSpan.FromMinutes(6);

    /// <summary>The catalog stores "https://api.anthropic.com/v1"; the SDK wants the host root. Null = SDK default.</summary>
    private static string? ToAnthropicBaseUrl(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        var trimmed = endpoint.TrimEnd('/');
        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^3];
        return string.Equals(trimmed, "https://api.anthropic.com", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    /// <summary>Server-side refusal fallbacks are offered on Opus 5.5 / Opus 5 / Fable 5.1 / Sonnet 5.5, not on Haiku.</summary>
    private static bool SupportsServerSideFallback(string model) =>
        model.StartsWith("claude-opus-5", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("claude-fable-5-1", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith("claude-sonnet-5-5", StringComparison.OrdinalIgnoreCase);

    private static AnthropicBeta.Effort ParseEffort(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "low" => AnthropicBeta.Effort.Low,
        "high" => AnthropicBeta.Effort.High,
        "xhigh" => AnthropicBeta.Effort.Xhigh,
        "max" => AnthropicBeta.Effort.Max,
        _ => AnthropicBeta.Effort.Medium,
    };

    private async Task<(string Text, AiTokenUsage Usage)> CompleteGoogleVertexAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var projectId = RequireSetting(context, "project-id", runtime.ProviderId);
        var location = RequireSetting(context, "location", runtime.ProviderId);
        var modelId = RequireModelId(context);
        var accessToken = await ResolveGoogleAccessTokenAsync(context, cancellationToken);
        var url = $"https://{location}-aiplatform.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/locations/{Uri.EscapeDataString(location)}/publishers/google/models/{Uri.EscapeDataString(modelId)}:generateContent";

        var response = await PostJsonAsync(
            url,
            new
            {
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = request.Prompt } }
                    }
                },
                generationConfig = new
                {
                    maxOutputTokens = request.MaxTokens,
                    temperature = request.Temperature,
                    topP = request.TopP
                }
            },
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var text = ReadGoogleText(root);
        var usage = TryReadGoogleUsage(root) ?? EstimateUsage(request.Prompt, text);
        return (text, usage);
    }

    private async Task<(string Text, AiTokenUsage Usage)> CompleteBedrockAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var region = RequireSetting(context, "region", runtime.ProviderId);
        var modelId = RequireModelId(context);
        var response = await PostAwsJsonAsync(
            $"https://bedrock-runtime.{region}.amazonaws.com/model/{Uri.EscapeDataString(modelId)}/converse",
            region,
            context,
            new
            {
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = new[] { new { text = request.Prompt } }
                    }
                },
                inferenceConfig = new
                {
                    maxTokens = request.MaxTokens,
                    temperature = request.Temperature,
                    topP = request.TopP
                }
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var text = ReadBedrockText(root);
        var usage = TryReadBedrockUsage(root) ?? EstimateUsage(request.Prompt, text);
        return (text, usage);
    }

    private async Task<(string Text, AiTokenUsage Usage)> CompleteSapAiCoreAsync(
        AiChatCompletionRequest request,
        AiModelRequestContext context,
        AiResolvedProviderRuntime runtime,
        CancellationToken cancellationToken)
    {
        var endpoint = ResolveSapEndpoint(context, runtime.ProviderId);
        var accessToken = await ResolveSapAccessTokenAsync(context, runtime.ProviderId, cancellationToken);
        var response = await PostJsonAsync(
            $"{endpoint}/chat/completions",
            new
            {
                model = RequireModelId(context),
                messages = new[] { new { role = "user", content = request.Prompt } },
                max_tokens = request.MaxTokens,
                temperature = request.Temperature,
                top_p = request.TopP,
                seed = request.Seed
            },
            message =>
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            },
            cancellationToken);

        using var document = await ReadJsonAsync(response, cancellationToken);
        var root = document.RootElement;
        var text = ReadOpenAiText(root);
        var usage = TryReadOpenAiUsage(root) ?? EstimateUsage(request.Prompt, text);
        return (text, usage);
    }

    private AiResolvedProviderRuntime ResolveRuntime(AiModelRequestContext context)
    {
        var runtime = AiProviderRuntimeCatalog.Resolve(context.ProviderId, _options, context.ProviderSettings);
        var kind = context.ProviderKind == AiProviderKind.Unsupported ? runtime.Kind : context.ProviderKind;
        return runtime with
        {
            Kind = kind,
            Endpoint = !string.IsNullOrWhiteSpace(context.Endpoint)
                ? context.Endpoint.TrimEnd('/')
                : runtime.Endpoint
        };
    }

    private async Task<HttpResponseMessage> PostJsonAsync(
        string url,
        object payload,
        Action<HttpRequestMessage> configure,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        var client = _httpClientFactory.CreateClient();
        if (timeout != null) client.Timeout = timeout.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, JsonOptions),
                Encoding.UTF8,
                "application/json")
        };
        configure(request);

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"AI provider request failed with {(int)response.StatusCode}: {ProviderMessage(body)}");
        }

        return response;
    }

    private async Task<HttpResponseMessage> PostAwsJsonAsync(
        string url,
        string region,
        AiModelRequestContext context,
        object payload,
        CancellationToken cancellationToken)
    {
        var accessKey = RequireSetting(context, "access-key-id", context.ProviderId ?? "amazon-bedrock");
        var secretKey = RequireSetting(context, "secret-access-key", context.ProviderId ?? "amazon-bedrock");
        var body = JsonSerializer.Serialize(payload, JsonOptions);
        var bodyHash = Sha256Hex(body);
        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        var dateStamp = now.ToString("yyyyMMdd");
        var uri = new Uri(url);

        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = uri.Host,
            ["x-amz-content-sha256"] = bodyHash,
            ["x-amz-date"] = amzDate
        };

        if (context.ProviderSettings.TryGetValue("session-token", out var sessionToken) &&
            !string.IsNullOrWhiteSpace(sessionToken))
            headers["x-amz-security-token"] = sessionToken;

        var signedHeaders = string.Join(';', headers.Keys);
        var canonicalHeaders = string.Concat(headers.Select(kvp => $"{kvp.Key}:{kvp.Value}\n"));
        var canonicalRequest = string.Join('\n', "POST", uri.AbsolutePath, uri.Query.TrimStart('?'), canonicalHeaders, signedHeaders, bodyHash);
        var credentialScope = $"{dateStamp}/{region}/bedrock/aws4_request";
        var stringToSign = string.Join('\n', "AWS4-HMAC-SHA256", amzDate, credentialScope, Sha256Hex(canonicalRequest));
        var signature = ToHex(HmacSha256(GetAwsSigningKey(secretKey, dateStamp, region, "bedrock"), stringToSign));

        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        foreach (var header in headers.Where(h => h.Key != "host"))
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);

        request.Headers.Authorization = new AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256",
            $"Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"AI provider request failed with {(int)response.StatusCode}: {ProviderMessage(responseBody)}");
        }

        return response;
    }

    /// <summary>
    /// The provider's own error text from a failed response. Bodies are usually pretty-printed JSON
    /// ({"error":{"message":"Incorrect API key…"}}), so the raw body's first line was just "{" in job warnings.
    /// </summary>
    internal static string ProviderMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "(no details)";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            static string? Text(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var err))
                {
                    if (Text(err) is { Length: > 0 } s1) return s1;
                    if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var em) && Text(em) is { Length: > 0 } s2) return s2;
                }
                foreach (var key in new[] { "message", "Message", "detail", "error_description" })
                    if (root.TryGetProperty(key, out var m) && Text(m) is { Length: > 0 } s3) return s3;
            }
        }
        catch (JsonException) { }
        // not JSON (or no message field): one line, so the first-line display keeps the detail
        var flat = string.Join(' ', body.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
        return flat.Length > 300 ? flat[..300] + "…" : flat;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static string RequireEndpoint(AiResolvedProviderRuntime runtime)
    {
        if (string.IsNullOrWhiteSpace(runtime.Endpoint))
            throw new InvalidOperationException($"AI provider '{runtime.ProviderId}' endpoint is missing.");

        return runtime.Endpoint.TrimEnd('/');
    }

    private static string ResolveAzureEndpoint(AiModelRequestContext context, AiResolvedProviderRuntime runtime)
    {
        if (!string.IsNullOrWhiteSpace(runtime.Endpoint))
            return runtime.Endpoint.TrimEnd('/');

        if (context.ProviderSettings.TryGetValue("resource-name", out var resourceName) &&
            !string.IsNullOrWhiteSpace(resourceName))
            return $"https://{resourceName}.openai.azure.com";

        throw new InvalidOperationException($"Azure AI provider '{runtime.ProviderId}' endpoint or resource-name is missing.");
    }

    private static string RequireApiKey(AiModelRequestContext context, AiResolvedProviderRuntime runtime)
    {
        if (!string.IsNullOrWhiteSpace(context.ApiKey))
            return context.ApiKey;

        if (context.ProviderSettings.TryGetValue(runtime.ApiKeySettingKey, out var value) &&
            !string.IsNullOrWhiteSpace(value))
            return value;

        if (AiProviderIds.IsKeyless(runtime.ProviderId))
            return "local"; // local model servers (Ollama, LM Studio) accept any key

        throw new InvalidOperationException($"AI provider '{runtime.ProviderId}' credential '{runtime.ApiKeySettingKey}' is missing.");
    }

    private static string RequireSetting(AiModelRequestContext context, string key, string providerId)
    {
        if (context.ProviderSettings.TryGetValue(key, out var value) &&
            !string.IsNullOrWhiteSpace(value))
            return value;

        throw new InvalidOperationException($"AI provider '{providerId}' setting '{key}' is missing.");
    }

    private static string RequireModelId(AiModelRequestContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ModelId))
            throw new InvalidOperationException("AI model id is missing.");

        return context.ModelId;
    }

    private static string ReadOpenAiText(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
            return string.Empty;

        var first = choices[0];
        if (first.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.String)
            return content.GetString() ?? string.Empty;

        if (first.TryGetProperty("text", out var text) &&
            text.ValueKind == JsonValueKind.String)
            return text.GetString() ?? string.Empty;

        return string.Empty;
    }

    private static string ReadAnthropicText(JsonElement root)
    {
        if (!root.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.Array)
            return string.Empty;

        foreach (var part in content.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text) &&
                text.ValueKind == JsonValueKind.String)
                return text.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ReadGoogleText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0 ||
            !candidates[0].TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
            return string.Empty;

        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                return text.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ReadBedrockText(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output) ||
            !output.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.Array)
            return string.Empty;

        foreach (var part in content.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                return text.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static IList<float> ReadOpenAiEmbedding(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array ||
            data.GetArrayLength() == 0 ||
            !data[0].TryGetProperty("embedding", out var embedding) ||
            embedding.ValueKind != JsonValueKind.Array)
            return Array.Empty<float>();

        return embedding
            .EnumerateArray()
            .Where(v => v.ValueKind == JsonValueKind.Number)
            .Select(v => v.GetSingle())
            .ToArray();
    }

    private static IList<float> ReadGoogleEmbedding(JsonElement root)
    {
        if (!root.TryGetProperty("predictions", out var predictions) ||
            predictions.ValueKind != JsonValueKind.Array ||
            predictions.GetArrayLength() == 0 ||
            !predictions[0].TryGetProperty("embeddings", out var embeddings) ||
            !embeddings.TryGetProperty("values", out var values) ||
            values.ValueKind != JsonValueKind.Array)
            return Array.Empty<float>();

        return values
            .EnumerateArray()
            .Where(v => v.ValueKind == JsonValueKind.Number)
            .Select(v => v.GetSingle())
            .ToArray();
    }

    private static IList<float> ReadBedrockEmbedding(JsonElement root)
    {
        if (!root.TryGetProperty("embedding", out var embedding) ||
            embedding.ValueKind != JsonValueKind.Array)
            return Array.Empty<float>();

        return embedding
            .EnumerateArray()
            .Where(v => v.ValueKind == JsonValueKind.Number)
            .Select(v => v.GetSingle())
            .ToArray();
    }

    private static AiTokenUsage? TryReadOpenAiUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object)
            return null;

        return new AiTokenUsage
        {
            InputTokens = ReadInt(usage, "prompt_tokens"),
            OutputTokens = ReadInt(usage, "completion_tokens"),
            ReasoningTokens = ReadNestedInt(usage, "completion_tokens_details", "reasoning_tokens"),
            CacheReadTokens = ReadNestedInt(usage, "prompt_tokens_details", "cached_tokens"),
            IsEstimated = false
        };
    }

    private static AiTokenUsage? TryReadAnthropicUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object)
            return null;

        return new AiTokenUsage
        {
            InputTokens = ReadInt(usage, "input_tokens"),
            OutputTokens = ReadInt(usage, "output_tokens"),
            IsEstimated = false
        };
    }

    private static AiTokenUsage? TryReadGoogleUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage) ||
            usage.ValueKind != JsonValueKind.Object)
            return null;

        return new AiTokenUsage
        {
            InputTokens = ReadInt(usage, "promptTokenCount"),
            OutputTokens = ReadInt(usage, "candidatesTokenCount"),
            CacheReadTokens = ReadInt(usage, "cachedContentTokenCount"),
            IsEstimated = false
        };
    }

    private static AiTokenUsage? TryReadBedrockUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object)
            return null;

        return new AiTokenUsage
        {
            InputTokens = ReadInt(usage, "inputTokens"),
            OutputTokens = ReadInt(usage, "outputTokens"),
            CacheReadTokens = ReadInt(usage, "cacheReadInputTokens"),
            CacheWriteTokens = ReadInt(usage, "cacheWriteInputTokens"),
            IsEstimated = false
        };
    }

    private static int ReadNestedInt(JsonElement root, string objectName, string propertyName) =>
        root.TryGetProperty(objectName, out var nested) && nested.ValueKind == JsonValueKind.Object
            ? ReadInt(nested, propertyName)
            : 0;

    private static int ReadInt(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
            ? result
            : 0;

    private static AiTokenUsage EstimateUsage(string prompt, string completion) =>
        new()
        {
            InputTokens = EstimateTokens(prompt),
            OutputTokens = EstimateTokens(completion),
            IsEstimated = true
        };

    private static int EstimateTokens(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : Math.Max(1, (int)Math.Ceiling(text.Length / 4m));

    private async Task<string> ResolveGoogleAccessTokenAsync(AiModelRequestContext context, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(context.ApiKey))
            return context.ApiKey;

        if (context.ProviderSettings.TryGetValue("bearer-token", out var bearerToken) &&
            !string.IsNullOrWhiteSpace(bearerToken))
            return bearerToken;

        var credentialsJson = RequireSetting(context, "credentials", context.ProviderId ?? "google-vertex");
        using var credentials = JsonDocument.Parse(credentialsJson);
        var root = credentials.RootElement;
        var clientEmail = root.GetProperty("client_email").GetString() ?? throw new InvalidOperationException("Google Vertex credentials client_email is missing.");
        var privateKey = root.GetProperty("private_key").GetString() ?? throw new InvalidOperationException("Google Vertex credentials private_key is missing.");
        var tokenUri = root.TryGetProperty("token_uri", out var tokenUriElement) && tokenUriElement.ValueKind == JsonValueKind.String
            ? tokenUriElement.GetString()!
            : "https://oauth2.googleapis.com/token";

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var assertion = CreateGoogleServiceAccountAssertion(clientEmail, privateKey, tokenUri, now);
        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenUri)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            })
        };

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"Google Vertex token request failed with {(int)response.StatusCode}: {responseBody}");
        }

        using var document = await ReadJsonAsync(response, cancellationToken);
        return document.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Google Vertex token response did not include access_token.");
    }

    private async Task<string> ResolveSapAccessTokenAsync(AiModelRequestContext context, string providerId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(context.ApiKey))
            return context.ApiKey;

        if (context.ProviderSettings.TryGetValue("bearer-token", out var bearerToken) &&
            !string.IsNullOrWhiteSpace(bearerToken))
            return bearerToken;

        using var serviceKey = ParseSapServiceKey(context, providerId);
        var root = serviceKey.RootElement;
        var tokenUrl = ReadRequiredServiceKeyString(root, "tokenurl", providerId);
        var clientId = ReadRequiredServiceKeyString(root, "clientid", providerId);
        var clientSecret = ReadRequiredServiceKeyString(root, "clientsecret", providerId);

        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials"
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}")));

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"SAP AI Core token request failed with {(int)response.StatusCode}: {responseBody}");
        }

        using var document = await ReadJsonAsync(response, cancellationToken);
        return document.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("SAP AI Core token response did not include access_token.");
    }

    private static string ResolveSapEndpoint(AiModelRequestContext context, string providerId)
    {
        if (context.ProviderSettings.TryGetValue("endpoint", out var configuredEndpoint) &&
            !string.IsNullOrWhiteSpace(configuredEndpoint))
            return configuredEndpoint.TrimEnd('/');

        using var serviceKey = ParseSapServiceKey(context, providerId);
        var root = serviceKey.RootElement;
        foreach (var key in new[] { "endpoint", "url", "ai_api_url", "AI_API_URL" })
        {
            if (root.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString()!.TrimEnd('/');
        }

        if (root.TryGetProperty("serviceurls", out var serviceUrls) &&
            serviceUrls.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "AI_API_URL", "ai_api_url", "url" })
            {
                if (serviceUrls.TryGetProperty(key, out var value) &&
                    value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(value.GetString()))
                    return value.GetString()!.TrimEnd('/');
            }
        }

        throw new InvalidOperationException($"SAP AI Core provider '{providerId}' endpoint is missing from service-key.");
    }

    private static JsonDocument ParseSapServiceKey(AiModelRequestContext context, string providerId)
    {
        var serviceKey = RequireSetting(context, "service-key", providerId);
        return JsonDocument.Parse(serviceKey);
    }

    private static string ReadRequiredServiceKeyString(JsonElement root, string key, string providerId)
    {
        if (root.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(value.GetString()))
            return value.GetString()!;

        throw new InvalidOperationException($"SAP AI Core provider '{providerId}' service-key field '{key}' is missing.");
    }

    private static string CreateGoogleServiceAccountAssertion(string clientEmail, string privateKeyPem, string tokenUri, long issuedAt)
    {
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = clientEmail,
            scope = "https://www.googleapis.com/auth/cloud-platform",
            aud = tokenUri,
            iat = issuedAt,
            exp = issuedAt + 3600
        }));
        var unsigned = $"{header}.{payload}";
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{unsigned}.{Base64Url(signature)}";
    }

    private static byte[] GetAwsSigningKey(string secretKey, string dateStamp, string regionName, string serviceName)
    {
        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStamp);
        var kRegion = HmacSha256(kDate, regionName);
        var kService = HmacSha256(kRegion, serviceName);
        return HmacSha256(kService, "aws4_request");
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Sha256Hex(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return ToHex(hash);
    }

    private static string ToHex(byte[] bytes) =>
        Convert.ToHexString(bytes).ToLowerInvariant();

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}
