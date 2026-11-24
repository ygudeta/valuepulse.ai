using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.AiModels;

public sealed class AiLocalModelCatalog
{
    private static readonly HashSet<string> SupportedProviderIds = new(StringComparer.Ordinal)
    {
        "wfrdzzmkiy",
        "bkx4e4x0gr",
        "vzn4eixizl",
        "6yv9ofkjoi",
        "muutq96xuz",
        "mo7syy6z8w",
        "zvxt7dckls",
        "iv8mszjx6m",
        "scmhi4p9k1",
        "sqpiwmaczz", // Fireworks AI
        "spguw8qcjt", // Baseten
        ValuePulse.Backend.Connectors.AI.AiProviderIds.Databricks,
        ValuePulse.Backend.Connectors.AI.AiProviderIds.Ollama,
        ValuePulse.Backend.Connectors.AI.AiProviderIds.LmStudio
    };

    private readonly Dictionary<string, CatalogEntry> _entriesById;
    private readonly Dictionary<string, IReadOnlyList<AiModelDto>> _modelsByProvider;
    private readonly Dictionary<string, Dictionary<string, string>> _apiModelIdByProviderAndKey;

    public AiLocalModelCatalog(IWebHostEnvironment environment)
        : this(
            Path.Combine(environment.ContentRootPath, "Data", "ai-models-us-catalog.json"),
            Path.Combine(environment.ContentRootPath, "Data", "ai-models-image-overrides.json"))
    {
    }

    public AiLocalModelCatalog(string usCatalogPath)
        : this(usCatalogPath, ResolveImageOverridesPath(usCatalogPath))
    {
    }

    public AiLocalModelCatalog(string usCatalogPath, string? imageOverridesPath)
    {
        var imageOverrides = AiModelImageOverrides.Load(imageOverridesPath);
        (_entriesById, _modelsByProvider, _apiModelIdByProviderAndKey) = LoadUsCatalog(usCatalogPath, imageOverrides);
    }

    public static bool IsSupportedProvider(string providerId) =>
        SupportedProviderIds.Contains(providerId);

    public static IReadOnlyCollection<string> SupportedProviderIdsList => SupportedProviderIds;

    public IReadOnlyList<AiModelDto> GetAllModels() =>
        _entriesById.Values
            .Select(e => e.Model)
            .OrderBy(m => m.Name)
            .ToList();

    public IReadOnlyList<AiModelDto> GetModels(string providerId) =>
        _modelsByProvider.TryGetValue(providerId, out var models)
            ? models
            : Array.Empty<AiModelDto>();

    public AiModelDto? TryGetModelById(string catalogId)
    {
        if (string.IsNullOrWhiteSpace(catalogId))
            return null;

        return _entriesById.TryGetValue(catalogId, out var entry) ? entry.Model : null;
    }

    public AiModelDto? TryGetModel(string catalogOrApiId)
    {
        if (string.IsNullOrWhiteSpace(catalogOrApiId))
            return null;

        if (_entriesById.TryGetValue(catalogOrApiId, out var byId))
            return byId.Model;

        return _entriesById.Values
            .FirstOrDefault(e => string.Equals(e.ApiModelId, catalogOrApiId, StringComparison.Ordinal))
            ?.Model;
    }

    public bool TryResolveSelection(string catalogId, out string providerId, out string apiModelId)
    {
        providerId = "";
        apiModelId = "";

        if (!_entriesById.TryGetValue(catalogId, out var entry))
            return false;

        providerId = entry.ProviderId;
        apiModelId = entry.ApiModelId;
        return true;
    }

    public AiModelDto? TryGetModel(string providerId, string catalogOrApiId)
    {
        if (TryGetModelById(catalogOrApiId) is { } byCatalogId &&
            string.Equals(GetProviderId(catalogOrApiId), providerId, StringComparison.Ordinal))
            return byCatalogId;

        var providerModels = GetModels(providerId);
        return providerModels.FirstOrDefault(m => string.Equals(m.Id, catalogOrApiId, StringComparison.Ordinal))
            ?? providerModels.FirstOrDefault(m =>
                _entriesById.TryGetValue(m.Id, out var entry) &&
                string.Equals(entry.ApiModelId, catalogOrApiId, StringComparison.Ordinal));
    }

