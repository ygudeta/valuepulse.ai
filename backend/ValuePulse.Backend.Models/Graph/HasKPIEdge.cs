using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasKPIEdge : ArangoEdge
    {
        public string Relation => "has_kpi";
    }

}
