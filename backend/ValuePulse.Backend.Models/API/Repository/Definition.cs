using System.Data;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Repository.DataQuality;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents TypeData.Definition
    /// </summary>
    public class Definition : DataCommon
    { 

        [JsonPropertyName("type")]
        public ColumnType Type { get; set; }

        [JsonPropertyName("tags")]
        public List<string>? Tags { get; set; }

        [JsonPropertyName("classification")]
       // public string? Classification { get; set; }
        public Classification? Classification { get; set; }

        /// <summary>A person marked this column as personal data.</summary>
        [JsonPropertyName("personalData")]
        public bool? PersonalData { get; set; }

        // Rules and Masking can be added here as complex types if needed
        // public List<QualityRule>? Rules { get; set; }
        // public object? Masking { get; set; }

        /// <summary>Who set the classification and description (person or AI), and any AI suggestion held back.</summary>
        [JsonPropertyName("stewardship")]
        public ValuePulse.Backend.Models.Graph.ColumnStewardship? Stewardship { get; set; }

        [JsonPropertyName("ordinal")]
        public int? Ordinal { get; set; }

        /// <summary>Value dictionary of a categorical column: stored values, row counts, meanings (AI draft or certified).</summary>
        [JsonPropertyName("values")]
        public List<ValuePulse.Backend.Models.Graph.ColumnValueEntry>? Values { get; set; }

        /// <summary>Structured description: short label and rule of use (AI draft or confirmed by a person).</summary>
        [JsonPropertyName("facts")]
        public ValuePulse.Backend.Models.Graph.ColumnFacts? Facts { get; set; }

        [JsonPropertyName("rules")]
        public List<QualityRule> Rules { get; set; } = new List<QualityRule>();


        /// <summary>
        /// Captures any additional fields for UI states, etc.
        /// (Corresponds to [key: string]: any)
        /// </summary>
        [JsonExtensionData]
        public Dictionary<string, object>? AdditionalData { get; set; }
    }
}
