using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents a Resource object based on the provided JSON structure.
    /// </summary>
    public class Resource
    {
        /// <summary>
        /// Gets or sets the unique identifier of the resource (assuming UUID is represented as a string).
        /// </summary>
        [JsonProperty("id")]
        public string Id { get; set; }
        // Alternatively, if you prefer Guid type: public Guid Id { get; set; }

        /// <summary>
        /// Gets or sets the name of the resource.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the parent connection for this resource.
        /// Maps to an object matching the Connection.Light structure.
        /// </summary>
        [JsonProperty("connection")]
        public ConnectionLight Connection { get; set; }

        /// <summary>
        /// Gets or sets the list of repository items associated with this resource.
        /// Maps to an array of objects matching the RepositoryItem structure.
        /// </summary>
        [JsonProperty("repository")]
        public List<RepositoryItem> Repository { get; set; }
    }
}
