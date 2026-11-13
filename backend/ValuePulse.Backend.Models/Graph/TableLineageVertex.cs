using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.Models.Graph
{
    public class TableLineageVertex : ArangoVertex
    {
        public TableLineageResponse TableLineageResponse { get; set; }
        public string Catalog { get; set; }
        public string Schema { get; set; }
        public string Table { get; set; }
        /// <summary>Hash of the stable lineage content (tables, columns, jobs/pipelines): unchanged lineage is not rewritten.</summary>
        public string ContentHash { get; set; }
        /// <summary>Last time the lineage was checked against the source system.</summary>
        public DateTime? RefreshedAt { get; set; }
        /// <summary>Last time the lineage content actually changed.</summary>
        public DateTime? ChangedAt { get; set; }
    }
}
