using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.Oracle
{
    [Keyless]
    [Table("ALL_TABLES")]
    public class OracleTableInfo
    {
        public string OWNER { get; set; }          // Schema
        public string TABLE_NAME { get; set; }
        public string TABLESPACE_NAME { get; set; }
        public string TEMPORARY { get; set; }
    }

    [Keyless]
    [Table("ALL_TAB_COLUMNS")]
    public class OracleColumnInfo
    {
        public string OWNER { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public int COLUMN_ID { get; set; }
        public string DATA_TYPE { get; set; }
        public string NULLABLE { get; set; }
        public int? DATA_LENGTH { get; set; }
    }

    [Keyless]
    [Table("ALL_CONSTRAINTS")]
    public class OracleTableConstraintInfo
    {
        public string OWNER { get; set; }
        public string CONSTRAINT_NAME { get; set; }
        public string CONSTRAINT_TYPE { get; set; }  // 'P' for PK, 'R' for FK, etc.
        public string TABLE_NAME { get; set; }
    }

    [Keyless]
    [Table("ALL_CONS_COLUMNS")]
    public class OracleKeyColumnUsageInfo
    {
        public string OWNER { get; set; }
        public string CONSTRAINT_NAME { get; set; }
        public string TABLE_NAME { get; set; }
        public string COLUMN_NAME { get; set; }
        public int POSITION { get; set; }
    }

}
