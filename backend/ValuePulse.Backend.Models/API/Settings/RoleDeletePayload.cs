using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for deleting one or more Roles.
    /// Corresponds to the 'payload' of 'Roles.Delete'.
    /// </summary>
    public class RoleDeletePayload
    {
        [JsonProperty("roles")]
        public List<string> Roles { get; set; }
    }
}
