using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents the JSON payload for the POST /repository/{id}/query endpoint.
    /// </summary>
    public class QueryRequest
    {
        [JsonPropertyName("input")]
        public string Input { get; set; } = string.Empty;

        [JsonPropertyName("limit")]
        public int? Limit { get; set; }
    }
    // --- Concrete Implementations ---


    // You would continue this pattern for RepositoryDashboard, RepositoryAPI, etc.
}
