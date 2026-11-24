using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasStatsEdge : ArangoEdge 
    {
        public string Relation => "has_stats";
    }

}
