using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasTableEdge : ArangoEdge 
    {
        public string Relation => "has_table";
    }

}
