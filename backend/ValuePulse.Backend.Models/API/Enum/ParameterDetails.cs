using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the details of a single parameter within a method's credentials.
    /// Corresponds to the 'parameter: Object({...})' part of the schema.
    /// </summary>
    public class ParameterDetails
    {
        [JsonProperty("label")]
        public string? Label { get; set; }

        [JsonProperty("required")]
        public bool? Required { get; set; }

        [JsonProperty("defer")]
        public bool? Defer { get; set; }
    }

    /// <summary>
    /// Represents the root object of the JSON, which is a dictionary
    /// where keys are method names and values are MethodDetails objects.
    /// </summary>
    // You don't need a separate class for the root if it's just a dictionary.
    // You would deserialize directly into Dictionary<string, MethodDetails>
}
