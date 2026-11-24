using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for deleting one or more Roles.
    /// </summary>
    public class RoleDelete
    {
        /// <summary>
        /// Gets or sets the list of Role IDs (as strings) to be deleted.
        /// Matches the 'roles: Array(String(Role.id))' structure.
        /// </summary>
        [JsonProperty("roles")]
        public List<string> Roles { get; set; }
    }
}
