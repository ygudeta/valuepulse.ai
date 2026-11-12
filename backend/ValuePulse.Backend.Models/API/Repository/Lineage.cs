using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Repository
{
    /// <summary>
    /// Represents the C# equivalent of TypeData.Lineage.
    /// It holds the base repository item and its upstream sources and downstream targets.
    /// </summary>
    public class Lineage
    {
        [JsonPropertyName("base")]
        public RepositoryBase Base { get; set; }

        [JsonPropertyName("sources")]
        public List<RepositoryBase> Sources { get; set; } = new();

        [JsonPropertyName("targets")]
        public List<RepositoryBase> Targets { get; set; } = new();
    }

   

}
