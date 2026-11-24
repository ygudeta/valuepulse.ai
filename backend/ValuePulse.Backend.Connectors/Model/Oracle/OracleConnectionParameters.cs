using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.Oracle
{ 
    public class OracleConnectionParameters
    {
        public string Host { get; set; }
        public int Port { get; set; } = 1521; // Default Oracle port
        public string ServiceName { get; set; } // Or SID (ServiceName is often used in modern Oracle DB configurations)
        public string Username { get; set; }
        public string Password { get; set; }
        public string Database { get; set; } // This represents the Oracle database
        //public string OdbcDriver { get; set; } = "Oracle in OraClient11g_home1"; // ODBC Driver Name (adjust based on your system setup)

        /// <summary>
        /// Builds the Oracle ODBC connection string.
        /// </summary>
        /// <returns>The Oracle ODBC connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new System.Text.StringBuilder();

            if (string.IsNullOrEmpty(Host) || string.IsNullOrEmpty(ServiceName))
            {
                throw new InvalidOperationException("Host and ServiceName must be provided.");
            }

            // Build the connection string using the Oracle Easy Connect format
            string connectDescriptor = $"{Host}:{Port}/{ServiceName}";
            sb.Append($"User Id={Username};");
            sb.Append($"Password={Password};");
            sb.Append($"Data Source={connectDescriptor};"); // The Data Source here is used to provide the database/ServiceName
            // Pool resilience for cross-cloud / cloud DBs (Azure app <-> AWS Oracle) where NAT/firewall
            // idle timeouts silently kill pooled connections -> ORA-12570/ORA-03113 on reuse.
            sb.Append("Validate Connection=true;");
            sb.Append("Connection Lifetime=300;");
            sb.Append("Max Pool Size=200;");
          

            return sb.ToString();
        }

        /// <summary>
        /// Creates a new ODBC connection using the generated connection string.
        /// </summary>
        /// <returns>An OdbcConnection object.</returns>
        public OdbcConnection CreateConnection()
        {
            var connectionString = BuildConnectionString();
            return new OdbcConnection(connectionString);
        }
    } 
}
