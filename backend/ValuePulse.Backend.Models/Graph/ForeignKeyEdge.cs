using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class ForeignKeyEdge : ArangoEdge
    {
        public string Constraint { get; set; }
        public List<string> Columns { get; set; }
        public List<string> ReferencedColumns { get; set; }
    }

}
