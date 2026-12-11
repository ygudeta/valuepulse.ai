using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the structure of a single scope object in the JSON.
    /// This will be used to return enum values for security
    /// </summary>
    public class ScopeDetails
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("permissions")]
        // Represents the list of keyed permissions (permission name paired with its label)
        public Dictionary<string, string> Permissions { get; set; }
    }
}
