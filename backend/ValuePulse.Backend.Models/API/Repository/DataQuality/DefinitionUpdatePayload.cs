using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    public class DefinitionUpdatePayload
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } // This will be the ColumnVertex ID, e.g., "Column/12345"

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("classification")]
        public ClassificationUpdatePayload? Classification { get; set; }

        /// <summary>Null when not sent: the marker is left as it is.</summary>
        [JsonPropertyName("personalData")]
        public bool? PersonalData { get; set; }

        [JsonPropertyName("rules")]
        /// <summary>Null when not sent: the column's rules are then left exactly as they are.</summary>
        public List<RuleUpdatePayload>? Rules { get; set; }

        
        [JsonPropertyName("tags")]
        /// <summary>Null when not sent: tags are left as they are.</summary>
        public List<string>? Tags { get; set; }

        /// <summary>Value meanings a person confirmed or edited. Null when not sent. Each listed value becomes certified.</summary>
        [JsonPropertyName("values")]
        public List<ValueMeaningUpdate>? Values { get; set; }

        /// <summary>Label and rule a person confirmed or edited. Null when not sent.</summary>
        [JsonPropertyName("facts")]
        public FactsUpdate? Facts { get; set; }
    }

    public class FactsUpdate
    {
        [JsonPropertyName("label")]
        public string? Label { get; set; }

        [JsonPropertyName("rule")]
        public string? Rule { get; set; }
    }

    public class ValueMeaningUpdate
    {
        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("meaning")]
        public string? Meaning { get; set; }
    }


}
