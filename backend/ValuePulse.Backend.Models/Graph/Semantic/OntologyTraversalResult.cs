using System.Collections.Generic;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class OntologyTraversalResult
    {
        public string ConceptId { get; set; }
        public string Label { get; set; }
        public string Iri { get; set; }
        public List<string> TableIds { get; set; } = new();
        public List<string> Path { get; set; } = new();
        public int Distance { get; set; }
    }
}
