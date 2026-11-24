using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(RuleConditionText), typeDiscriminator: "text")]
    [JsonDerivedType(typeof(RuleConditionNumber), typeDiscriminator: "number")]
    [JsonDerivedType(typeof(RuleConditionDate), typeDiscriminator: "date")]
    [JsonDerivedType(typeof(RuleConditionSelect), typeDiscriminator: "select")]
    [JsonDerivedType(typeof(RuleConditionRadio), typeDiscriminator: "radio")]
    [JsonDerivedType(typeof(RuleConditionCheck), typeDiscriminator: "check")]
    public abstract class RuleConditionCompound
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; } 

        [JsonPropertyName("passed")]
        public int Passed { get; set; }

        [JsonPropertyName("failed")]
        public int Failed { get; set; }

        [JsonPropertyName("warning")]
        public int Warning { get; set; }

        [JsonPropertyName("suspicious")]
        public int Suspicious { get; set; }
    }

    public class RuleConditionText : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }
    }

    public class RuleConditionNumber : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public double? Value { get; set; } // Use double to accommodate int and float

        [JsonPropertyName("min")]
        public double? Min { get; set; }

        [JsonPropertyName("max")]
        public double? Max { get; set; }
    }

    public class RuleConditionDate : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; } // Using string for DateTime to handle various formats like ISO 8601

        [JsonPropertyName("min")]
        public string? Min { get; set; }

        [JsonPropertyName("max")]
        public string? Max { get; set; }
    }

    public class Option
    {
        [JsonPropertyName("id")]
        public object Id { get; set; } // Corresponds to TypeApp.Scalar (string or number)

        [JsonPropertyName("label")]
        public string Label { get; set; }
    }

    public class RuleConditionSelect : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("options")]
        public List<Option> Options { get; set; } = new();
    }

    public class RuleConditionRadio : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("options")]
        public List<Option> Options { get; set; } = new();
    }

    public class RuleConditionCheck : RuleConditionCompound
    {
        [JsonPropertyName("value")]
        public List<string>? Value { get; set; }

        [JsonPropertyName("options")]
        public List<Option> Options { get; set; } = new();
    }


}
