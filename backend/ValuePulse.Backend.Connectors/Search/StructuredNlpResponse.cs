using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Connectors.Search
{ 

    /// <summary>
    /// Represents the structured output from the NLP parsing service.
    /// </summary>
    public record StructuredNlpResponse
    {
        [JsonPropertyName("intent")]
        public string Intent { get; init; } = string.Empty;

        [JsonPropertyName("target_asset")]
        public string TargetAsset { get; init; } = string.Empty;

        [JsonPropertyName("target_filters")]
        public List<ConditionFilter> TargetFilters { get; init; } = new();

        [JsonPropertyName("related_conditions")]
        public List<RelatedCondition> RelatedConditions { get; init; } = new();

        [JsonPropertyName("raw_entities")]
        public List<Entity> RawEntities { get; init; } = new();
    }

    public record Entity
    {
        [JsonPropertyName("text")]
        public string Text { get; init; } = string.Empty;

        [JsonPropertyName("label")]
        public string Label { get; init; } = string.Empty;

        // The value can be a string, number, etc. JsonElement is a safe way to handle this.
        [JsonPropertyName("value")]
        public JsonElement Value { get; init; }
    }

    public record ConditionFilter
    {
        [JsonPropertyName("field")]
        public string Field { get; init; } = string.Empty;

        [JsonPropertyName("operator")]
        public string Operator { get; init; } = string.Empty;

        // The value can be a string or a list of strings, etc.
        [JsonPropertyName("value")]
        public JsonElement Value { get; init; }
    }

    public record RelatedCondition
    {
        [JsonPropertyName("entity_type")]
        public string EntityType { get; init; } = string.Empty;

        [JsonPropertyName("filters")]
        public List<ConditionFilter> Filters { get; init; } = new();
    }
}
