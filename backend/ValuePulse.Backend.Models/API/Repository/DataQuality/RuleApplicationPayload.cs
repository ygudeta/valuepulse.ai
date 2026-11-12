using System.Text.Json.Serialization;

public class RuleApplicationPayload
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } // The ID/type of the rule, e.g., "accuracy", "completeness"

        [JsonPropertyName("conditions")]
        public List<ConditionValuePayload> Conditions { get; set; }
    }
