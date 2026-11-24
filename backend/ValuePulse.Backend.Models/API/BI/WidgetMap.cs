using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class WidgetMap : WidgetCommon
    {
        [JsonPropertyName("option")]
        public ViewMap Option { get; set; }

        [JsonPropertyName("view")]
        public object View { get; set; }
    }
}
