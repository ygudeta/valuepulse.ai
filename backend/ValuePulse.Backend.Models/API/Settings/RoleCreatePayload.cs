using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the payload for creating or updating a Role.
    /// Corresponds to the 'payload' of 'Roles.Create' and 'Roles.Update'.
    /// </summary>
    public class RoleCreatePayload
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }

        [JsonProperty("scopes")]
        public Dictionary<string, List<string>> Scopes { get; set; }
    }

}
