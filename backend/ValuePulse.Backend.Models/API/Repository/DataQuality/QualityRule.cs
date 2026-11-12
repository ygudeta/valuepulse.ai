using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Represents the definition of a quality rule, corresponding to 'TypeData.QualityRule'.
    /// </summary>
    public class QualityRule
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; } // Maps to TypeEnums.Colors

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("conditions")]
        public List<RuleConditionCompound> Conditions { get; set; } = new();
    }

    public class Condition
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public object Value { get; set; }
        public string Label { get; set; }
    }

    public class Classification
    {
        public SemanticClassification Semantic { get; set; }
        public AttributeClassification Attribute { get; set; }
        /// <summary>identifier | measure | category | datetime | location | text | flag</summary>
        public string? Kind { get; set; }
        public string? Unit { get; set; }
        /// <summary>public | internal | confidential | restricted</summary>
        public string? Sensitivity { get; set; }
        public List<string>? Regulations { get; set; }
        public double? Confidence { get; set; }
        public string? Evidence { get; set; }
        /// <summary>pattern | ai | person</summary>
        public string? Method { get; set; }
        public string? StorageIssue { get; set; }
        public List<string>? AllowedValues { get; set; }
    }

    public class SemanticClassification
    {
        public string Key { get; set; }
        public string Label { get; set; }
    }

    public class AttributeClassification
    {
        public string Key { get; set; }
        public string Label { get; set; }
    }




}
 
