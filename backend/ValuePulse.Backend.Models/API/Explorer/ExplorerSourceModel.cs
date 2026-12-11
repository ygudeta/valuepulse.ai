using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Explorer
{
    /// <summary>
    /// Represents the source of an exploration query.
    /// Corresponds to the 'source' object in 'TypeData.Query'.
    /// </summary>
    public class ExplorerSourceModel
    {
        [JsonPropertyName("from")]
        public string From { get; set; } // "product" | "connection" | "repository"

        [JsonPropertyName("entity")]
        public object Entity { get; set; } // ID of the corresponding source entity
    }
}
