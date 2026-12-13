using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// Payload for the PUT /repository/{id} endpoint.
    /// </summary>
    public class RepositoryUpdatePayload
    {
        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("definitions")]
        public List<DefinitionUpdatePayload> Definitions { get; set; }
    }


}
