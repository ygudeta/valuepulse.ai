using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.BI
{
    /// <summary>
    /// Payload for generating or upserting a board.
    /// Route: POST /bi/generate
    /// </summary>
    public class BoardUpsertGenerateRequest : BoardCreateRequest
    {
        /// <summary>
        /// ID of "board", if the operation is "update".
        /// </summary>
        [JsonPropertyName("id")]
        public string? Id { get; set; }
    }
}