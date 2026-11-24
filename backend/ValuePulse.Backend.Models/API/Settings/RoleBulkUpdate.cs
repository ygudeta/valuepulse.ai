using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for performing a bulk update on multiple Roles.
    /// </summary>
    public class RoleBulkUpdate
    {
        /// <summary>
        /// Gets or sets the list of Role IDs (as strings) to be updated.
        /// Matches the 'roles: Array(String(Role.id))' structure.
        /// </summary>
        [JsonProperty("roles")]
        public List<string> Roles { get; set; }

        /// <summary>
        /// Gets or sets the status to apply to the specified roles.
        /// Matches the 'status: String(Flags.status)' structure.
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }
    }
}
