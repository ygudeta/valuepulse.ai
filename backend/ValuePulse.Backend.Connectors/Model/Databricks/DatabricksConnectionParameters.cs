using System;
using System.Text;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.Databricks
{
    public class DatabricksConnectionParameters
    {
        public string Host { get; set; }
        public int Port { get; set; } = 443; // Default Databricks port
        public string PersonalAccessToken { get; set; }
        public string HttpPath { get; set; }
        public string DefaultDatabase { get; set; }
        public string Driver { get; set; } = "Simba Spark ODBC Driver"; // Default driver name

         
        /// <summary>
        /// Builds the Databricks ODBC connection string.
        /// </summary>
        /// <returns>The ODBC connection string.</returns>
        public string BuildConnectionString()
        {
            if (string.IsNullOrWhiteSpace(Host))
                throw new InvalidOperationException("Host must be provided.");

            if (string.IsNullOrWhiteSpace(PersonalAccessToken))
                throw new InvalidOperationException("PersonalAccessToken must be provided.");

            if (string.IsNullOrWhiteSpace(HttpPath))
                throw new InvalidOperationException("HttpPath must be provided.");

            var sb = new StringBuilder();

            sb.Append($"Driver={{{Driver}}};");
            sb.Append($"Host={Host};");
            sb.Append($"Port={Port};");
            sb.Append($"HTTPPath={HttpPath};");
            sb.Append("AuthMech=3;"); // 3 = Token authentication
            sb.Append("UID=token;");  // UID must literally be 'token'
            sb.Append($"PWD={PersonalAccessToken};");
            sb.Append("SSL=1;");

            if (!string.IsNullOrWhiteSpace(DefaultDatabase))
            {
                sb.Append($"Database={DefaultDatabase};");
            }

            return sb.ToString();
        }
    }
}
