using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Base
{
    /// <summary>
    /// Represents a metadata structure with a cache flag and a list of related identifiers.
    /// </summary>
    public class MetaWithRelated
    {
        [JsonProperty("cache")]
        public bool Cache { get; set; }

        [JsonProperty("related")]
        public List<string> Related { get; set; }
        // Or public string[] Related { get; set; } depending on preference
    }
}
