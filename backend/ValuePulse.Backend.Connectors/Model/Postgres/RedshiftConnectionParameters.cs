using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.Postgres
{
    public class RedshiftConnectionParameters : IDatabaseConnectionParameters
    {
        public string Host { get; set; }
        public int Port { get; set; } = 5439; // Default Redshift port
        public string Database { get; set; } // Maps to Database
        public string Username { get; set; } // Maps to User
        public string Password { get; set; } // Maps to Password

        // Additional Redshift/PostgreSQL specific parameters can be added here, e.g.:
        // public bool UseSsl { get; set; } // SSL is often mandatory or recommended for cloud DBs

        /// <summary>
        /// Builds a Redshift connection string (uses PostgreSQL format).
        /// </summary>
        /// <returns>The constructed connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Host)) sb.Append($"Host={Host};");
            if (Port > 0) sb.Append($"Port={Port};");
            if (!string.IsNullOrEmpty(Database)) sb.Append($"Database={Database};");
            if (!string.IsNullOrEmpty(Username)) sb.Append($"User={Username};"); // 'User' is common in Redshift docs
            if (!string.IsNullOrEmpty(Password)) sb.Append($"Password={Password};");

            // Add other parameters if implemented, e.g.:
            // if (UseSsl) sb.Append("SSL=true;"); // Often just SSL=true for Redshift

            // Remove trailing semicolon if present
            if (sb.Length > 0 && sb[sb.Length - 1] == ';')
            {
                sb.Length--;
            }
            if (sb.Length == 0)
            {
                throw new InvalidOperationException("Cannot build connection string: No parameters provided.");
            }

            return sb.ToString();
        }
    }
}
