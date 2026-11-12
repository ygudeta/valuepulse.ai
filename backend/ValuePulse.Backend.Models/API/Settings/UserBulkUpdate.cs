using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the data structure for performing a bulk update on multiple Users.
    /// </summary>
    public class UserBulkUpdate
    {
        /// <summary>
        /// Gets or sets the list of User IDs (as strings) to be updated.
        /// Matches the 'users: Array(String(User.id))' structure.
        /// </summary>
        [JsonProperty("users")]
        public List<string> Users { get; set; }

        /// <summary>
        /// Gets or sets the status to apply to the specified users.
        /// Matches the 'status: String(Flags.status)' structure.
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets the ID of the assigned role to apply to the specified users (as a string).
        /// Matches String(Role.id).
        /// </summary>
        [JsonProperty("role")]
        public string Role { get; set; }
        // Alternatively, if you prefer Guid type for IDs: public Guid? RoleId { get; set; }


        /// <summary>
        /// Gets or sets the ID of the department to apply to the specified users (as a string).
        /// Matches Department.id.
        /// </summary>
        [JsonProperty("department")]
        public string Department { get; set; }
        // Alternatively, if you prefer Guid type for IDs: public Guid? DepartmentId { get; set; }
    }



}
