using System.Text.Json.Serialization;
using IdType = System.String;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents the shared properties for common data entities,
    /// equivalent to 'TypeData.Common' in TypeScript.
    /// </summary>
    public abstract class DataCommon
    {
        [JsonPropertyName("id")]
        public IdType Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("note")]
        public string? Note { get; set; }
    }
}
