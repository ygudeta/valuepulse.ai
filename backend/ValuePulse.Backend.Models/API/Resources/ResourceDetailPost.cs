using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;

namespace ValuePulse.Backend.Models.API.Resources
{

    /// <summary>
    /// Represents the structure of the resource configuration for a platform.
    /// Matches the object under the "resource" key in the platform JSON.
    /// </summary>
    public class ResourceDetailPost
    {
        [JsonProperty("account")]
        public string? Account { get; set; }

        [JsonProperty("host")]
        public string? Host { get; set; }

        [JsonProperty("port")]
        public int? Port { get; set; }

        [JsonProperty("database")]
        public string? Database { get; set; }

        [JsonProperty("cluster")]
        public string? Cluster { get; set; }

        [JsonProperty("catalog")]
        public string? Catalog { get; set; }

        [JsonProperty("region")]
        public string? Region { get; set; }

        // Add other resource parameters if needed based on the full JSON data
        [JsonProperty("endpoint")]
        public string? Endpoint { get; set; }
        [JsonProperty("server")]
        public string? Server { get; set; }
        [JsonProperty("site")]
        public string? Site { get; set; }
        [JsonProperty("schema")]
        public string? Schema { get; set; }
        [JsonProperty("project")]
        public string? Project { get; set; }
        [JsonProperty("dataset")]
        public string? Dataset { get; set; }

        [JsonProperty("client_id")]
        [System.Text.Json.Serialization.JsonPropertyName("client_id")]
        public string? ClientId { get; set; }
        [JsonProperty("table")]
        public string? Table { get; set; }
        [JsonProperty("warehouse")]
        public string? Warehouse { get; set; }
        [JsonProperty("bucket")]
        public string? Bucket { get; set; }
        [JsonProperty("container")]
        public string? Container { get; set; }
        [JsonProperty("tenant")]
        public string? Tenant { get; set; }
        [JsonProperty("service")]
        public string? Service { get; set; }
        [JsonProperty("keyspace")]
        public string? Keyspace { get; set; }
        [JsonProperty("points")]
        public string? Points { get; set; }
        [JsonProperty("apiurl")]
        public string? ApiUrl { get; set; }
        [JsonProperty("workspace")]
        public string? Workspace { get; set; }

        /// <summary>Storage connections: folder inside the bucket/container.</summary>
        [JsonProperty("prefix")]
        public string? Prefix { get; set; }
        [JsonProperty("url")]
        public string? Url { get; set; } // For Salesforce Callback URL
        [JsonProperty("source")]
        public string? Source { get; set; } // For MongoDB Source

        [JsonProperty("role")]
        public string? Role { get; set; } // for snowflake
    }
}
