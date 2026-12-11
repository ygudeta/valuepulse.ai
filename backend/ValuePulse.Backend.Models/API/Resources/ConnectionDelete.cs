using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents the data structure for deleting one or more Connections.
    /// </summary>
    public class ConnectionDelete
    {
        /// <summary>
        /// Gets or sets the list of Connection IDs (as strings) to be deleted.
        /// Matches the 'connections: Array(String(Connection.id))' structure.
        /// </summary>
        [JsonProperty("connections")]
        public List<string> Connections { get; set; }
    }
}
