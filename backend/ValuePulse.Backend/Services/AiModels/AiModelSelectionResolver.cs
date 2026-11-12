using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiModelSelectionResolver : IAiModelSelectionResolver
{
    // Agents resolve models for several LLM calls at once inside one request (SQL batches, chart refinement), so
    // the lookups can't share the request's AppDbContext: each runs in its own short scope, cached for a minute.
    private readonly IServiceScopeFactory _scopes;
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan SettingsCacheTtl = TimeSpan.FromSeconds(60);
    private readonly AiLocalModelCatalog _localCatalog;
    private readonly AiDefaultProviderOptions _chatDefaults;
    private readonly AiEmbeddingOptions _embeddingDefaults;
    private readonly AiProviderRuntimeOptions _runtimeOptions;
    private readonly AiModelRoutingOptions _routing;

    public AiModelSelectionResolver(
        IServiceScopeFactory scopes,
        IMemoryCache cache,
        AiLocalModelCatalog localCatalog,
        IOptions<AiDefaultProviderOptions> chatDefaults,
        IOptions<AiEmbeddingOptions> embeddingDefaults,
        IOptions<AiProviderRuntimeOptions> runtimeOptions,
        IOptions<AiModelRoutingOptions> routing)
    {
        _routing = routing.Value;
        _scopes = scopes;
        _cache = cache;
        _localCatalog = localCatalog;
        _chatDefaults = chatDefaults.Value;
        _embeddingDefaults = embeddingDefaults.Value;
        _runtimeOptions = runtimeOptions.Value;
    }

    public async Task<AiModelRequestContext> ResolveChatAsync(AiModelRequestContext context, CancellationToken cancellationToken = default)
    {
        var resolved = Copy(context);
        var callerPinnedModel = !string.IsNullOrWhiteSpace(context.ModelId);
        ApplyDefaults(resolved, _chatDefaults.ProviderId, _chatDefaults.ModelId, _chatDefaults.DeploymentName, _chatDefaults.Endpoint, _chatDefaults.ApiKey);

        if (!callerPinnedModel)
            ApplyConfiguredRouting(resolved);

        await ApplyComponentSelectionAsync(resolved, cancellationToken);

        ResolveCatalogModelId(resolved);
        await ApplyProviderRuntimeAsync(resolved, cancellationToken);
        return resolved;
    }

    public async Task<AiModelRequestContext> ResolveEmbeddingAsync(AiModelRequestContext context, CancellationToken cancellationToken = default)
    {
        var resolved = Copy(context);
        ApplyDefaults(resolved, _embeddingDefaults.ProviderId, _embeddingDefaults.ModelId, _embeddingDefaults.DeploymentName, _embeddingDefaults.Endpoint, _embeddingDefaults.ApiKey);
        await ApplyComponentSelectionAsync(resolved, cancellationToken);
        ResolveCatalogModelId(resolved);
        await ApplyProviderRuntimeAsync(resolved, cancellationToken);
        return resolved;
    }

    /// <summary>Ai:Routing: component override, else tier mapping. Leaves the default model when neither is configured.</summary>
    private void ApplyConfiguredRouting(AiModelRequestContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ComponentId))
            return;

        context.TierKey ??= AiComponentCatalog.GetTierKey(context.ComponentId);

        string? model = null;
        if (_routing.Components.TryGetValue(context.ComponentId, out var byComponent) && !string.IsNullOrWhiteSpace(byComponent))
            model = byComponent;
        else if (context.TierKey != null && _routing.Tiers.TryGetValue(context.TierKey, out var byTier) && !string.IsNullOrWhiteSpace(byTier))
            model = byTier;

        if (model == null)
            return;

        var provider = string.IsNullOrWhiteSpace(_routing.ProviderId) ? _chatDefaults.ProviderId : _routing.ProviderId;
        if (!string.Equals(provider, context.ProviderId, StringComparison.Ordinal))
        {
            // Different provider than the default: drop the default's endpoint/key so the provider runtime resolves its own.
            context.ProviderId = provider;
            context.ProviderKind = AiProviderKind.Unsupported;
            context.Endpoint = null;
            context.ApiKey = null;
        }
        context.ModelId = model.Trim();
        context.DeploymentName = context.ModelId;
    }

    private void ResolveCatalogModelId(AiModelRequestContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ModelId))
            return;

        if (_localCatalog.TryResolveSelection(context.ModelId, out var providerId, out var apiModelId))
        {
            context.ProviderId = providerId;
            context.ModelId = apiModelId;
            context.DeploymentName = apiModelId;
            return;
        }

        if (string.IsNullOrWhiteSpace(context.ProviderId))
            return;

        var resolvedApiModelId = _localCatalog.ResolveApiModelId(context.ProviderId, context.ModelId);
        if (string.IsNullOrWhiteSpace(resolvedApiModelId))
            return;

        context.ModelId = resolvedApiModelId;
        context.DeploymentName = resolvedApiModelId;
    }

    private async Task ApplyComponentSelectionAsync(AiModelRequestContext context, CancellationToken cancellationToken)
    {
        if (context.CompanyId is not > 0 || string.IsNullOrWhiteSpace(context.ComponentId))
            return;

        var companyId = context.CompanyId;
        var componentId = context.ComponentId;
        var selection = await _cache.GetOrCreateAsync(("ai-component-selection", companyId, componentId), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = SettingsCacheTtl;
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.AiComponentModelSelections
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.ComponentId == componentId, cancellationToken);
        });

        if (selection == null)
            return;

        context.ProviderId = selection.ProviderId;
        context.ProviderKind = AiProviderKind.Unsupported;
        context.ModelId = selection.ModelId;
        context.DeploymentName = selection.ModelId;
        context.Endpoint = null;
        context.ApiKey = null;
        context.ProviderSettings = new Dictionary<string, string?>();
    }

    private async Task ApplyProviderRuntimeAsync(AiModelRequestContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(context.ProviderId))
            return;

        var settings = context.ProviderSettings;
        if (context.CompanyId is > 0)
        {
            var companyId = context.CompanyId;
            var providerId = context.ProviderId;
            var config = await _cache.GetOrCreateAsync(("ai-provider-config", companyId, providerId), async e =>
            {
                e.AbsoluteExpirationRelativeToNow = SettingsCacheTtl;
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                return await db.AiProviderConfigurations
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ProviderId == providerId, cancellationToken);
            });

            if (config != null)
                settings = config.Settings;
        }

        context.ProviderSettings = new Dictionary<string, string?>(settings);
        var runtime = AiProviderRuntimeCatalog.Resolve(context.ProviderId, _runtimeOptions, context.ProviderSettings);
        context.ProviderKind = runtime.Kind;

        if (string.IsNullOrWhiteSpace(context.Endpoint) && !string.IsNullOrWhiteSpace(runtime.Endpoint))
            context.Endpoint = runtime.Endpoint;

        if (context.ProviderKind == AiProviderKind.Azure &&
            string.IsNullOrWhiteSpace(context.Endpoint) &&
            context.ProviderSettings.TryGetValue("resource-name", out var resourceName) &&
            !string.IsNullOrWhiteSpace(resourceName))
            context.Endpoint = $"https://{resourceName}.openai.azure.com";

        if (context.ProviderSettings.TryGetValue(runtime.ApiKeySettingKey, out var apiKey) && !string.IsNullOrWhiteSpace(apiKey))
            context.ApiKey = apiKey;
    }

    private static void ApplyDefaults(
        AiModelRequestContext context,
        string providerId,
        string modelId,
        string? deploymentName,
        string? endpoint,
        string? apiKey)
    {
        context.ProviderId ??= providerId;
        context.ModelId ??= modelId;
        context.DeploymentName ??= deploymentName ?? modelId;
        context.Endpoint ??= endpoint;
        context.ApiKey ??= apiKey;
    }

    private static AiModelRequestContext Copy(AiModelRequestContext context) =>
        new()
        {
            CompanyId = context.CompanyId,
            UserId = context.UserId,
            SessionId = context.SessionId,
            ThreadId = context.ThreadId,
            ComponentId = context.ComponentId,
            ComponentName = context.ComponentName,
            TierKey = context.TierKey,
            ProviderId = context.ProviderId,
            ProviderKind = context.ProviderKind,
            ModelId = context.ModelId,
            DeploymentName = context.DeploymentName,
            Endpoint = context.Endpoint,
            ApiKey = context.ApiKey,
            ProviderSettings = new Dictionary<string, string?>(context.ProviderSettings)
        };
}
