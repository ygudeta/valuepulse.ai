using System.Text.Json;
using ValuePulse.Backend.Models.API.AIModels;

namespace ValuePulse.Backend.API.Services.AiModels;

public static class ModelsDevModelMapper
{
    public static AiModelDto Map(JsonElement modelElement, string? image)
    {
        var id = GetString(modelElement, "id") ?? "";
        var cost = TryGetObject(modelElement, "cost");
        var limit = TryGetObject(modelElement, "limit");

        return new AiModelDto
        {
            Id = id,
            Name = GetString(modelElement, "name") ?? id,
            Description = GetString(modelElement, "description"),
            Image = image,
            Costs = new AiModelCostsDto
            {
                Input = GetDecimal(cost, "input"),
                Output = GetDecimal(cost, "output"),
                Reason = GetNullableDecimal(cost, "reasoning"),
                Cache = GetNullableDecimal(cost, "cache_read") ?? GetNullableDecimal(cost, "cache_write")
            },
            Limits = new AiModelLimitsDto
            {
                Context = GetInt(limit, "context"),
                Input = GetNullableInt(limit, "input"),
                Output = GetNullableInt(limit, "output")
            }
        };
    }

    public static IReadOnlyList<AiModelDto> MapProviderModels(JsonDocument catalog, string modelsDevProviderKey, string? image)
    {
        if (!catalog.RootElement.TryGetProperty(modelsDevProviderKey, out var provider) ||
            !provider.TryGetProperty("models", out var models) ||
            models.ValueKind != JsonValueKind.Object)
            return Array.Empty<AiModelDto>();

        return models.EnumerateObject()
            .Select(p => Map(p.Value, image))
            .OrderBy(m => m.Name)
            .ToList();
    }

    private static JsonElement? TryGetObject(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static decimal GetDecimal(JsonElement? element, string propertyName) =>
        GetNullableDecimal(element, propertyName) ?? 0m;

    private static decimal? GetNullableDecimal(JsonElement? element, string propertyName)
    {
        if (element is not { } value ||
            !value.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.Number)
            return null;

        return property.TryGetDecimal(out var result) ? result : null;
    }

    private static int GetInt(JsonElement? element, string propertyName) =>
        GetNullableInt(element, propertyName) ?? 0;

    private static int? GetNullableInt(JsonElement? element, string propertyName)
    {
        if (element is not { } value ||
            !value.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.Number)
            return null;

        return property.TryGetInt32(out var result) ? result : null;
    }
}
