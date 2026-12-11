using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeForeignKey
    {
        public string ConstraintCatalog { get; set; }
        public string ConstraintSchema { get; set; }
        public string ConstraintName { get; set; }
        public string UniqueConstraintCatalog { get; set; }
        public string UniqueConstraintSchema { get; set; }
        public string UniqueConstraintName { get; set; }
        public string MatchOption { get; set; } // Example: 'SIMPLE'
        public string UpdateRule { get; set; }  // Example: 'CASCADE'
        public string DeleteRule { get; set; }  // Example: 'CASCADE'
    }

}
