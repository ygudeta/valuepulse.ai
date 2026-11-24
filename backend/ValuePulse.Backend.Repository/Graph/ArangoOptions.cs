using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Repository.Graph
{
   public class ArangoOptions
    {
        public string serverUrl { get; set; }
        public string dbName { get; set; }
        public string username { get; set; }
        public string password { get; set; }
    } 
}
