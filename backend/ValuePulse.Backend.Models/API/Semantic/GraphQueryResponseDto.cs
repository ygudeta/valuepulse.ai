using System.Text.Json.Serialization;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class GraphQueryResponseDto
    {
        [JsonPropertyName("nodes")]
        public List<OntologyItemNode> Nodes { get; set; } = new();

        [JsonPropertyName("edges")]
        public List<OntologyEdge> Edges { get; set; } = new();

        [JsonPropertyName("conceptPath")]
        public List<ConceptPathNode> ConceptPath { get; set; } = new();

        [JsonPropertyName("resolvedConcepts")]
        public List<string> ResolvedConcepts { get; set; } = new();

        [JsonPropertyName("sql")]
        public string Sql { get; set; }

        [JsonPropertyName("results")]
        public List<Dictionary<string, object>> Results { get; set; } = new();

        [JsonPropertyName("scopedViews")]
        public List<ScopedViewSummary> ScopedViews { get; set; } = new();

        [JsonPropertyName("reasoning")]
        public string Reasoning { get; set; }
    }

    public class ConceptPathNode
    {
        [JsonPropertyName("conceptId")]
        public string ConceptId { get; set; }

        [JsonPropertyName("label")]
        public string Label { get; set; }

        [JsonPropertyName("depth")]
        public int Depth { get; set; }

        [JsonPropertyName("viaEdge")]
        public string ViaEdge { get; set; }
    }

    public class ScopedViewSummary
    {
        [JsonPropertyName("tableId")]
        public string TableId { get; set; }

        [JsonPropertyName("tableName")]
        public string TableName { get; set; }

        [JsonPropertyName("measureCount")]
        public int MeasureCount { get; set; }

        [JsonPropertyName("dimensionCount")]
        public int DimensionCount { get; set; }

        [JsonPropertyName("relationshipCount")]
        public int RelationshipCount { get; set; }
    }
}
