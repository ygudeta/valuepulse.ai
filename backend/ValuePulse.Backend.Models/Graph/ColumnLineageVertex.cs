using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.Models.Graph
{
    public class ColumnLineageVertex : ArangoVertex
    {
        public ColumnLineageResponse ColumnLineageResponse { get; set; }
    }
}