    public string? ResolveApiModelId(string providerId, string? catalogOrApiId)
    {
        if (string.IsNullOrWhiteSpace(catalogOrApiId))
            return catalogOrApiId;

        if (_entriesById.TryGetValue(catalogOrApiId, out var entry) &&
            string.Equals(entry.ProviderId, providerId, StringComparison.Ordinal))
            return entry.ApiModelId;

        if (_apiModelIdByProviderAndKey.TryGetValue(providerId, out var lookup) &&
            lookup.TryGetValue(catalogOrApiId, out var apiModelId))
            return apiModelId;

        return catalogOrApiId;
    }

    private string? GetProviderId(string catalogId) =>
        _entriesById.TryGetValue(catalogId, out var entry) ? entry.ProviderId : null;

    private static string? ResolveImageOverridesPath(string usCatalogPath)
    {
        var directory = Path.GetDirectoryName(usCatalogPath);
        if (string.IsNullOrWhiteSpace(directory))
            return null;

        var overridesPath = Path.Combine(directory, "ai-models-image-overrides.json");
        return File.Exists(overridesPath) ? overridesPath : null;
    }

    private static (
        Dictionary<string, CatalogEntry> EntriesById,
        Dictionary<string, IReadOnlyList<AiModelDto>> ModelsByProvider,
        Dictionary<string, Dictionary<string, string>> ApiModelIdLookup) LoadUsCatalog(
        string catalogPath,
        AiModelImageOverrides imageOverrides)
    {
        if (!File.Exists(catalogPath))
            throw new FileNotFoundException($"AI model catalog not found at '{catalogPath}'.");

        using var stream = File.OpenRead(catalogPath);
        var document = JsonSerializer.Deserialize<UsCatalogDocument>(stream, SerializerOptions)
            ?? throw new InvalidOperationException("AI model catalog file is empty or invalid.");

        var entriesById = new Dictionary<string, CatalogEntry>(StringComparer.Ordinal);
        var modelsByProvider = new Dictionary<string, List<AiModelDto>>(StringComparer.Ordinal);
        var apiModelIdLookup = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        foreach (var (providerId, rawEntries) in document.Providers)
        {
            if (!IsSupportedProvider(providerId))
                continue;

            var models = new List<AiModelDto>(rawEntries.Count);
            var lookup = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var rawEntry in rawEntries)
            {
                if (string.IsNullOrWhiteSpace(rawEntry.Id))
                    throw new InvalidOperationException($"AI model catalog entry for provider '{providerId}' is missing an id.");

                if (entriesById.ContainsKey(rawEntry.Id))
                    throw new InvalidOperationException($"Duplicate AI model catalog id '{rawEntry.Id}'.");

                var model = new AiModelDto
                {
                    Id = rawEntry.Id,
                    Name = rawEntry.Name,
                    Description = rawEntry.Description,
                    Image = imageOverrides.Resolve(rawEntry.Name, providerId, rawEntry.Image),
                    Costs = rawEntry.Costs ?? new AiModelCostsDto(),
                    Limits = rawEntry.Limits ?? new AiModelLimitsDto()
                };

                var catalogEntry = new CatalogEntry
                {
                    ProviderId = providerId,
                    ApiModelId = rawEntry.ModelId,
                    Model = model
                };

                entriesById[rawEntry.Id] = catalogEntry;
                models.Add(model);
                lookup[rawEntry.Id] = rawEntry.ModelId;
                lookup[rawEntry.ModelId] = rawEntry.ModelId;
            }

            modelsByProvider[providerId] = models.OrderBy(m => m.Name).ToList();
            apiModelIdLookup[providerId] = lookup;
        }

        var readOnlyModelsByProvider = modelsByProvider.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<AiModelDto>)kvp.Value,
            StringComparer.Ordinal);

        return (entriesById, readOnlyModelsByProvider, apiModelIdLookup);
    }

    private static JsonSerializerOptions SerializerOptions => new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed class CatalogEntry
    {
        public required string ProviderId { get; init; }
        public required string ApiModelId { get; init; }
        public required AiModelDto Model { get; init; }
    }

    private sealed class UsCatalogDocument
    {
        [JsonPropertyName("providers")]
        public Dictionary<string, List<UsModelEntry>> Providers { get; set; } = new();
    }

    private sealed class UsModelEntry
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("modelId")]
        public string ModelId { get; set; } = "";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("image")]
        public string? Image { get; set; }

        [JsonPropertyName("costs")]
        public AiModelCostsDto? Costs { get; set; }

        [JsonPropertyName("limits")]
        public AiModelLimitsDto? Limits { get; set; }
    }
}
