using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Minimal payload for syncing layout: widget identity + grid only (no full board).
    /// </summary>
    public class WidgetLayoutPatch
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("grid")]
        public GridPosition Grid { get; set; }

        /// <summary>Page (tab) the widget is on; null leaves it unchanged.</summary>
        [JsonPropertyName("page")]
        public string? Page { get; set; }
    }
}
