using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for creating or updating a User via a POST request.
    /// </summary>
    public class UserPost
    {
        /// <summary>
        /// Gets or sets the name of the user.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the email address of the user.
        /// </summary>
        [JsonProperty("email")]
        public string Email { get; set; }

        /// <summary>
        /// Gets or sets the profile picture as a Base64 encoded string, or null.
        /// </summary>
        [JsonProperty("image")]
        public string? Image { get; set; } // Use string? if you want explicit nullability, otherwise string is nullable by default

        /// <summary>
        /// Gets or sets the status of the user (e.g., from Flags.status).
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets the ID of the assigned role for the user (as a string).
        /// Matches String(Role.id).
        /// </summary>
        [JsonProperty("role")]
        public string Role { get; set; }
        // Alternatively, if you prefer Guid type for IDs: public Guid? RoleId { get; set; }

        /// <summary>
        /// Gets or sets the ID of the user's department (as a string).
        /// Matches Department.id.
        /// </summary>
        [JsonProperty("department")]
        public string? Department { get; set; }

        [JsonProperty("company")]
        public long? Company { get; set; }

        
        // Alternatively, if you prefer Guid type for IDs: public Guid? DepartmentId { get; set; }
    } 
}
