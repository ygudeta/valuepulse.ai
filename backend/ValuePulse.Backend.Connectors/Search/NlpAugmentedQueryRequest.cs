using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Connectors.Search
{
    public class NlpAugmentedQueryRequest
    {
        [JsonPropertyName("tenant_id")]
        public string TenantId { get; set; }

        [JsonPropertyName("query")]
        public string Query { get; set; }

        [JsonPropertyName("candidate_tables")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? CandidateTableNames { get; set; }

        // You could also add candidate column names in the future
        // [JsonPropertyName("candidate_columns")]
        // public List<string>? CandidateColumnNames { get; set; }
    }

}
