using Newtonsoft.Json;
using ValuePulse.Backend.Models.API.Governance;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a light version of a User object.
    /// Corresponds to 'TypeSettings.UserLight' in types_02.d.ts.
    /// </summary>
    public class UserLight
    {
        [JsonProperty("id")]
        public string? Id { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("image")]
        public string? Image { get; set; }

        [JsonProperty("email")]
        public string? Email { get; set; }

        [JsonProperty("isBO")]
        public bool IsBO { get; set; }

        [JsonProperty("role")]
        public RoleLight? Role { get; set; } // RoleLight is a subset of RoleFull

        [JsonProperty("company")]
        public CompanyLight? Company { get; set; }

        [JsonProperty("department")]
        public Department? Department { get; set; }

        [JsonProperty("permissions")]
        public List<GovernancePermissionItemDto> Permissions { get; set; } = new();
    }
    
}