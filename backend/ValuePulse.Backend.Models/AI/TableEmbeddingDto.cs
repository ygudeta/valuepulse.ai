using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;

namespace ValuePulse.Backend.Models.AI
{
    public class TableEmbeddingDto
    {
        public TableEmbeddingDto()
        {
            ColumnVertices = new List<ColumnVertex>();
            ColumnsWithProfiles = new List<ColumnWithProfileDto>();
        }

        public TableVertex TableVertex { get; set; }
        // will be removed later on cleanup
        public List<ColumnVertex> ColumnVertices { get; set; }
        public TableStatsVertex TableStatsVertex { get; set; }

        public List<ColumnWithProfileDto> ColumnsWithProfiles { get; set; }
    }
}
