using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    // Specific Widget Implementations
    public class WidgetChart : WidgetCommon
    {
        [JsonPropertyName("option")]
        public EChartsInitOpts Option { get; set; }

        [JsonPropertyName("view")]
        public object View { get; set; }
    }
}
