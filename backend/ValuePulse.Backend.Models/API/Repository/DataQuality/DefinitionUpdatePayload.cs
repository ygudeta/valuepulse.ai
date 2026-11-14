using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    public class DefinitionUpdatePayload
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } // This will be the ColumnVertex ID, e.g., "Column/12345"

        [JsonPropertyName("note")]
        public string Note { get; set; }

        [JsonPropertyName("classification")]
        public ClassificationUpdatePayload? Classification { get; set; }

        [JsonPropertyName("rules")]
        /// <summary>Null when not sent: the column's rules are then left exactly as they are.</summary>
        public List<RuleUpdatePayload>? Rules { get; set; }

        
        [JsonPropertyName("tags")]
        /// <summary>Null when not sent: tags are left as they are.</summary>
        public List<string>? Tags { get; set; }

        /// <summary>Value meanings a person confirmed or edited. Null when not sent. Each listed value becomes certified.</summary>
        [JsonPropertyName("values")]
        public List<ValueMeaningUpdate>? Values { get; set; }
    }

    public class ValueMeaningUpdate
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("meaning")]
        public string? Meaning { get; set; }
    }


}
