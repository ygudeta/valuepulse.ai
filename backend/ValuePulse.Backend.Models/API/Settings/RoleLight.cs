using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a simplified version of the Role object based on a minimal JSON structure.
    /// </summary>
    public class RoleLight
    {
        /// <summary>
        /// Gets or sets the unique identifier of the role (assuming UUID is represented as a string).
        /// </summary>
        [JsonProperty("id")]
        public string Id { get; set; }

        /// <summary>
        /// Gets or sets the name of the role.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }
    }
     
}
