using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Enum
{
    /// <summary>
    /// Represents the details of a single authentication method, including its label and credentials parameters.
    /// Matches the objects under the top-level auth method keys (e.g., "userpass", "sso").
    /// </summary>
    public class AuthMethodDetails
    {
        [JsonProperty("method")]
        public string Method { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        /// <summary>
        /// Gets or sets the dictionary of credentials parameters for this authentication method.
        /// Keys are parameter names (string), values are AuthParameterDetails objects.
        /// </summary>
        [JsonProperty("credentials")]
        public Dictionary<string, AuthParameterDetails> Credentials { get; set; }
    }

    

}
