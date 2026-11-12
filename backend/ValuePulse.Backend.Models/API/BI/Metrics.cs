using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class Metrics
    {
        [JsonPropertyName("x")]
        public List<SemanticView>? X { get; set; }
        [JsonPropertyName("y")]
        public List<SemanticView>? Y { get; set; }
        [JsonPropertyName("single")]
        public List<SemanticView>? Single { get; set; }
    }
}
