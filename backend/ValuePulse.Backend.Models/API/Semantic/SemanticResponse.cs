using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.Models.API.Semantic
{
    public class SemanticResponse
    {
        public List<Semantic> Dimensions { get; set; } = new();
        public List<Semantic> Measures { get; set; } = new();
        // Using the existing Relationship class from your Vertex model
        public List<SemanticRelationshipDto> Relationships { get; set; } = new();
    }
}
