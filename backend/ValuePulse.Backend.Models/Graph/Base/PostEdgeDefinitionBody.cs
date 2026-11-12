using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.Base
{
    public class PostEdgeDefinitionBody
    {
        public string Collection { get; set; }
        public string[] From { get; set; }
        public string[] To { get; set; }
    }

}
