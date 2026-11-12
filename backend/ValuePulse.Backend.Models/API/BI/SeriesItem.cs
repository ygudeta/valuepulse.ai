using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class SeriesItem
        {
            [JsonPropertyName("id")]
            public object Id { get; set; } // Corresponds to TypeApp.Scalar (string | number)

            [JsonPropertyName("name")]
            public string Name { get; set; }

            [JsonPropertyName("color")]
            public string Color { get; set; }

            /// <summary>Picked by the owner (kept when the board's palette changes).</summary>
            [JsonPropertyName("custom")]
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public bool? Custom { get; set; }
        }
    }
