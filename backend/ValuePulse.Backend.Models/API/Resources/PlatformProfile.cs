using Newtonsoft.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Repository;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents a platform's profile information.
    /// Corresponds to 'TypeEnums.PlatformProfile' in types_02.d.ts.
    /// </summary> 
    public class PlatformProfile
    {
        [JsonPropertyName("key")]
        public string Key { get; set; } = string.Empty;

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("image")]
        public string? Image { get; set; }
    }

}
