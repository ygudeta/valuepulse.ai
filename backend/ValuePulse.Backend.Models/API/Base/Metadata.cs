using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Base
{
    public class Metadata
    {
        [JsonProperty("total")]
        public int Total { get; set; }

        [JsonProperty("limit")]
        public int Limit { get; set; }

        [JsonProperty("skip")]
        public int Skip { get; set; }

        [JsonProperty("search")]
        public string Search { get; set; }

        [JsonProperty("model")]
        public string Model { get; set; }

        [JsonProperty("sort")]
        public string Sort { get; set; }

        [JsonProperty("order")]
        public string Order { get; set; }
    }
}
