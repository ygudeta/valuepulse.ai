using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Interface;

namespace ValuePulse.Backend.Connectors.Model.SQLServer
{
    public class SqlServerConnectionParameters : IDatabaseConnectionParameters
    {
        public string Host { get; set; } // Maps to Data Source/Server
        public int Port { get; set; } = 1433; // Default SQL Server port (often not needed in connection string unless non-default)
        public string Database { get; set; } // Maps to Initial Catalog
        public string Username { get; set; } // Maps to User Id
        public string Password { get; set; } // Maps to Password

        // SQL Server specific parameters
        public bool IntegratedSecurity { get; set; } = false;
        public bool TrustServerCertificate { get; set; } = false; // Useful for local development or self-signed certs

        // Implementing interface members explicitly if needed, or match names
        // Port is handled differently in SQL Server connection strings typically (Host,Port)
        int IDatabaseConnectionParameters.Port { get => Port; set => Port = value; } // Explicit implementation to map

        /// <summary>
        /// Builds a standard SQL Server connection string.
        /// </summary>
        /// <returns>The constructed connection string.</returns>
        public string BuildConnectionString()
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Host))
            {
                // SQL Server uses Server=Host or Server=Host,Port
                sb.Append($"Server={Host}");
                if (Port > 0 && Port != 1433) // Only append port if non-default
                {
                    sb.Append($",{Port}");
                }
                sb.Append(";");
            }

            if (!string.IsNullOrEmpty(Database)) sb.Append($"Initial Catalog={Database};");

            if (IntegratedSecurity)
            {
                sb.Append("Integrated Security=True;");
            }
            else
            {
                if (!string.IsNullOrEmpty(Username)) sb.Append($"User Id={Username};");
                if (!string.IsNullOrEmpty(Password)) sb.Append($"Password={Password};");
            }

            // Add other parameters
            if (TrustServerCertificate) sb.Append("TrustServerCertificate=True;");


            // Remove trailing semicolon if present
            if (sb.Length > 0 && sb[sb.Length - 1] == ';')
            {
                sb.Length--;
            }
            if (sb.Length == 0) // Handle case where no parameters were set
            {
                throw new InvalidOperationException("Cannot build connection string: No parameters provided.");
            }


            return sb.ToString();
        }
    }




    
    // --- Redshift Connection Parameters ---
    // Uses similar parameters to PostgreSQL as it's based on it.
   

    // --- Snowflake Connection Parameters ---
   

    /*
    // --- Example Usage of Parameter Classes ---
    public class ParametersExampleUsage
    {
        public static void Main(string[] args)
        {
            // Example for PostgreSQL
            var pgParams = new PostgresConnectionParameters
            {
                Host = "localhost",
                Port = 5432,
                Database = "mydatabase",
                Username = "myuser",
                Password = "mypass"
            };
            string pgConnString = pgParams.BuildConnectionString();
            Console.WriteLine($"PostgreSQL Connection String: {pgConnString}");
            // Now you can use pgConnString with NpgsqlConnection

            Console.WriteLine();

            // Example for SQL Server (Windows Authentication)
            var sqlServerParamsWinAuth = new SqlServerConnectionParameters
            {
                Host = "MYSERVER\\SQLEXPRESS", // Or just "localhost" or IP
                Database = "mydatabase",
                IntegratedSecurity = true,
                TrustServerCertificate = true // Often needed for local instances
            };
             string sqlServerConnStringWinAuth = sqlServerParamsWinAuth.BuildConnectionString();
             Console.WriteLine($"SQL Server (Windows Auth) Connection String: {sqlServerConnStringWinAuth}");


            Console.WriteLine();

            // Example for SQL Server (SQL Authentication)
            var sqlServerParamsSqlAuth = new SqlServerConnectionParameters
            {
                Host = "localhost",
                Database = "mydatabase",
                Username = "myuser",
                Password = "mypass",
                TrustServerCertificate = true // Often needed for local instances
            };
             string sqlServerConnStringSqlAuth = sqlServerParamsSqlAuth.BuildConnectionString();
             Console.WriteLine($"SQL Server (SQL Auth) Connection String: {sqlServerConnStringSqlAuth}");

             Console.WriteLine();

            // Example for Snowflake
            var snowflakeParams = new SnowflakeConnectionParameters
            {
                Account = "your_account_id",
                Region = "aws-us-west-2", // Optional
                Username = "myuser",
                Password = "mypass",
                Warehouse = "my_warehouse",
                Database = "my_database",
                Schema = "my_schema"
            };
             string snowflakeConnString = snowflakeParams.BuildConnectionString();
             Console.WriteLine($"Snowflake Connection String: {snowflakeConnString}");


            // Add similar examples for MySQL, Oracle, Redshift

            Console.ReadLine();
        }
    }
    */
}
