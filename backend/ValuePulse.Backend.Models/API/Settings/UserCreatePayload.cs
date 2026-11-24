using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for creating or updating a User.
    /// Corresponds to 'Users.Create' and 'Users.Update' payloads.
    /// </summary>
    public class UserCreatePayload
        {
            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("email")]
            public string Email { get; set; }

            [JsonProperty("status")]
            public string Status { get; set; }

            [JsonProperty("role")]
            public string Role { get; set; } // Role ID

            [JsonProperty("department")]
            public string Department { get; set; } // Department ID

            [JsonProperty("image")]
            public string? Image { get; set; } // Base64 string or null
        }
    

}