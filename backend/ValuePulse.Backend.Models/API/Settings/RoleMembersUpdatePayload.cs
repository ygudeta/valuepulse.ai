using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for updating the members of a Role.
    /// Corresponds to the 'payload' of 'Roles.MembersUpdate'.
    /// </summary>
    public class RoleMembersUpdatePayload
    {
        [JsonProperty("users")]
        public List<string> Users { get; set; }
    }
}
