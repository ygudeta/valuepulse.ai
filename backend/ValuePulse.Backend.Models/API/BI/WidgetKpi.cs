using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    public class WidgetKpi : WidgetCommon
    {
        [JsonPropertyName("option")]
        public KpiOption Option { get; set; }

        public class KpiOption
        {
            [JsonPropertyName("value")]
            public object Value { get; set; } // TypeApp.Scalar

            [JsonPropertyName("trend")]
            public string? Trend { get; set; } // "up" or "down"

            [JsonPropertyName("sign")]
            public string? Sign { get; set; } // "positive" or "negative"

            [JsonPropertyName("color")]
            public string? Color { get; set; }

            [JsonPropertyName("symbol")]
            public string? Symbol { get; set; }

            /// <summary>"percent" (0-1 value), "percent100", "currency" or "number".</summary>
            [JsonPropertyName("format")]
            public string? Format { get; set; }

            /// <summary>Recent movement: { current, previous, days, betterWhen, asOf } (last N days vs the N before).</summary>
            [JsonPropertyName("compare")]
            public object? Compare { get; set; }
        }
    }
 

    public class WidgetHtml : WidgetCommon
    {
        // Constructor to ensure the type is set correctly upon creation
        public WidgetHtml()
        {
            Type = "html";
        }

        [JsonPropertyName("option")]
        public HtmlOption Option { get; set; }

        public class HtmlOption
        {
            // TypeApp.HTMLMarkup is typically a string
            [JsonPropertyName("value")]
            public string Value { get; set; }
        }
    }

    public class WidgetImage : WidgetCommon
    {
        public WidgetImage()
        {
            Type = "image";
        }

        [JsonPropertyName("option")]
        public ImageOption Option { get; set; }

        public class ImageOption
        {
            [JsonPropertyName("value")]
            public string Value { get; set; }
        }
    }
}
