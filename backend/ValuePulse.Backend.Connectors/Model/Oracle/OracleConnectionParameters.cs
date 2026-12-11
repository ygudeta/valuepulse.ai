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
            if (string.IsNullOrEmpty(Host) || string.IsNullOrEmpty(ServiceName))
            {
                throw new InvalidOperationException("Host and ServiceName must be provided.");
            }

            // the builder quotes values, so a ';' in a user-entered field (service name, password, …) can't add keywords
            // or point Data Source elsewhere (connection string injection)
            var sb = new System.Data.Common.DbConnectionStringBuilder();

            // Build the connection string using the Oracle Easy Connect format
            string connectDescriptor = $"{Host}:{Port}/{ServiceName}";

            sb["User Id"] = Username ?? "";
            sb["Password"] = Password ?? "";
            sb["Data Source"] = connectDescriptor; // The Data Source here is used to provide the database/ServiceName
            // Pool resilience for cross-cloud / cloud DBs (Azure app <-> AWS Oracle) where NAT/firewall
            // idle timeouts silently kill pooled connections -> ORA-12570/ORA-03113 on reuse.
            sb["Validate Connection"] = "true";
            sb["Connection Lifetime"] = "300";
            sb["Max Pool Size"] = "200";

            return sb.ConnectionString;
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
