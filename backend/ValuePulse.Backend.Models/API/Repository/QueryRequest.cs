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

        /// <summary>Composable engine key: run on that engine (Iceberg REST catalog) instead of the source (compute pushdown).</summary>
        [JsonPropertyName("engine")]
        public string? Engine { get; set; }
    }
    // --- Concrete Implementations ---


    // You would continue this pattern for RepositoryDashboard, RepositoryAPI, etc.
}
