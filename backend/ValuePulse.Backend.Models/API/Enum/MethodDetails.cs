using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace ValuePulse.Backend.Models.API.Enum
{ 

    /// <summary>
    /// Represents the details of a single method, including its label and parameters.
    /// Corresponds to the 'method: Object({...})' part of the schema.
    /// </summary>
    public class MethodDetails
    {
        [JsonProperty("label")]
        public string? Label { get; set; }

        [JsonProperty("credentials")]
        // Represents the list of keyed parameters (parameter name mapped to its details)
        public Dictionary<string, ParameterDetails>? Credentials { get; set; }
    }

    /// <summary>
    /// Represents the root object of the JSON, which is a dictionary
    /// where keys are method names and values are MethodDetails objects.
    /// </summary>
    // You don't need a separate class for the root if it's just a dictionary.
    // You would deserialize directly into Dictionary<string, MethodDetails>
}
