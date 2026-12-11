using Snowflake.Data.Client;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors.Model.SnowFlake
{

    public class SnowflakeKeyPairConnectionConfig
    {
        public string AccountIdentifier { get; set; }
        public string User { get; set; }
        public string Password { get; set; }
        public string Warehouse { get; set; }
        public string Database { get; set; }
        public string Schema { get; set; }
        public string Role { get; set; } // Optional

        // Either provide the file path...
        public string PrivateKeyFilePath { get; set; }
        // ... or the key content directly
        public string PrivateKeyContent { get; set; }

        public string PrivateKeyPassphrase { get; set; } // Required if the private key is encrypted
    }

    /// <summary>
    /// Factory for creating Snowflake connections using Key Pair Authentication.
    /// </summary>
    public class SnowflakeKeyPairConnectionFactory
    {
        /// <summary>
        /// Creates a new Snowflake database connection configured for Key Pair Authentication.
        /// </summary>
        /// <param name="config">The configuration containing connection details and private key information.</param>
        /// <returns>An open IDbConnection to the Snowflake database.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the configuration is null or missing required properties.</exception>
        /// <exception cref="InvalidOperationException">Thrown if neither PrivateKeyFilePath nor PrivateKeyContent is provided.</exception>
        public string CreateConnectionString(SnowflakeKeyPairConnectionConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config), "Snowflake connection configuration cannot be null.");
            }

            // Basic validation for required parameters
            if (string.IsNullOrWhiteSpace(config.AccountIdentifier))
                throw new ArgumentNullException(nameof(config.AccountIdentifier), "Snowflake AccountIdentifier is required.");
            if (string.IsNullOrWhiteSpace(config.User))
                throw new ArgumentNullException(nameof(config.User), "Snowflake User is required.");
            if (string.IsNullOrWhiteSpace(config.Warehouse))
                throw new ArgumentNullException(nameof(config.Warehouse), "Snowflake Warehouse is required.");
            if (string.IsNullOrWhiteSpace(config.Database))
                throw new ArgumentNullException(nameof(config.Database), "Snowflake Database is required.");
            if (string.IsNullOrWhiteSpace(config.Schema))
                throw new ArgumentNullException(nameof(config.Schema), "Snowflake Schema is required.");

            // Ensure either file path or content is provided
            if (string.IsNullOrWhiteSpace(config.PrivateKeyFilePath) && string.IsNullOrWhiteSpace(config.PrivateKeyContent))
            {
                throw new InvalidOperationException("Either PrivateKeyFilePath or PrivateKeyContent must be provided for Key Pair Authentication.");
            }


            // Build the connection string
            var csBuilder = new StringBuilder();
            csBuilder.Append($"account={config.AccountIdentifier};");
            csBuilder.Append($"authenticator=snowflake_jwt;"); // Essential for Key Pair Auth
            csBuilder.Append($"user={config.User};");

            if (!string.IsNullOrWhiteSpace(config.PrivateKeyFilePath))
            {
                // Option 1: Use the private key file path
                csBuilder.Append($"private_key_file={config.PrivateKeyFilePath};");
            }
            else if (!string.IsNullOrWhiteSpace(config.PrivateKeyContent))
            {
                // Option 2: Use the private key content directly
                // Note: Ensure the content is correctly formatted (e.g., with \n for newlines)
                // and handle potential '=' escaping if required by the connector version.
                csBuilder.Append($"private_key={config.PrivateKeyContent};");
            }

            if (!string.IsNullOrWhiteSpace(config.PrivateKeyPassphrase))
            {
                csBuilder.Append($"private_key_pwd={config.PrivateKeyPassphrase};");
            }

            csBuilder.Append($"warehouse={config.Warehouse};");
            csBuilder.Append($"database={config.Database};");
            csBuilder.Append($"schema={config.Schema};");

            if (!string.IsNullOrWhiteSpace(config.Role))
            {
                csBuilder.Append($"role={config.Role};");
            }

            // Add other desired connection parameters here if needed (e.g., timeout, application name)

            string connectionString = csBuilder.ToString();

            return connectionString;
            
        }
    }
}


