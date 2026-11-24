using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class HasLineageEdge : ArangoEdge
    {
        public string Relation => "has_lineage";
    }
}
