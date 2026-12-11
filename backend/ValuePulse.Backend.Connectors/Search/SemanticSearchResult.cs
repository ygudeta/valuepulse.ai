using ValuePulse.Backend.Models.AI;

namespace ValuePulse.Backend.Connectors.Search
{


    /// <summary>
    /// Represents a single table candidate retrieved from a semantic search.
    /// </summary>
    public class SemanticSearchResult
    {
        public TableEmbeddingDto Table { get; set; }
        public float Score { get; set; }
        public string Id { get; set; }
    }

}
