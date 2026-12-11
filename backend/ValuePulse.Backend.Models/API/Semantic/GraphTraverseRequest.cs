using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class GraphTraverseRequest
    {
        [JsonPropertyName("conceptId")]
        public string ConceptId { get; set; }

        [JsonPropertyName("instanceKey")]
        public string InstanceKey { get; set; }

        [JsonPropertyName("limit")]
        public int Limit { get; set; } = 10;
    }
}
