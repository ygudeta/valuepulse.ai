using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.DTO
{
    public class SchemaWithTablesDto
    {
        public SchemaWithTablesDto()
        {
            TableDTOs = new List<TableWithColumnsDto>();
        }
        public SchemaVertex Schema { get; set; }
        public List<TableWithColumnsDto> TableDTOs { get; set; }
        public List<TableVertex> Tables { get; set; }
    }

}
