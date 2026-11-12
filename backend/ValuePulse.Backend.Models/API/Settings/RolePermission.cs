using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents a single permission within a scope.
    /// Corresponds to the inner object in 'TypeEnums.ScopedPermissions'.
    /// </summary>
    public class RolePermission
        {
            [JsonProperty("key")]
            public object Key { get; set; } // Scalar can be string or number

            [JsonProperty("label")]
            public string Label { get; set; }

            [JsonProperty("list", NullValueHandling = NullValueHandling.Ignore)]
            public bool? List { get; set; }
        }
    
}
