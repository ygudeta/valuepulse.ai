
using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Search
{
    public class ContentSection
    {
        [JsonPropertyName("heading")]
        public string Heading { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;

        [JsonPropertyName("citationIndices")]
        public List<int> CitationIndices { get; set; } = new();
    }

}
