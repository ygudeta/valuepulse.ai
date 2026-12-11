using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{




    public class Common
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("note")]
        public string? Description { get; set; }
    }
}


