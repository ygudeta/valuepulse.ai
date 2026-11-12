using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the details of a parameter within a platform's resource configuration.
    /// Matches the structure of the objects under "resource" properties like "host", "port", etc.
    /// </summary>
    //public class ResourceParameter
    //{
    //    [JsonProperty("key")]
    //    public string Key { get; set; }

    //    [JsonProperty("label")]
    //    public string Label { get; set; }

    //    [JsonProperty("required")]
    //    // Use bool? or default = false if 'required' might be missing in the JSON
    //    public bool Required { get; set; } = false;

    //    [JsonProperty("fallback")]
    //    // Use int? as 'fallback' is optional
    //    public int? Fallback { get; set; }
    //}

    public class ResourceParameter
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("required")]
        public bool Required { get; set; }

        [JsonProperty("fallback")]
        public object Fallback { get; set; }
    }


}
