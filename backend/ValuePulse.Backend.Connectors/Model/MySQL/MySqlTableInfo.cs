using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.MySQL
{
    [Keyless]
    [Table("TABLES", Schema = "information_schema")]
    public class MySqlTableInfo
    {
        public string TABLE_SCHEMA { get; set; }
        public string TABLE_NAME { get; set; }
        public string TABLE_TYPE { get; set; }
    }

    [Keyless]
    [Table("COLUMNS", Schema = "information_schema")]
    public class MySqlColumnInfo
    {
        public string TABLE_SCHEMA { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public string DATA_TYPE { get; set; }
        public string IS_NULLABLE { get; set; }
        public int? ORDINAL_POSITION { get; set; }
        public int? CHARACTER_MAXIMUM_LENGTH { get; set; }
    }

    [Keyless]
    [Table("TABLE_CONSTRAINTS", Schema = "information_schema")]
    public class MySqlTableConstraintInfo
    {
        public string CONSTRAINT_NAME { get; set; }
        public string CONSTRAINT_TYPE { get; set; }
        public string TABLE_SCHEMA { get; set; }
        public string TABLE_NAME { get; set; }
    }

    [Keyless]
    [Table("KEY_COLUMN_USAGE", Schema = "information_schema")]
    public class MySqlKeyColumnUsageInfo
    {
        public string CONSTRAINT_NAME { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public string TABLE_SCHEMA { get; set; }
    }

}
