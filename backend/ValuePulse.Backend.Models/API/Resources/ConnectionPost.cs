
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.API.Enum;
using JsonIgnoreAttribute = System.Text.Json.Serialization.JsonIgnoreAttribute;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents the data structure for creating or updating a Connection via a POST request.
    /// </summary>
    public class ConnectionPost
    {
        [JsonIgnore]
        public long Id { get; set; }
        /// <summary>
        /// Gets or sets the name of the connection.
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; }

        /// <summary>
        /// Gets or sets the status of the connection (e.g., from Flags.status).
        /// </summary>
        [JsonProperty("status")]
        public string Status { get; set; }

        /// <summary>
        /// Gets or sets a description about this connection.
        /// </summary>
        [JsonProperty("note")]
        public string Note { get; set; }

        /// <summary>
        /// Gets or sets the identifier (key) of the platform to which this connection is set.
        /// Matches String(Platform.key).
        /// </summary>
        [JsonProperty("platform")]
        public string Platform { get; set; }

        /// <summary>
        /// Gets or sets the platform resource parameters for this connection.
        /// Maps to an object matching the Platform.resource structure.
        /// </summary>
        //[JsonProperty("resource")]
        //public ResourceDetailPost Resource { get; set; }

        [JsonPropertyName("resource")]
        public ResourceDetailPost Resource { get; set; }



        /// <summary>
        /// Gets or sets the authentication methods and related fields.
        /// Maps to an object matching Object(Enums.Auth) - represented as a dictionary
        /// where keys are authentication method names (string) and values are details objects (AuthMethodDetails).
        /// </summary>
        //[JsonProperty("auth")]
        //public Dictionary<string, MethodDetails>? Auth { get; set; }
        [JsonPropertyName("auth")]
        public Auth Auth { get; set; }

        [JsonProperty("schedule")]
        public Schedule Schedule { get; set; }
    }

    public class Auth
    {
        [JsonPropertyName("method")]
        public string Method { get; set; }

        [JsonPropertyName("label")]
        public string? Label { get; set; }

        [JsonPropertyName("credentials")]
        public Credentials Credentials { get; set; }

        public static implicit operator Dictionary<object, object>(Auth v)
        {
            throw new NotImplementedException();
        }
    }
    public class Credentials
    {
        [ValidateNever]
        [JsonPropertyName("username")]
        public string Username { get; set; }

        [ValidateNever]
        [JsonPropertyName("password")]
        public string Password { get; set; }

        [System.Text.Json.Serialization.JsonExtensionData]
        [ValidateNever]
        public Dictionary<string, System.Text.Json.JsonElement> ExtensionData { get; set; }
    }
}
