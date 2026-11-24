using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the details of a single section in the permissions configuration.
    /// Matches the objects under the top-level keys (e.g., "products", "efficiency").
    /// </summary>
    //public class SectionDetails
    //{
    //    [JsonProperty("key")]
    //    public string Key { get; set; }

    //    [JsonProperty("label")]
    //    public string Label { get; set; }

    //    /// <summary>
    //    /// Gets or sets the permissions associated with this section.
    //    /// Maps to an object containing permission key-value pairs.
    //    /// </summary>
    //    [JsonProperty("permissions")]
    //    public SectionPermissions Permissions { get; set; }
    //}

    public class SectionDetails
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("permissions")]
        public List<PermissionDetails> Permissions { get; set; }
    }

    public class PermissionDetails
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }
    }



}
