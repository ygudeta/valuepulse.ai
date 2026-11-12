using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for creating or updating a Role via a POST request.
    /// </summary>
    public class RolePost
    {
        /// <summary>
        /// Gets or sets the name of the role.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the status of the role (e.g., from Flags.status).
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets the description or note about the role.
        /// </summary>
        [JsonProperty("note")]
        public string Note { get; set; }

        /// <summary>
        /// Gets or sets the scopes and their associated permission keys.
        /// This maps to an object where keys are scope names (string) and values
        /// are arrays of permission keys (List&lt;string&gt;).
        /// </summary>
        [JsonProperty("scopes")]
        public Dictionary<string, List<string>> Scopes { get; set; }
    }



}
