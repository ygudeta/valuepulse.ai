using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.Base
{
    public abstract class ArangoEdge
    {
        //[JsonProperty(PropertyName = "_key")]
        [JsonPropertyName("_key")]        
        public string Key { get; set; }

        [JsonPropertyName("_id")]
        public string Id { get; set; }

        [JsonPropertyName("_rev")]
        public string Rev { get; set; }

        [JsonPropertyName("_from")]
        public string From { get; set; }

        [JsonPropertyName("_to")]
        public string To { get; set; }

        [JsonPropertyName("changeType")]
        public string ChangeType { get; set; }


        [JsonPropertyName("lastUpdatedAt")]
        public DateTime LastUpdatedAt { get; set; }

        [JsonPropertyName("lastSeenAt")]
        public DateTime LastSeenAt { get; set; }
    }

}
