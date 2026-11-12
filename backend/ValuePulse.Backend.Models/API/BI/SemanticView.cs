using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Axis / slot semantic reference for chart metrics (x, y, single). Optional fields are omitted when null.
    /// </summary>
    public class SemanticView
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("type")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Type { get; set; }

        [JsonPropertyName("flag")]
        public string Flag { get; set; }

        [JsonPropertyName("expression")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Expression { get; set; }

        [JsonPropertyName("description")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Description { get; set; }

        /// <summary>Human-facing title; serialized as "display" for widget JSON contract.</summary>
        [JsonPropertyName("display")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Display { get; set; }

        /// <summary>Comma-separated or single string, matching UI samples.</summary>
        [JsonPropertyName("synonym")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Synonym { get; set; }

        [JsonPropertyName("sqlAlias")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string SqlAlias { get; set; }

        [JsonPropertyName("format")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Format { get; set; }
    }
}
