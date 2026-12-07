using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{
    public class SnowflakeConnectionParameters : IDatabaseConnectionParameters
    {
        // Snowflake uses Account identifier, not Host/Port in the same way
        // Implementing IDatabaseConnectionParameters might need explicit mapping or ignoring Host/Port interface members
        public string Account { get; set; } // Your Snowflake account identifier (e.g., abc12345)
        public string Region { get; set; } // Optional, but recommended for clarity

        // Implementing interface members, possibly throwing NotImplementedException or ignoring
        string IDatabaseConnectionParameters.Host { get => throw new NotImplementedException("Snowflake uses Account identifier, not Host in the traditional sense."); set => throw new NotImplementedException("Snowflake uses Account identifier, not Host in the traditional sense."); }
        int IDatabaseConnectionParameters.Port { get => throw new NotImplementedException("Snowflake connection does not typically use a port in the connection string."); set => throw new NotImplementedException("Snowflake connection does not typically use a port in the connection string."); }


        public string Database { get; set; }
        public string Schema { get; set; } // Required for schema-level operations
        public string Warehouse { get; set; } // Required to run queries
        public string Role { get; set; } // Optional role

        public string Username { get; set; } // Maps to user
        public string Password { get; set; } // Maps to password
        /// <summary>PEM private key (key-pair sign-in, authenticator snowflake_jwt); used instead of the password when set.</summary>
        public string PrivateKey { get; set; }

        // Additional Snowflake specific parameters can be added here, e.g.:
        // public string AuthenticationMethod { get; set; } // e.g., "basic", "jwt", "okta"

        /// <summary>
        /// Builds a standard Snowflake connection string.
        /// </summary>
        /// <returns>The constructed connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new StringBuilder();

            if (string.IsNullOrEmpty(Account))
            {
                throw new InvalidOperationException("Snowflake Account identifier must be provided.");
            }

            // values go into the string as key=value; a ';' in a user-entered field would start a new keyword (another
            // account, authenticator, …): connection string injection. None of these values legitimately contains one.
            foreach (var (name, value) in new[] { ("account", Account), ("region", Region), ("user", Username), ("password", Password),
                         ("private key", PrivateKey), ("warehouse", Warehouse), ("database", Database), ("role", Role) })
                if (value?.Contains(';') == true)
                    throw new InvalidOperationException($"The Snowflake {name} can't contain ';'.");
            sb.Append($"account={Account};");

            if (!string.IsNullOrEmpty(Region)) sb.Append($"region={Region};");

            // Authentication
            if (!string.IsNullOrEmpty(Username)) sb.Append($"user={Username};");
            if (!string.IsNullOrEmpty(PrivateKey))
                // Snowflake.Data 4.x reads the PEM as is (real newlines, '=' not doubled — checked against the driver)
                sb.Append($"authenticator=snowflake_jwt;private_key={PrivateKey.Trim().Replace("\r", "")};");
            else if (!string.IsNullOrEmpty(Password)) sb.Append($"password={Password};");
            // Handle other auth methods here if added

            // Context
            if (!string.IsNullOrEmpty(Warehouse)) sb.Append($"warehouse={Warehouse};");
            if (!string.IsNullOrEmpty(Database)) sb.Append($"database={Database};");
           // if (!string.IsNullOrEmpty(Schema)) sb.Append($"schema={Schema};");
            if (!string.IsNullOrEmpty(Role)) sb.Append($"role={Role};");


            // Add other Snowflake specific parameters if needed

            // Remove trailing semicolon if present
            if (sb.Length > 0 && sb[sb.Length - 1] == ';')
            {
                sb.Length--;
            }

            if (sb.Length == 0) // Should not happen if Account is provided, but as a safeguard
            {
                throw new InvalidOperationException("Cannot build connection string: No parameters provided.");
            }


            return sb.ToString();
        }
    }
}
