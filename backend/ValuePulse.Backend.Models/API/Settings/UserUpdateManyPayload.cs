using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for bulk-updating Users.
    /// Corresponds to the 'Users.UpdateMany' payload.
    /// </summary>
    public class UserUpdateManyPayload
        {
            [JsonProperty("users")]
            public List<string> Users { get; set; } // List of User IDs

            [JsonProperty("status")]
            public string? Status { get; set; }

            [JsonProperty("role")]
            public string? Role { get; set; } // Role ID

            [JsonProperty("department")]
            public string? Department { get; set; } // Department ID
        }
    
}