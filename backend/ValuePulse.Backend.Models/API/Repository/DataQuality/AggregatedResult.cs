using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Aggregated results of all rules within a profile.
    /// </summary>
    public class AggregatedResult
    {
        [JsonPropertyName("passed")]
        public int? Passed { get; set; }

        [JsonPropertyName("failed")]
        public int? Failed { get; set; }

        [JsonPropertyName("warning")]
        public int? Warning { get; set; }

        [JsonPropertyName("suspicious")]
        public int? Suspicious { get; set; }
    }


}
