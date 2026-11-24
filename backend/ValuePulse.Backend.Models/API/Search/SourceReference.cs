using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Search
{
    public class SourceReference
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;

        [JsonPropertyName("snippet")]
        public string Snippet { get; set; } = string.Empty;

        /// <summary>how old the page is, as the search engine reports it (e.g. "2 hours ago", "November 19, 2026")</summary>
        [JsonPropertyName("age")]
        public string? Age { get; set; }
    }
}
