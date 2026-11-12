using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    
    public class SchemaVertex : ArangoVertex
    {
        public string Name { get; set; }
        public string DbName { get; set; }
        public string? Owner { get; set; }
    }

}
