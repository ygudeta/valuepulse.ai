using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeView
    {
        public string ViewCatalog { get; set; }
        public string ViewSchema { get; set; }
        public string ViewName { get; set; }
        public string ViewDefinition { get; set; }
        public DateTime Created { get; set; }
        public DateTime LastAltered { get; set; }
    }

}
