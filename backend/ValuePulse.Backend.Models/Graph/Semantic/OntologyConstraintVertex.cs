using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph.Semantic
{
    public class OntologyConstraintVertex : ArangoVertex
    {
        public string ProductId { get; set; }
        public string TargetClassIri { get; set; }
        public string PropertyIri { get; set; }
        public int? MinCount { get; set; }
        public int? MaxCount { get; set; }
        public string DatatypeIri { get; set; }
        public string Severity { get; set; }
        public string Source { get; set; }
        public string SourceRuleId { get; set; }
        public string ConstraintType { get; set; }
        public string Pattern { get; set; }
        public double? MinInclusive { get; set; }
        public double? MaxInclusive { get; set; }
    }
}
