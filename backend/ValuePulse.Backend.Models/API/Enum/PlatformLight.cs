using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents a light version of the Platform object.
    /// (Assuming this structure based on 'Platform.Light' description - likely ID and Label/Key)
    /// </summary>
    public class PlatformLight
    {
        [JsonProperty("key")]
        public string Key { get; set; } // Using 'key' based on the previous Platform class structure

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("image")]
        public string Image { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }
         
    }
}
