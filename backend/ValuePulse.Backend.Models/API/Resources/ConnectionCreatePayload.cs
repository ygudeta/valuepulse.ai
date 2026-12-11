using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Newtonsoft.Json;
using System.Collections.Generic;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the authentication object within the connection creation payload.
    /// </summary>
    public class ConnectionCreatePayloadAuth
    {
        [JsonProperty("method")]
        public string Method { get; set; }

        [JsonProperty("credentials")]
        public Credentials Credentials { get; set; }
    }

    /// <summary>
    /// Represents the payload for creating or updating a Connection.
    /// Corresponds to 'Connections.Create' and 'Connections.Update' payloads.
    /// </summary>
    public class ConnectionCreatePayload
    {
        /// <summary>Optional connection id for test/edit flows (e.g. POST /connections/test). Omit or 0 for new connections.</summary>
        [JsonProperty("id")]
        public long? Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }

        [JsonProperty("platform")]
        public string Platform { get; set; } // Platform key

        [JsonProperty("resource")]
        //public Dictionary<string, object> Resource { get; set; }
        public ResourceDetailPost Resource { get; set; }
        

        [JsonProperty("auth")]
        public ConnectionCreatePayloadAuth Auth { get; set; }

        [ValidateNever]
        [JsonProperty("schedule")]
        public Schedule Schedule { get; set; }

        /// <summary>Every schedule of the connection (wins over the single legacy schedule when sent)</summary>
        [ValidateNever]
        [JsonProperty("schedules")]
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
    }
}
 