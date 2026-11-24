using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a scope containing multiple permissions.
    /// Corresponds to a single item in the 'TypeEnums.ScopedPermissions' array.
    /// </summary>
    public class RoleScope
    {
        [JsonProperty("key")]
        public object? Key { get; set; } // Scalar can be string or number

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("permissions")]
        public List<RolePermission> Permissions { get; set; }
    }
}
