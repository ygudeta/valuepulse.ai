using Newtonsoft.Json;

namespace ValuePulse.Backend.Models.API.Resources
{
    /// <summary>
    /// Represents the payload for deleting one or more Boards.
    /// </summary>
    public class BoardDeletePayload
    {
        [JsonProperty("boards")]
        public List<string> Boards { get; set; }
    }
}
