using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{

 
    /// <summary>
    /// Represents a detailed User object based on the provided JSON structure.
    /// </summary>
    public class User
    {
        /// <summary>
        /// Gets or sets the unique identifier of the user (assuming UUID is represented as a string).
        /// </summary>
        [JsonProperty("id")]
        public string Id { get; set; }
        // Alternatively, if you prefer Guid type: public Guid Id { get; set; }


        /// <summary>
        /// Gets or sets the name of the user.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the URL or path to the user's profile picture.
        /// </summary>
        [JsonProperty("image")]
        public string Image { get; set; }

        /// <summary>
        /// Gets or sets the email address of the user.
        /// </summary>
        [JsonProperty("email")]
        public string Email { get; set; }

        /// <summary>
        /// Gets or sets the date this user was created.
        /// Matches Date - mapping to C# DateTime.
        /// </summary>
        [JsonProperty("created")]
        public DateTime Created { get; set; }

        /// <summary>
        /// Gets or sets the status of the user (e.g., from Flags.status).
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets the assigned role for the user.
        /// Maps to an object matching the Role.Light structure.
        /// </summary>
        [JsonProperty("role")]
        public RoleLight Role { get; set; }

        /// <summary>
        /// Gets or sets the company to which this user belonged.
        /// Maps to an object matching the Company.Light structure.
        /// </summary>
        [JsonProperty("company")]
        public CompanyLight Company { get; set; }

        /// <summary>
        /// Gets or sets the department the user belongs to.
        /// Maps to an object matching the Department structure.
        /// </summary>
        [JsonProperty("department")]
        public Domain Department { get; set; }

        /// <summary>
        /// Gets or sets the creator of this user.
        /// Maps to an object matching the User.Light structure.
        /// </summary>
        [JsonProperty("owner")]
        public UserLight Owner { get; set; }

        /// <summary>
        /// Gets or sets the counts summary for this user.
        /// Matches the nested counts object - using the UserCounts class.
        /// </summary>
        [JsonProperty("counts")]
        public UserCounts Counts { get; set; }
    }

   

}
