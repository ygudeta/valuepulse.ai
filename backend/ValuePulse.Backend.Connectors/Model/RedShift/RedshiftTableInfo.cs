using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.RedShift
{
    [Keyless]
    [Table("tables", Schema = "information_schema")]
    public class RedshiftTableInfo
    {
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string table_type { get; set; }
    }

    [Keyless]
    [Table("columns", Schema = "information_schema")]
    public class RedshiftColumnInfo
    {
        public string table_schema { get; set; }
        public string table_name { get; set; }
        public string column_name { get; set; }
        public string data_type { get; set; }
        public int ordinal_position { get; set; }
        public string is_nullable { get; set; }
    }

    [Keyless]
    [Table("table_constraints", Schema = "information_schema")]
    public class RedshiftTableConstraintInfo
    {
        public string constraint_name { get; set; }
        public string constraint_type { get; set; }
        public string table_name { get; set; }
        public string table_schema { get; set; }
    }

    [Keyless]
    [Table("key_column_usage", Schema = "information_schema")]
    public class RedshiftKeyColumnUsageInfo
    {
        public string constraint_name { get; set; }
        public string table_name { get; set; }
        public string column_name { get; set; }
        public string table_schema { get; set; }
    }

}
