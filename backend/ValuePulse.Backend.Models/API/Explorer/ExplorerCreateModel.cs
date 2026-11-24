using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Explorer
{
    /// <summary>
    /// Defines the payload for creating a new exploration.
    /// Corresponds to 'Explorer.Create["payload"]'.
    /// </summary>
    public class ExplorerCreateModel
        {
            [JsonPropertyName("name")]
            public string Name { get; set; }

            [JsonPropertyName("note")]
            public string? Note { get; set; }

            [JsonPropertyName("pinned")]
            public bool? Pinned { get; set; }

            [JsonPropertyName("input")]
            public string Input { get; set; }

            [JsonPropertyName("source")]
            public ExplorerSourceModel Source { get; set; }

            /// <summary>Composable engine key; null or empty = compute pushdown.</summary>
            [JsonPropertyName("engine")]
            public string? Engine { get; set; }
        }
}

