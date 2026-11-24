using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.Postgres
{
    public class PostgresConnectionParameters : IDatabaseConnectionParameters
    {
        public string Host { get; set; }
        public int Port { get; set; } = 5432; // Default PostgreSQL port
        public string Database { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        // Additional PostgreSQL specific parameters can be added here, e.g.:
        // public bool UseSsl { get; set; }
        // public string SslMode { get; set; } // e.g., "Require", "Prefer", "Disable"

        /// <summary>
        /// Builds a standard PostgreSQL connection string.
        /// </summary>
        /// <returns>The constructed connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Host)) sb.Append($"Host={Host};");
            if (Port > 0) sb.Append($"Port={Port};");
            if (!string.IsNullOrEmpty(Database)) sb.Append($"Database={Database};");
            if (!string.IsNullOrEmpty(Username)) sb.Append($"Username={Username};");
            if (!string.IsNullOrEmpty(Password)) sb.Append($"Password={Password};");

            // Add other parameters if implemented, e.g.:
            // if (UseSsl) sb.Append($"SslMode={(string.IsNullOrEmpty(SslMode) ? "Require" : SslMode)};");

            // Remove trailing semicolon if present
            if (sb.Length > 0 && sb[sb.Length - 1] == ';')
            {
                sb.Length--;
            }

            return sb.ToString();
        }
    }
}
