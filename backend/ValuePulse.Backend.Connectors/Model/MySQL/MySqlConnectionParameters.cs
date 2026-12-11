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
            // the builder quotes values, so a ';' in a user-entered field (database, password, …) can't add keywords such
            // as Server=… or AllowLoadLocalInfile=true to the connection string (connection string injection)
            var sb = new System.Data.Common.DbConnectionStringBuilder();
            if (!string.IsNullOrEmpty(Host)) sb["Server"] = Host;
            if (Port > 0) sb["Port"] = Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(Database)) sb["Database"] = Database;
            if (!string.IsNullOrEmpty(Username)) sb["Uid"] = Username; // Uid is common shorthand
            if (!string.IsNullOrEmpty(Password)) sb["Pwd"] = Password; // Pwd is common shorthand

            // Add other MySQL specific parameters if needed

            if (sb.Count == 0)
            {
                throw new InvalidOperationException("Cannot build connection string: No parameters provided.");
            }

            return sb.ConnectionString;
        }
    }

}
