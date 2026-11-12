using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Settings;

namespace ValuePulse.Backend.Models.API.Resources
{

     
 
    /// <summary>
    /// Represents a detailed Connection object based on the provided JSON structure.
    /// </summary>
    public class Connection
    {
        /// <summary>
        /// Gets or sets the unique identifier of the connection (assuming UUID is represented as a string).
        /// </summary>
        [JsonProperty("id")]
        public string Id { get; set; }
        // Alternatively, if you prefer Guid type: public Guid Id { get; set; }

        /// <summary>
        /// Gets or sets the name of the connection.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the current status of the connection (e.g., from Flags.status).
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets the type of the platform (e.g., from Flags.platforms).
        /// </summary>
        [JsonProperty("type")]
        public string Type { get; set; }

        /// <summary>
        /// Gets or sets a description about this connection.
        /// </summary>
        [JsonProperty("note")]
        public string Note { get; set; }

        /// <summary>
        /// Gets or sets the date this connection was created.
        /// Matches Date - mapping to C# DateTime.
        /// </summary>
        [JsonProperty("created")]
        public DateTime Created { get; set; }

        /// <summary>
        /// Gets or sets the platform to which this connection is set.
        /// Maps to an object matching the Platform.Light structure.
        /// </summary>
        [JsonProperty("platform")]
        public PlatformLight Platform { get; set; }

        
        [JsonProperty("resource")]
        public ResourceDetailPost Resource { get; set; }

        
        [JsonProperty("auth")]
        //public Dictionary<string, MethodDetails> Auth { get; set; }
        public Auth Auth { get; set; }


        /// <summary>
        /// Gets or sets the creator of this connection.
        /// Maps to an object matching the User.Light structure.
        /// </summary>
        [JsonProperty("owner")]
        public UserLight Owner { get; set; }

        /// <summary>
        /// Gets or sets the company to which this connection belonged.
        /// Maps to an object matching the Company.Light structure.
        /// </summary>
        [JsonProperty("company")]
        public CompanyLight Company { get; set; }


        [JsonProperty("schedule")]
        public Schedule Schedule { get; set; }
    }



}
