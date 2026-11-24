using Newtonsoft.Json;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a full, detailed Role object.
    /// Corresponds to the 'TypeSettings.RoleFull' type in types_02.d.ts.
    /// </summary>
    public class RoleFull
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("created")]
        public DateTime Created { get; set; }

        [JsonProperty("owner")]
        public UserLight Owner { get; set; }

        [JsonProperty("scopes")]
        public List<RoleScope> Scopes { get; set; }

        [JsonProperty("members")]
        public List<UserLight> Members { get; set; }

        [JsonProperty("counts")]
        public RoleCounts? Counts { get; set; }

        /// <summary>Whether members reach raw data (tables, connections, raw queries, jobs) or only data products and boards.</summary>
        [JsonProperty("access")]
        public ValuePulse.Backend.Models.API.Governance.RoleAccessDto? Access { get; set; }

        [JsonProperty("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();

        [JsonProperty("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();
    }
}
