using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents the data structure for performing a bulk update on multiple Connections.
    /// </summary>
    public class ConnectionBulkUpdate
    {
        /// <summary>
        /// Gets or sets the list of Connection IDs (as strings) to be updated.
        /// Matches the 'connections: Array(String(Connection.id))' structure.
        /// </summary>
        [JsonProperty("connections")]
        public List<string> Connections { get; set; }

        /// <summary>
        /// Gets or sets the status to apply to the specified connections.
        /// Matches the 'status: String(Flags.status)' structure.
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }
    }
}
