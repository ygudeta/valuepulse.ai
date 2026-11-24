using System.Collections.Generic;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class OntologyConceptVertex : ArangoVertex
    {
        public string Iri { get; set; }
        public string ProductId { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string Type { get; set; }
        public string Color { get; set; }
        public string Symbol { get; set; }
        public List<string> SubClassOfIris { get; set; } = new();
        public List<string> MappedTableIds { get; set; } = new();
        public List<string> Synonyms { get; set; } = new();
        public List<string> Keywords { get; set; } = new();
    }
}
