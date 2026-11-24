using System.Text.Json.Serialization;

public class ConditionValuePayload
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } // ID of the condition, e.g., "minScore"

        [JsonPropertyName("value")]
        public object Value { get; set; } // The value for the condition
    } 
