using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class KPIVertex : ArangoVertex
    {
        [JsonPropertyName("tableId")]
        public string TableId { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; }

        [JsonPropertyName("description")]
        public string Description { get; set; }

        [JsonPropertyName("sql")]
        public string Sql { get; set; }

        [JsonPropertyName("expression")]
        public string Expression { get; set; }

        [JsonPropertyName("usedColumns")]
        public List<string> UsedColumns { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        [JsonPropertyName("createdAt")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [JsonPropertyName("generatedBy")]
        public string? GeneratedBy { get; set; } = "KpiGeneratorAgent";

        [JsonPropertyName("isTested")]
        public bool IsTested { get; set; }

        [JsonPropertyName("queryTested")]
        public bool QueryTested { get; set; }

        [JsonPropertyName("lastTestedAt")]
        public DateTime? LastTestedAt { get; set; }

        [JsonPropertyName("isValid")]
        public bool IsValid { get; set; }

        [JsonPropertyName("validationErrors")]
        public List<string> ValidationErrors { get; set; } = new();

        [JsonPropertyName("score")]
        public double Score { get; set; }

        [JsonPropertyName("scoreReasons")]
        public List<string> ScoreReasons { get; set; } = new();

        [JsonPropertyName("normalizedSql")]
        public string NormalizedSql { get; set; }

        [JsonPropertyName("dialect")]
        public string Dialect { get; set; } = "postgres";
    }



}
