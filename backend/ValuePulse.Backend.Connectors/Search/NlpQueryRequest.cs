using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Search
{

    public class NlpQueryRequest
    {
        [JsonPropertyName("tenant_id")]
        public string TenantId { get; set; }

        [JsonPropertyName("query")]
        public string Query { get; set; }
    }
 
}
