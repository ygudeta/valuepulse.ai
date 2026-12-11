using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Models.API.BI
{
    public class Measure
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("expression")]
        public string Expression { get; set; }

        [JsonPropertyName("flag")]
        public string Flag { get; set; }

        [JsonPropertyName("type")]
        public string DataType { get; set; }
        [JsonPropertyName("label")]
        public string Label { get; set; }
        [JsonPropertyName("description")]
        public string Description { get; set; }
        [JsonPropertyName("synonym")]
        public List<string> Synonym { get; set; } = new();
    }

     
}
