using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class GraphQueryRequest
    {
        [JsonPropertyName("query")]
        public string Query { get; set; }
    }
}
