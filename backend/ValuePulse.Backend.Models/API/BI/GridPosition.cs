using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    // Supporting classes for WidgetCommon
    public class GridPosition
        {
            [JsonPropertyName("w")]
            public int W { get; set; }
            [JsonPropertyName("h")]
            public int H { get; set; }
            [JsonPropertyName("x")]
            public int X { get; set; }
            [JsonPropertyName("y")]
            public int Y { get; set; }
        }
    }
