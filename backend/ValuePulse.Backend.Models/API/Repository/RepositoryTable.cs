using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    public class RepositoryTable : RepositoryBase
    {
        public RepositoryTable() { Type = RepositoryType.Table; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("color")]
        public string? Color { get; set; }

        [JsonPropertyName("friendlyName")]
        public string? FriendlyName { get; set; }
    }
}
