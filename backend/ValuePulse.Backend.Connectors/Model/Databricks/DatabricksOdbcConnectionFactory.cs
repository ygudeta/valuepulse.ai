using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.Databricks
{
    public class DatabricksOdbcConnectionFactory
    {
        // Method to create ODBC connection for Databricks
        public static OdbcConnection CreateConnection(string host, string httpPath, string token)
        {
            // Build connection string
            var connectionString = BuildConnectionString(host, httpPath, token);

            // Create and return new ODBC connection
            return new OdbcConnection(connectionString);
        }

        // Helper method to build the connection string
        private static string BuildConnectionString(string host, string httpPath, string token)
        {
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(httpPath) || string.IsNullOrEmpty(token))
            {
                throw new ArgumentException("Host, HTTP Path, and Token are required to build the connection string.");
            }

            return $"Driver={{Simba Spark ODBC Driver}};" +
                   $"Host={host};" +
                   $"Port=443;" +
                   $"HTTPPath={httpPath};" +
                   $"UID=token;" +
                   $"PWD={token};" +
                   $"SSL=1;" +
                   $"ThriftTransport=2;" +
                   $"AuthMech=3;";
        }
    }
}
