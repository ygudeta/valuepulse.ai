using Newtonsoft.Json;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a light version of a Connection object.
    /// Corresponds to 'TypeSettings.ConnectionLight' in types_02.d.ts.
    /// </summary>
    public class ConnectionLight
    {
        [JsonProperty("id")]
        public long Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("platform")]
        public PlatformProfile Platform { get; set; }

        /// <summary>What the connection covers (not secret): the Databricks catalog, Snowflake database or BigQuery project.</summary>
        [JsonProperty("scope", NullValueHandling = NullValueHandling.Ignore)]
        public string? Scope { get; set; }

        [JsonProperty("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();
    }
} 