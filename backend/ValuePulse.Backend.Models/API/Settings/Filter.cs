using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents filter status criteria.
    /// </summary>
    public class Filter
    {
        /// <summary>
        /// Gets or sets the status string for filtering (e.g., "active", "inactive").
        /// </summary>
        [JsonProperty("status")] 
        public string? Status { get; set; }

        /// <summary>
        /// Gets or sets the owner string for filtering.
        /// </summary>
        [JsonProperty("owner")] 
        public string? Owner { get; set; }
    }
}
