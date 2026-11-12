using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents the payload for deleting one or more Connections.
    /// Corresponds to the 'payload' of 'Connections.Delete'.
    /// </summary>
    public class ConnectionDeletePayload
    {
        [JsonProperty("connections")]
        public List<long> Connections { get; set; }
    }
}
