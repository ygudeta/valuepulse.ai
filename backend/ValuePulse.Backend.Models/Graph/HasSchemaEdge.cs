using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasSchemaEdge : ArangoEdge 
    {
        public string Relation => "has_schema";
    }

}
