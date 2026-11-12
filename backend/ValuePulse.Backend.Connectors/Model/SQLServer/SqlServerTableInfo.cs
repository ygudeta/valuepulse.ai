using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SQLServer
{
    [Keyless]
    [Table("TABLES", Schema = "INFORMATION_SCHEMA")]
    public class SqlServerTableInfo
    {
        public string TABLE_CATALOG { get; set; }
        public string TABLE_SCHEMA { get; set; }
        public string TABLE_NAME { get; set; }
        public string TABLE_TYPE { get; set; }
    }

    [Keyless]
    [Table("COLUMNS", Schema = "INFORMATION_SCHEMA")]
    public class SqlServerColumnInfo
    {
        public string TABLE_SCHEMA { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public int ORDINAL_POSITION { get; set; }
        public string DATA_TYPE { get; set; }
        public string IS_NULLABLE { get; set; }
        public int? CHARACTER_MAXIMUM_LENGTH { get; set; }
    }

    [Keyless]
    [Table("TABLE_CONSTRAINTS", Schema = "INFORMATION_SCHEMA")]
    public class SqlServerTableConstraintInfo
    {
        public string CONSTRAINT_NAME { get; set; }
        public string CONSTRAINT_TYPE { get; set; }
        public string TABLE_NAME { get; set; }
        public string TABLE_SCHEMA { get; set; }
    }

    [Keyless]
    [Table("KEY_COLUMN_USAGE", Schema = "INFORMATION_SCHEMA")]
    public class SqlServerKeyColumnUsageInfo
    {
        public string CONSTRAINT_NAME { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public string TABLE_SCHEMA { get; set; }
    }

}
