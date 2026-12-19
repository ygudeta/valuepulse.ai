using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Explorer
{
    public class QueryRequestModel
    {
        [JsonPropertyName("input")]
        public string Input { get; set; }
        [JsonPropertyName("limit")]
        public int Limit { get; set; } = 0;
        [JsonPropertyName("skip")]
        public int Skip { get; set; } = 0;
        [JsonPropertyName("dialect")]
        public string Dialect { get; set; }

        /// <summary>set by the repository that runs the query (for the audit log; not part of the API)</summary>
        [System.Text.Json.Serialization.JsonIgnore] public long? AuditConnectionId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public long? AuditCompanyId { get; set; }

        /// <summary>Run inside a read-only transaction where the engine supports it (set by the server, never from the API).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool ReadOnlyTransaction { get; set; }

        /// <summary>A run by the platform itself (profiling and quality jobs), not for a person: the masking check doesn't apply (server-set).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool SystemRun { get; set; }

        public string ProductId { get; set; }
        public string DatabaseId { get; set; }
        public string SchemaName { get; set; }
        public string TableName { get; set; }
        public string TableId { get; set; }
        public string UserPrompt { get; set; } // Optional prompt if query came from AI

        public string UserId { get; set; }
        public string SessionId { get; set; }
        public string ClientIp { get; set; }
    }

}
