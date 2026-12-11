using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasColumnEdge : ArangoEdge 
    {
        public string Relation => "has_column";
    }

}
