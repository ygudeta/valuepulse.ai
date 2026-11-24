using Newtonsoft.Json;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a full, detailed User object.
    /// Corresponds to 'TypeSettings.UserFull' in types_02.d.ts.
    /// </summary>
    public class UserFull : UserLight
    {
        [JsonProperty("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();

        [JsonProperty("created")]
        public DateTime Created { get; set; }

        /// <summary>Only on /users/me: every platform permission the person holds now ("scope:permission"), role + added.</summary>
        [JsonProperty("effective")]
        public List<string>? Effective { get; set; }

        [JsonProperty("owner")]
        public UserLight Owner { get; set; }

        [JsonProperty("counts")]
        public UserCounts? Counts { get; set; }
    }
}
