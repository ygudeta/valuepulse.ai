using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository.DataQuality
{
    /// <summary>
    /// A minimal representation of a repository asset for linking within a profile.
    /// </summary>
    public class RepositoryInfo : DataCommon
    {
        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("type")]
        public RepositoryType? Type { get; set; }

        [JsonPropertyName("path")]
        public string? Path { get; set; }
    }


}
