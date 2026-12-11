using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Extends a QualityRule with execution results for a specific check.
    /// </summary>
    public class QualityRuleCheck : QualityRule
    { 
        [JsonPropertyName("chart")]
        public ChartComponent? Chart { get; set; }
    }
     

    public class ChartComponent
    {
        [JsonPropertyName("title")]
        public string Title { get; set; }
        [JsonPropertyName("option")]
        public Dictionary<string, object> Option { get; set; } = new();
    }

}
