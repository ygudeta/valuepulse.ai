using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiModelCatalogService
{
    private readonly AppDbContext _context;
    private readonly AiLocalModelCatalog _localCatalog;
    private readonly ILogger<AiModelCatalogService> _logger;
    private readonly IMemoryCache _cache;
    private readonly AiModelRoutingOptions _routing;
    private readonly AiDefaultProviderOptions _chat;
    private readonly AiEmbeddingOptions _embeddings;
    private readonly AiProviderDirectory _directory;

    public AiModelCatalogService(
        AppDbContext context,
        AiLocalModelCatalog localCatalog,
        ILogger<AiModelCatalogService> logger,
        IMemoryCache cache,
        IOptions<AiModelRoutingOptions> routing,
        IOptions<AiDefaultProviderOptions> chat,
        IOptions<AiEmbeddingOptions> embeddings,
        AiProviderDirectory directory)
    {
        _directory = directory;
        _context = context;
        _localCatalog = localCatalog;
        _logger = logger;
        _cache = cache;
        _routing = routing.Value;
        _chat = chat.Value;
        _embeddings = embeddings.Value;
    }

    public async Task<IReadOnlyList<AiProviderDto>> GetProvidersAsync(long companyId, CancellationToken cancellationToken = default)
    {
        var configurations = await _context.AiProviderConfigurations
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .ToDictionaryAsync(c => c.ProviderId, cancellationToken);

        var providers = AiProviderCatalog.CreateProviders()
            .Where(provider => AiLocalModelCatalog.IsSupportedProvider(provider.Id))
            .ToList();
        foreach (var provider in providers)
        {
            provider.Status = configurations.TryGetValue(provider.Id, out var config) ? config.Status : "notConfigured";
            // Databricks via the company's connection, local servers when they answer
            if (await _directory.StatusAsync(companyId, provider.Id, cancellationToken) is { } live && provider.Status != "configured")
                provider.Status = live;
            // the platform's own provider (its key comes with ValuePulse): usable without connecting anything
            if (provider.Status == "notConfigured" && (provider.Id == _chat.ProviderId || provider.Id == _routing.ProviderId))
                provider.Status = "platform";
        }
        // usable providers first: they're the ones an override can pick from right away
        static int Rank(string? s) => s is "platform" or "configured" or "connected" or "running" ? 0 : s == "invalid" ? 1 : 2;
        return providers.OrderBy(p => Rank(p.Status)).ThenBy(p => p.Name).ToList();
    }

    public Task<IReadOnlyList<AiModelDto>> GetAllModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AiModelDto>>(
            _localCatalog.GetAllModels().Select(AiModelApiMapper.ToApiModel).ToList());

    public async Task<IReadOnlyList<AiModelDto>> GetModelsAsync(long companyId, string providerId, CancellationToken cancellationToken = default)
    {
        // Databricks endpoints and local models are listed by the provider itself
        if (await _directory.LiveModelsAsync(companyId, providerId, cancellationToken) is { } live)
            return live;
        return await GetModelsAsync(providerId, cancellationToken);
    }

    public Task<IReadOnlyList<AiModelDto>> GetModelsAsync(string providerId, CancellationToken cancellationToken = default)
    {
        if (!AiLocalModelCatalog.IsSupportedProvider(providerId))
        {
            _logger.LogDebug("Provider '{ProviderId}' is not supported for the UI model catalog.", LogSafe.Clean(providerId));
            return Task.FromResult<IReadOnlyList<AiModelDto>>(Array.Empty<AiModelDto>());
        }

        if (AiProviderCatalog.GetProvider(providerId) == null)
            return Task.FromResult<IReadOnlyList<AiModelDto>>(Array.Empty<AiModelDto>());

        return Task.FromResult<IReadOnlyList<AiModelDto>>(
            _localCatalog.GetModels(providerId).Select(AiModelApiMapper.ToApiModel).ToList());
    }

    /// <summary>
    /// Every AI component with the model it really runs on (same precedence as the resolver), where that comes
    /// from, any max-token cap, and its last 30 days of usage. The first item is the company default.
    /// </summary>
    public async Task<IReadOnlyList<AiComponentDto>> GetComponentsAsync(long companyId, CancellationToken cancellationToken = default)
    {
        var selections = await GetSelectionsAsync(companyId, cancellationToken);
        selections.TryGetValue(AiComponentCatalog.SystemWideComponentId, out var companyDefault);
        var usage = await UsageByComponentAsync(companyId, 30, cancellationToken);

        var systemWide = AiComponentCatalog.CreateSystemWideComponent(companyDefault);
        var platform = new AiEffectiveChoice(_chat.ProviderId, _chat.ModelId, "default", "Platform default", null, null);
        var companyChoice = companyDefault != null && !string.IsNullOrWhiteSpace(companyDefault.ModelId)
            ? new AiEffectiveChoice(companyDefault.ProviderId, companyDefault.ModelId, "company", "Company default", AiEffectiveModel.MaxTokensOf(companyDefault.Settings), "company")
            : platform with { MaxTokens = AiEffectiveModel.MaxTokensOf(companyDefault?.Settings), MaxTokensSource = companyDefault == null ? null : "company" };
        Apply(systemWide, companyChoice, platform, null);
        systemWide.Name = "Company default";
        systemWide.Description = "Used by every chat component that has no override of its own. Platform routing (stronger models for complex tiers) applies only while this is not set.";

        var components = AiComponentCatalog.CreateComponents(selections, AiComponentCatalog.CreateFallbackModel()).ToList();
        foreach (var component in components)
        {
            selections.TryGetValue(component.Id, out var own);
            var effective = AiEffectiveModel.Resolve(component.Id, own, companyDefault, _routing, _chat, _embeddings);
            var inherited = AiEffectiveModel.Inherited(component.Id, companyDefault, _routing, _chat, _embeddings);
            Apply(component, effective, inherited, usage.GetValueOrDefault(component.Id));
        }

        return new[] { systemWide }.Concat(components).ToList();
    }

    private void Apply(AiComponentDto component, AiEffectiveChoice effective, AiEffectiveChoice inherited, AiComponentUsageDto? usage)
    {
        (component.Provider, component.Model) = Describe(effective.ProviderId, effective.ModelId);
        component.Source = effective.Source;
        component.SourceLabel = effective.SourceLabel;
        component.MaxTokens = effective.MaxTokens;
        component.MaxTokensSource = effective.MaxTokensSource;
        var (inheritedProvider, inheritedModel) = Describe(inherited.ProviderId, inherited.ModelId);
        component.Inherited = new AiInheritedModelDto { Provider = inheritedProvider, Model = inheritedModel, SourceLabel = inherited.SourceLabel };
        component.Usage = usage ?? new AiComponentUsageDto();
    }

    /// <summary>Catalog entry (name, logo, limits, prices) for a provider + catalog-or-API model id.</summary>
    private (AiProviderDto Provider, AiModelDto Model) Describe(string providerId, string modelId)
    {
        var catalogModel = _localCatalog.TryGetModel(providerId, modelId) ?? _localCatalog.TryGetModel(modelId);
        var provider = AiProviderCatalog.GetProvider(providerId);
        if (catalogModel != null && _localCatalog.TryResolveSelection(catalogModel.Id, out var catalogProvider, out _))
            provider = AiProviderCatalog.GetProvider(catalogProvider) ?? provider;
        provider ??= new AiProviderDto { Id = providerId, Name = providerId };
        var model = catalogModel != null
            ? AiModelApiMapper.ToApiModel(catalogModel)
            : new AiModelDto { Id = modelId, Name = modelId, Costs = new AiModelCostsDto(), Limits = new AiModelLimitsDto(), Image = provider.Image };
        return (provider, model);
    }

    private async Task<Dictionary<string, AiComponentUsageDto>> UsageByComponentAsync(long companyId, int days, CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow.AddDays(-days);
        var rows = await _context.AiUsageRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.CreatedAt >= since && r.ComponentId != null)
            .Select(r => new { r.ComponentId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost, r.CreatedAt, r.ModelId, r.ProviderId })
            .ToListAsync(cancellationToken);
        // usage logging doesn't price calls yet: estimate from the catalog's per-1M prices when no cost was recorded
        var prices = new Dictionary<string, AiModelCostsDto?>();
        decimal CostOf(string providerId, string modelId, int input, int output, int cacheRead, decimal recorded)
        {
            if (recorded > 0) return recorded;
            var key = providerId + "|" + modelId;
            if (!prices.TryGetValue(key, out var c))
                prices[key] = c = (_localCatalog.TryGetModel(providerId, modelId) ?? _localCatalog.TryGetModel(modelId))?.Costs;
            if (c == null) return 0;
            var fresh = Math.Max(0, input - cacheRead);
            return ((decimal)fresh * (decimal)c.Input + (decimal)cacheRead * (decimal)(c.Cache ?? c.Input) + (decimal)output * (decimal)c.Output) / 1_000_000m;
        }

        return rows.GroupBy(r => r.ComponentId!).ToDictionary(g => g.Key, g =>
        {
            var last = g.MaxBy(r => r.CreatedAt)!;
            return new AiComponentUsageDto
            {
                Days = days,
                Requests = g.Count(),
                InputTokens = g.Sum(r => (long)r.InputTokens),
                OutputTokens = g.Sum(r => (long)r.OutputTokens),
                Cost = g.Sum(r => CostOf(r.ProviderId, r.ModelId, r.InputTokens, r.OutputTokens, r.CacheReadTokens, r.EstimatedTotalCost)),
                LastUsedAt = last.CreatedAt,
                LastModel = last.ModelId,
            };
        });
    }

    /// <summary>The resolver caches selections for a minute; drop them so a change applies to the next call.</summary>
    private void Evict(long companyId, string componentId) =>
        _cache.Remove(("ai-component-selection", (long?)companyId, componentId));

    public async Task<AiComponentDto?> GetComponentAsync(
        long companyId,
        string componentId,
        CancellationToken cancellationToken = default)
    {
        if (!AiComponentCatalog.IsKnownComponentId(componentId))
            return null;

        var components = await GetComponentsAsync(companyId, cancellationToken);
        return components.FirstOrDefault(c => string.Equals(c.Id, componentId, StringComparison.Ordinal));
    }

    public async Task<AiComponentModelSelectionDb> CreateComponentSelectionAsync(
        long companyId,
        string componentId,
        AiComponentModelSelectionPayload payload,
        CancellationToken cancellationToken = default)
    {
        ValidateComponentSelectionRequest(componentId, payload);

        var existing = await _context.AiComponentModelSelections
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ComponentId == componentId, cancellationToken);

        // the page saves with POST whether or not an override exists: update in place
        return await PersistComponentSelectionAsync(companyId, componentId, payload, existing, cancellationToken);
    }

    public async Task<AiComponentModelSelectionDb> UpdateComponentSelectionAsync(
        long companyId,
        string componentId,
        AiComponentModelSelectionPayload payload,
        CancellationToken cancellationToken = default)
    {
        ValidateComponentSelectionRequest(componentId, payload);

        var existing = await _context.AiComponentModelSelections
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ComponentId == componentId, cancellationToken);

        if (existing == null)
            throw new AiComponentSelectionException(
                $"Component '{componentId}' has no model selection. Use POST to create one.",
                StatusCodes.Status404NotFound);

        return await PersistComponentSelectionAsync(companyId, componentId, payload, existing, cancellationToken);
    }

    public async Task DeleteComponentSelectionAsync(
        long companyId,
        string componentId,
        CancellationToken cancellationToken = default)
    {
        if (!AiComponentCatalog.IsKnownComponentId(componentId))
            throw new AiComponentSelectionException($"Unknown component '{componentId}'.", StatusCodes.Status404NotFound);

        var existing = await _context.AiComponentModelSelections
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ComponentId == componentId, cancellationToken);

        if (existing == null)
            throw new AiComponentSelectionException(
                $"Component '{componentId}' has no model selection to delete.",
                StatusCodes.Status404NotFound);

        _context.AiComponentModelSelections.Remove(existing);
        await _context.SaveChangesAsync(cancellationToken);
        Evict(companyId, componentId);
    }

    public async Task<AiProviderConfigurationDb> SaveProviderSettingsAsync(
        long companyId,
        long ownerId,
        string providerId,
        Dictionary<string, string?> settings,
        CancellationToken cancellationToken = default)
    {
        var provider = AiProviderCatalog.GetProvider(providerId);
        if (provider == null)
            throw new InvalidOperationException($"Unknown AI provider '{providerId}'.");

        var existing = await _context.AiProviderConfigurations
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ProviderId == providerId, cancellationToken);

        if (existing == null)
        {
            existing = new AiProviderConfigurationDb
            {
                CompanyId = companyId,
                OwnerId = ownerId,
                ProviderId = providerId,
                CreatedDate = DateTime.UtcNow
            };
            _context.AiProviderConfigurations.Add(existing);
        }

        existing.Settings = MergeSettings(provider, existing.Settings, settings);
        existing.Status = HasRequiredSettings(provider, existing.Settings) ? "configured" : "invalid";
        existing.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<AiComponentModelSelectionDb?> SaveComponentSelectionAsync(
        long companyId,
        string componentId,
        AiComponentModelSelectionPayload payload,
        CancellationToken cancellationToken = default)
    {
        var existing = await _context.AiComponentModelSelections
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ComponentId == componentId, cancellationToken);

        if (string.IsNullOrWhiteSpace(payload.ModelId) && string.IsNullOrWhiteSpace(payload.Model))
        {
            if (existing != null)
            {
                _context.AiComponentModelSelections.Remove(existing);
                await _context.SaveChangesAsync(cancellationToken);
                Evict(companyId, componentId);
            }

            return null;
        }

        NormalizeComponentSelectionPayload(payload);
        return await PersistComponentSelectionAsync(companyId, componentId, payload, existing, cancellationToken);
    }

    private static void ValidateComponentSelectionRequest(string componentId, AiComponentModelSelectionPayload payload)
    {
        if (!AiComponentCatalog.IsKnownComponentId(componentId))
            throw new AiComponentSelectionException($"Unknown component '{componentId}'.", StatusCodes.Status404NotFound);

        NormalizeComponentSelectionPayload(payload);

        if (string.IsNullOrWhiteSpace(payload.ModelId) && AiEffectiveModel.MaxTokensOf(payload.Settings) == null)
            throw new AiComponentSelectionException(
                $"Choose a model or set max tokens ({AiEffectiveModel.MinMaxTokens}–{AiEffectiveModel.MaxMaxTokens}).",
                StatusCodes.Status400BadRequest);
    }

    private void ValidateResolvedComponentSelection(AiComponentModelSelectionPayload payload)
    {
        // a Databricks serving endpoint or a local model: named by the provider, not in the catalog
        if (AiProviderIds.IsLive(payload.ProviderId) && !string.IsNullOrWhiteSpace(payload.ModelId))
            return;

        if (!_localCatalog.TryResolveSelection(payload.ModelId!, out var providerId, out _))
        {
            var catalogModel = _localCatalog.TryGetModel(payload.ModelId!);
            if (catalogModel == null)
                throw new AiComponentSelectionException($"Unknown model '{payload.ModelId}'.", StatusCodes.Status400BadRequest);

            if (!_localCatalog.TryResolveSelection(catalogModel.Id, out providerId, out _))
                throw new AiComponentSelectionException($"Unknown model '{payload.ModelId}'.", StatusCodes.Status400BadRequest);

            payload.ModelId = catalogModel.Id;
        }

        if (!string.IsNullOrWhiteSpace(payload.ProviderId) &&
            !string.Equals(payload.ProviderId, providerId, StringComparison.Ordinal))
        {
            throw new AiComponentSelectionException(
                $"providerId '{payload.ProviderId}' does not match model '{payload.ModelId}'.",
                StatusCodes.Status400BadRequest);
        }

        payload.ProviderId = providerId;
    }

    private static void NormalizeComponentSelectionPayload(AiComponentModelSelectionPayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.ModelId) && !string.IsNullOrWhiteSpace(payload.Model))
            payload.ModelId = payload.Model;
    }

    private async Task<AiComponentModelSelectionDb> PersistComponentSelectionAsync(
        long companyId,
        string componentId,
        AiComponentModelSelectionPayload payload,
        AiComponentModelSelectionDb? existing,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(payload.ModelId))
            ValidateResolvedComponentSelection(payload);
        else
            payload.ProviderId = ""; // max-tokens-only override: the model stays inherited

        if (existing == null)
        {
            existing = new AiComponentModelSelectionDb
            {
                CompanyId = companyId,
                ComponentId = componentId,
                CreatedDate = DateTime.UtcNow
            };
            _context.AiComponentModelSelections.Add(existing);
        }

        existing.ProviderId = payload.ProviderId ?? "";
        existing.ModelId = payload.ModelId ?? "";
        var maxTokens = AiEffectiveModel.MaxTokensOf(payload.Settings);
        existing.Settings = maxTokens == null ? null : new Dictionary<string, object> { { AiEffectiveModel.MaxTokensKey, maxTokens.Value } };
        existing.UpdatedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        Evict(companyId, componentId);
        return existing;
    }

    public async Task MarkProviderTestedAsync(long companyId, string providerId, bool succeeded, CancellationToken cancellationToken = default)
    {
        var existing = await _context.AiProviderConfigurations
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.ProviderId == providerId, cancellationToken);

        if (existing == null)
            return;

        existing.Status = succeeded ? "configured" : "invalid";
        existing.LastValidatedAt = DateTime.UtcNow;
        existing.UpdatedDate = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<AiUsageSummaryDto> GetUsageSummaryAsync(long companyId, CancellationToken cancellationToken = default)
    {
        var rows = await _context.AiUsageRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .ToListAsync(cancellationToken);

        return Summarize(rows);
    }

    public async Task<IReadOnlyList<AiUsageGroupDto>> GetUsageGroupsAsync(
        long companyId,
        string? groupBy,
        CancellationToken cancellationToken = default)
    {
        var rows = await _context.AiUsageRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => GroupKey(r, groupBy))
            .Select(g =>
            {
                var summary = Summarize(g);
                return new AiUsageGroupDto
                {
                    Key = g.Key.Key,
                    Label = g.Key.Label,
                    TotalRequests = summary.TotalRequests,
                    TotalTokens = summary.TotalTokens,
                    InputTokens = summary.InputTokens,
                    OutputTokens = summary.OutputTokens,
                    EstimatedTotalCost = summary.EstimatedTotalCost
                };
            })
            .OrderByDescending(g => g.TotalTokens)
            .ToList();
    }

    private async Task<IReadOnlyDictionary<string, AiConfiguredComponentModel>> GetSelectionsAsync(long companyId, CancellationToken cancellationToken)
    {
        return await _context.AiComponentModelSelections
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .ToDictionaryAsync(
                s => s.ComponentId,
                s => new AiConfiguredComponentModel
                {
                    ProviderId = s.ProviderId,
                    ModelId = s.ModelId,
                    Settings = s.Settings
                },
                cancellationToken);
    }

    private AiComponentDto EnrichComponentModel(AiComponentDto component)
    {
        if (component.Model == null)
            return component;

        var catalogModel = component.Provider == null
            ? _localCatalog.TryGetModel(component.Model.Id)
            : _localCatalog.TryGetModel(component.Provider.Id, component.Model.Id)
              ?? _localCatalog.TryGetModel(component.Model.Id);

        if (catalogModel == null)
            return component;

        component.Model = AiModelApiMapper.ToApiModel(catalogModel);

        if (component.Provider == null &&
            _localCatalog.TryResolveSelection(catalogModel.Id, out var providerId, out _))
        {
            component.Provider = AiProviderCatalog.GetProvider(providerId)
                ?? new AiProviderDto { Id = providerId, Name = providerId };
        }

        return component;
    }

    private static Dictionary<string, string?> MergeSettings(
        AiProviderDto provider,
        Dictionary<string, string?> existing,
        Dictionary<string, string?> incoming)
    {
        var result = new Dictionary<string, string?>(existing);
        foreach (var setting in provider.Settings)
        {
            if (!incoming.TryGetValue(setting.Key, out var incomingValue))
                continue;

            if (string.IsNullOrWhiteSpace(incomingValue) && IsSecret(setting.Key))
                continue;

            result[setting.Key] = incomingValue;
        }

        return result;
    }

    private static bool HasRequiredSettings(AiProviderDto provider, Dictionary<string, string?> settings) =>
        provider.Settings
            .Where(s => s.Required == true)
            .All(s => settings.TryGetValue(s.Key, out var value) && !string.IsNullOrWhiteSpace(value));

    public static AiProviderDto MaskProviderSettings(AiProviderDto provider, AiProviderConfigurationDb? configuration)
    {
        provider.Status = configuration?.Status ?? "notConfigured";
        return provider;
    }

    public static Dictionary<string, string?> MaskSettings(Dictionary<string, string?> settings) =>
        settings.ToDictionary(
            kvp => kvp.Key,
            kvp => IsSecret(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value) ? "********" : kvp.Value);

    private static bool IsSecret(string key)
    {
        var normalized = key.ToLowerInvariant();
        return normalized.Contains("key") ||
               normalized.Contains("secret") ||
               normalized.Contains("token") ||
               normalized.Contains("credential") ||
               normalized.Contains("service-key");
    }

    private static AiUsageSummaryDto Summarize(IEnumerable<AiUsageRecordDb> rows)
    {
        var list = rows.ToList();
        return new AiUsageSummaryDto
        {
            TotalRequests = list.Count,
            TotalTokens = list.Sum(r => (long)r.TotalTokens),
            InputTokens = list.Sum(r => (long)r.InputTokens),
            OutputTokens = list.Sum(r => (long)r.OutputTokens),
            EstimatedTotalCost = list.Sum(r => r.EstimatedTotalCost)
        };
    }

    private static (string Key, string Label) GroupKey(AiUsageRecordDb row, string? groupBy)
    {
        return (groupBy ?? "model").ToLowerInvariant() switch
        {
            "user" => (row.UserId?.ToString() ?? "unknown", row.UserId?.ToString() ?? "Unknown User"),
            "component" => (row.ComponentId ?? "unknown", row.ComponentName ?? row.ComponentId ?? "Unknown Component"),
            "provider" => (row.ProviderId, row.ProviderId),
            _ => (row.ModelId, row.ModelId)
        };
    }
}
