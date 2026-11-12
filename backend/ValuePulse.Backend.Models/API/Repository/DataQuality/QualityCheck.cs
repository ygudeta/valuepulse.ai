using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Represents a data quality check on a specific definition (e.g., a column),
    /// augmenting the base Definition with rule results.
    /// </summary>
    public class QualityCheck : Definition
    {
        [JsonPropertyName("rules")]
        public List<QualityRuleCheck> Rules { get; set; } = new();

        [JsonPropertyName("score")]
        public double Score { get; set; } // Score out of 5

        [JsonPropertyName("findings")]
        public List<Finding> Findings { get; set; } = new();
    }


}
