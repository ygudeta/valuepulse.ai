using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{
    public class DatabaseVertex : ArangoVertex
    {
        public string ConnectionId { get; set; }
        public string Name { get; set; }
        public string Type { get; set; } 
        public string Host { get; set; } 
    } 
}
