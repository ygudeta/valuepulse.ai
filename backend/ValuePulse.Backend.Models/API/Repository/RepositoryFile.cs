using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    public class RepositoryFile : RepositoryBase
    {
        public RepositoryFile() { Type = RepositoryType.File; }

        // Additional properties specific to File
        // public FlagsFiles Flag { get; set; } // You would create this enum

        [JsonPropertyName("size")]
        public string? Size { get; set; }

        [JsonPropertyName("created")]
        public DateTime? Created { get; set; }

        [JsonPropertyName("modified")]
        public DateTime? Modified { get; set; }
    }
}
