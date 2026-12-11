using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.Base
{
    public abstract class ArangoVertex
    {
        [JsonPropertyName("_key")]
        public string Key { get; set; }

        [JsonPropertyName("_id")]
        public string Id { get; set; }

        //[JsonProperty(PropertyName = "_rev")]
        [JsonPropertyName("_rev")]
        public string Rev { get; set; }

        [JsonPropertyName("createdDate")]
        public DateTime CreatedDate { get; set; }

        [JsonPropertyName("lastUpdatedAt")]
        public DateTime LastUpdatedAt { get; set; }

        [JsonPropertyName("lastSeenAt")]
        public DateTime LastSeenAt { get; set; }

        [JsonPropertyName("summary")]
        public string Summary { get; set; }
    }
}
