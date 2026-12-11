using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Payload for deleting boards.
    /// Route: DELETE /bi
    /// </summary>
    public class BoardDeleteRequest
    {
        [JsonPropertyName("boards")]
        public List<string> Boards { get; set; } = new();
    }
}