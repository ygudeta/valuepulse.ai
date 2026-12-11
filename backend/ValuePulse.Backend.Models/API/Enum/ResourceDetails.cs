using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the structure of the resource configuration for a platform.
    /// Matches the object under the "resource" key in the platform JSON.
    /// </summary>
    public class ResourceDetails
    {
        [JsonProperty("account", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Account { get; set; }

        [JsonProperty("host", NullValueHandling = NullValueHandling.Ignore)]        
        public ResourceParameter Host { get; set; }

        [JsonProperty("port", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Port { get; set; }

        [JsonProperty("database", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Database { get; set; }

        [JsonProperty("cluster", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Cluster { get; set; }

        [JsonProperty("region", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Region { get; set; }

        // Add other resource parameters if needed based on the full JSON data
        [JsonProperty("endpoint", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Endpoint { get; set; }
        [JsonProperty("server", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Server { get; set; }
        [JsonProperty("site", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Site { get; set; }
        [JsonProperty("schema", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Schema { get; set; }
        [JsonProperty("project", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Project { get; set; }
        [JsonProperty("dataset", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Dataset { get; set; }
        [JsonProperty("table", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Table { get; set; }
        [JsonProperty("warehouse", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Warehouse { get; set; }
        [JsonProperty("bucket", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Bucket { get; set; }
        [JsonProperty("container", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Container { get; set; }
        [JsonProperty("tenant", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Tenant { get; set; }
        [JsonProperty("service", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Service { get; set; }
        [JsonProperty("keyspace", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Keyspace { get; set; }
        [JsonProperty("points", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Points { get; set; }
        [JsonProperty("apiurl", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter ApiUrl { get; set; }
        [JsonProperty("workspace", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Workspace { get; set; }
        [JsonProperty("url", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Url { get; set; } // For Salesforce Callback URL
        [JsonProperty("source", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Source { get; set; } // For MongoDB Source

        [JsonProperty("role", NullValueHandling = NullValueHandling.Ignore)]
        public ResourceParameter Role { get; set; }
    } 
}
