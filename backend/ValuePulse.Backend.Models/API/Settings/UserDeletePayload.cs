using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for deleting one or more Users.
    /// Corresponds to the 'payload' of 'Users.Delete'.
    /// </summary>
    public class UserDeletePayload
        {
            [JsonProperty("users")]
            public List<string> Users { get; set; } // List of User IDs
        }
    

}