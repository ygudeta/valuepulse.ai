using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.MySQL
{
    public class MySqlConnectionParameters : IDatabaseConnectionParameters
    {
        public string Host { get; set; } = "localhost"; // Maps to Server
        public int Port { get; set; } = 3306; // Default MySQL port
        public string Database { get; set; }
        public string Username { get; set; } // Maps to Uid or User
        public string Password { get; set; } // Maps to Pwd or Password

        /// <summary>
        /// Builds a standard MySQL connection string.
        /// </summary>
        /// <returns>The constructed connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Host)) sb.Append($"Server={Host};");
            if (Port > 0) sb.Append($"Port={Port};");
            if (!string.IsNullOrEmpty(Database)) sb.Append($"Database={Database};");
            if (!string.IsNullOrEmpty(Username)) sb.Append($"Uid={Username};"); // Uid is common shorthand
            if (!string.IsNullOrEmpty(Password)) sb.Append($"Pwd={Password};"); // Pwd is common shorthand

            // Add other MySQL specific parameters if needed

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
