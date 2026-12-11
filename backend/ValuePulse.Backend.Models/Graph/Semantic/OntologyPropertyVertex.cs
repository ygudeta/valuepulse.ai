using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public enum PropertyKind
    {
        ObjectProperty,
        DatatypeProperty
    }

    public class OntologyPropertyVertex : ArangoVertex
    {
        public string Iri { get; set; }
        public string ProductId { get; set; }
        public PropertyKind Kind { get; set; }
        public string Label { get; set; }
        public string Verb { get; set; }
        public string Description { get; set; }
        public string DomainIri { get; set; }
        public string RangeIri { get; set; }
        public string XsdRange { get; set; }
        public string InverseIri { get; set; }
        public string Cardinality { get; set; }
    }
}
