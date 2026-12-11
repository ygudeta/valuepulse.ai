using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.AIModels;

public sealed class AiProviderSettingDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("required"), JsonProperty("required")]
    public bool? Required { get; set; }
}

public sealed class AiProviderDto
{
    [JsonPropertyName("id"), JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name"), JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("settings"), JsonProperty("settings")]
    public List<AiProviderSettingDto> Settings { get; set; } = new();

    [JsonPropertyName("image"), JsonProperty("image")]
    public string? Image { get; set; }

    [JsonPropertyName("description"), JsonProperty("description")]
    public string? Description { get; set; }

    [JsonPropertyName("status"), JsonProperty("status")]
    public string? Status { get; set; }
}

public sealed class AiModelCostsDto
{
    [JsonPropertyName("input"), JsonProperty("input")]
    public decimal Input { get; set; }

    [JsonPropertyName("output"), JsonProperty("output")]
    public decimal Output { get; set; }

    [JsonPropertyName("reason"), JsonProperty("reason", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? Reason { get; set; }

    [JsonPropertyName("cache"), JsonProperty("cache", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? Cache { get; set; }
}

public sealed class AiModelLimitsDto
{
    [JsonPropertyName("context"), JsonProperty("context")]
    public int Context { get; set; }

    [JsonPropertyName("input"), JsonProperty("input", NullValueHandling = NullValueHandling.Ignore)]
    public int? Input { get; set; }

    [JsonPropertyName("output"), JsonProperty("output", NullValueHandling = NullValueHandling.Ignore)]
    public int? Output { get; set; }
}

public sealed class AiModelDto
{
    [JsonPropertyName("id"), JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name"), JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("costs"), JsonProperty("costs")]
    public AiModelCostsDto Costs { get; set; } = new();

    [JsonPropertyName("limits"), JsonProperty("limits")]
    public AiModelLimitsDto Limits { get; set; } = new();

    [JsonPropertyName("image"), JsonProperty("image")]
    public string? Image { get; set; }

    [JsonPropertyName("description"), JsonProperty("description")]
    public string? Description { get; set; }
}

public sealed class AiComponentSectionDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; set; } = "";
}

public sealed class AiComponentTierDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("info"), JsonProperty("info")]
    public string Info { get; set; } = "";

    [JsonPropertyName("description"), JsonProperty("description")]
    public string Description { get; set; } = "";
}

public sealed class AiComponentDto
{
    [JsonPropertyName("id"), JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name"), JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type"), JsonProperty("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("section"), JsonProperty("section")]
    public AiComponentSectionDto Section { get; set; } = new();

    [JsonPropertyName("tier"), JsonProperty("tier")]
    public AiComponentTierDto Tier { get; set; } = new();

    [JsonPropertyName("model"), JsonProperty("model", NullValueHandling = NullValueHandling.Ignore)]
    public AiModelDto? Model { get; set; }

    [JsonPropertyName("provider"), JsonProperty("provider", NullValueHandling = NullValueHandling.Ignore)]
    public AiProviderDto? Provider { get; set; }

    [JsonPropertyName("settings"), JsonProperty("settings", NullValueHandling = NullValueHandling.Ignore)]
    public Dictionary<string, object>? Settings { get; set; }

    [JsonPropertyName("description"), JsonProperty("description")]
    public string? Description { get; set; }

    [JsonPropertyName("isFallback"), JsonProperty("isFallback")]
    public bool IsFallback { get; set; }

    /// <summary>Where the model comes from: override (this component), company (company default), routing (platform routing), default (platform default).</summary>
    [JsonPropertyName("source"), JsonProperty("source")]
    public string Source { get; set; } = "default";

    [JsonPropertyName("sourceLabel"), JsonProperty("sourceLabel")]
    public string SourceLabel { get; set; } = "";

    /// <summary>The model this component uses when nothing is overridden here (what "Reset" goes back to).</summary>
    [JsonPropertyName("inherited"), JsonProperty("inherited", NullValueHandling = NullValueHandling.Ignore)]
    public AiInheritedModelDto? Inherited { get; set; }

    /// <summary>Max output tokens set by an admin for this component (null = automatic).</summary>
    [JsonPropertyName("maxTokens"), JsonProperty("maxTokens", NullValueHandling = NullValueHandling.Ignore)]
    public int? MaxTokens { get; set; }

    [JsonPropertyName("maxTokensSource"), JsonProperty("maxTokensSource", NullValueHandling = NullValueHandling.Ignore)]
    public string? MaxTokensSource { get; set; }

    /// <summary>Real usage over the last 30 days.</summary>
    [JsonPropertyName("usage"), JsonProperty("usage")]
    public AiComponentUsageDto Usage { get; set; } = new();
}

public sealed class AiProviderSettingsPayload
{
    [JsonPropertyName("settings"), JsonProperty("settings")]
    public Dictionary<string, string?> Settings { get; set; } = new();
}

public sealed class AiComponentModelSelectionPayload
{
    [JsonPropertyName("providerId"), JsonProperty("providerId")]
    public string? ProviderId { get; set; }

    [JsonPropertyName("modelId"), JsonProperty("modelId")]
    public string? ModelId { get; set; }

    [JsonPropertyName("model"), JsonProperty("model")]
    public string? Model { get; set; }

    [JsonPropertyName("settings"), JsonProperty("settings")]
    public Dictionary<string, object>? Settings { get; set; }
}

public class AiUsageSummaryDto
{
    [JsonPropertyName("totalRequests"), JsonProperty("totalRequests")]
    public int TotalRequests { get; set; }

    [JsonPropertyName("totalTokens"), JsonProperty("totalTokens")]
    public long TotalTokens { get; set; }

    [JsonPropertyName("inputTokens"), JsonProperty("inputTokens")]
    public long InputTokens { get; set; }

    [JsonPropertyName("outputTokens"), JsonProperty("outputTokens")]
    public long OutputTokens { get; set; }

    [JsonPropertyName("estimatedTotalCost"), JsonProperty("estimatedTotalCost")]
    public decimal EstimatedTotalCost { get; set; }
}

public sealed class AiUsageGroupDto : AiUsageSummaryDto
{
    [JsonPropertyName("key"), JsonProperty("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label"), JsonProperty("label")]
    public string Label { get; set; } = "";
}

public sealed class AiInheritedModelDto
{
    [JsonPropertyName("model"), JsonProperty("model")]
    public AiModelDto? Model { get; set; }

    [JsonPropertyName("provider"), JsonProperty("provider")]
    public AiProviderDto? Provider { get; set; }

    [JsonPropertyName("sourceLabel"), JsonProperty("sourceLabel")]
    public string SourceLabel { get; set; } = "";
}

public sealed class AiComponentUsageDto
{
    [JsonPropertyName("days"), JsonProperty("days")]
    public int Days { get; set; } = 30;

    [JsonPropertyName("requests"), JsonProperty("requests")]
    public int Requests { get; set; }

    [JsonPropertyName("inputTokens"), JsonProperty("inputTokens")]
    public long InputTokens { get; set; }

    [JsonPropertyName("outputTokens"), JsonProperty("outputTokens")]
    public long OutputTokens { get; set; }

    [JsonPropertyName("cost"), JsonProperty("cost")]
    public decimal Cost { get; set; }

    [JsonPropertyName("lastUsedAt"), JsonProperty("lastUsedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? LastUsedAt { get; set; }

    /// <summary>Model that actually answered last (API id), to confirm the configuration.</summary>
    [JsonPropertyName("lastModel"), JsonProperty("lastModel", NullValueHandling = NullValueHandling.Ignore)]
    public string? LastModel { get; set; }
}
