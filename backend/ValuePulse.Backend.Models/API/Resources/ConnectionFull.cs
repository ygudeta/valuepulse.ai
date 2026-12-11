 
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Resources;

namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>
    /// Represents the detailed authentication object for a full connection.
    /// </summary>
    public class ConnectionFullAuth
    {
        [JsonPropertyName("method")]
        public string Method { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("credentials")]
        //public Dictionary<string, object> Credentials { get; set; }
        public Credentials Credentials { get; set; }
    }
    

    /// <summary>
    /// Represents a full, detailed Connection object.
    /// Corresponds to 'TypeSettings.ConnectionFull' in types_02.d.ts.
    /// </summary>
    public class ConnectionFull : ConnectionLight
    {
        [JsonPropertyName("grants")]
        public List<ResourceGrantDto> Grants { get; set; } = new();

        [JsonPropertyName("created")]
        public DateTime Created { get; set; }

        [JsonPropertyName("owner")]
        public UserLight Owner { get; set; }

        [JsonPropertyName("resource")]
        //public Dictionary<string, object> Resource { get; set; }
        public ResourceDetailPost Resource { get; set; }
        

        [JsonPropertyName("auth")]
        public ConnectionFullAuth Auth { get; set; }

        /// <summary>The metadata refresh schedule (null when unknown or not applicable)</summary>
        [JsonPropertyName("schedule")]
        public Schedule? Schedule { get; set; }

        /// <summary>Every refresh schedule (each with its own paused flag)</summary>
        [JsonPropertyName("schedules")]
        public System.Collections.Generic.List<Schedule>? Schedules { get; set; }
    }
}
 