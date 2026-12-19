using System;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.ClickHouse
{
    /// <summary>ClickHouse over its HTTP interface (port 8123; 8443 with TLS).</summary>
    public class ClickHouseConnectionParameters : IDatabaseConnectionParameters
    {
        public string Host { get; set; } = "localhost";
        public int Port { get; set; } = 8123;
        public string Database { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        /// <summary>
        /// Builds the connection string through a builder so a ';' in a user-entered field can't add keywords
        /// (connection string injection). 8443 and 9440 are the TLS ports, so they use https.
        /// </summary>
        public string BuildConnectionString()
        {
            var sb = new System.Data.Common.DbConnectionStringBuilder();
            sb["Protocol"] = Port is 8443 or 9440 ? "https" : "http";
            if (!string.IsNullOrEmpty(Host)) sb["Host"] = Host;
            if (Port > 0) sb["Port"] = Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(Database)) sb["Database"] = Database;
            if (!string.IsNullOrEmpty(Username)) sb["Username"] = Username;
            if (!string.IsNullOrEmpty(Password)) sb["Password"] = Password;
            // a connection that can't be reached must say so within seconds, not after the HTTP client's default minute
            sb["Timeout"] = "30";
            return sb.ConnectionString;
        }
    }
}
