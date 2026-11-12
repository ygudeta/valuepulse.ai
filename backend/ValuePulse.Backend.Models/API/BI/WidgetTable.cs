using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class WidgetTable : WidgetCommon
    {
        [JsonPropertyName("option")]
        public ViewTable Option { get; set; }

        [JsonPropertyName("view")]
        public object View { get; set; }
    }
}
