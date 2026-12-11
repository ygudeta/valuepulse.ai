using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the counts summary for a Role.
    /// Corresponds to the 'counts' object in 'TypeSettings.RoleFull'.
    /// </summary>
    public class RoleCounts
    {
        [JsonProperty("scopes")]
        public int? Scopes { get; set; }

        [JsonProperty("permissions")]
        public int? Permissions { get; set; }

        [JsonProperty("members")]
        public int? Members { get; set; }
    }
}
