using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Interface
{
    public interface IDatabaseConnectionParameters
    {
        string Host { get; set; }
        int Port { get; set; }
        string Database { get; set; }
        string Username { get; set; }
        string Password { get; set; }

        string BuildConnectionString();
    }
}
