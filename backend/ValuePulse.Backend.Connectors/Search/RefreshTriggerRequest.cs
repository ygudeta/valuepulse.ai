using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Connectors.Search
{ 

    public class RefreshTriggerRequest
    {
        [JsonPropertyName("tenant_id")]
        public string TenantId { get; set; }

        // This property is optional, so we can omit it if it's null
        [JsonPropertyName("database_id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DatabaseId { get; set; }
    }
}
