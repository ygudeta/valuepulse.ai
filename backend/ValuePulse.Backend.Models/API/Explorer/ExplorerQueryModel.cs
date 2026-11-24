using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Models.API.Explorer
{
    /// <summary>
    /// Represents a saved exploration query.
    /// This is the primary Data Transfer Object (DTO) for API responses.
    /// Corresponds to 'TypeData.Query'.
    /// </summary>
    public class ExplorerQueryModel
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("pinned")]
        public bool Pinned { get; set; }

        [JsonPropertyName("input")]
        public string Input { get; set; } 

        [JsonPropertyName("repository")]
        public string? Repository { get; set; }

        [JsonPropertyName("source")]
        public ExplorerSourceModel Source { get; set; }

        /// <summary>Composable engine key the query runs on; null = compute pushdown.</summary>
        [JsonPropertyName("engine")]
        public string? Engine { get; set; }

        public ExplorerSemanticData? Semantic { get; set; }

        [JsonPropertyName("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();

        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();
    }
}
