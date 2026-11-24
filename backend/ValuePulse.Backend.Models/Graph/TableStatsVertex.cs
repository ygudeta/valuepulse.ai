using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.Models.Graph
{ 
    public class TableStatsVertex : ArangoVertex
    {
        public string TableName { get; set; }
        public string? SchemaName { get; set; }
        public long? TableSizeInBytes { get; set; }
        public long? EstimatedRowCount { get; set; }
        public long? LiveRowCount { get; set; }
        public long? DeadRowCount { get; set; }
        public DateTime? LastActivityTimestamp { get; set; }
        public string? LastActivityDescription { get; set; }
    }

}
