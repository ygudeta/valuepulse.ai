using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Npgsql;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Connectors
{
   

    /// <summary>
    /// Reads metadata information from PostgreSQL's pg_catalog system tables using raw SQL.
    /// Requires NuGet package: Npgsql
    /// </summary>
    public class PgConnector : IDisposable
    {
        private readonly string _connectionString;
        private bool disposed = false;

        /// <summary>
        /// Initializes a new instance of the PgConnector.
        /// </summary>
        /// <param name="connectionString">The PostgreSQL database connection string.</param>
        public PgConnector(string connectionString)
        {
            if (string.IsNullOrEmpty(connectionString))
            {
                throw new ArgumentNullException(nameof(connectionString), "Connection string cannot be null or empty.");
            }
            _connectionString = connectionString;
            Console.WriteLine("PgConnector initialized.");
        }

        /// <summary>
        /// Executes a raw SQL query and returns the results as a list of dictionaries.
        /// </summary>
        /// <param name="sqlQuery">The SQL query to execute against pg_catalog.</param>
        /// <param name="parameters">Optional parameters for the SQL query.</param>
        /// <returns>A list of dictionaries, where each dictionary represents a row and keys are column names.</returns>
        /// <exception cref="NpgsqlException">Thrown if a database error occurs.</exception>
        private async Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string sqlQuery, NpgsqlParameter[] parameters = null)
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(PgConnector));
            }

            var results = new List<Dictionary<string, object>>();

            // Use a using statement to ensure the connection is closed and disposed
            using (var conn = new NpgsqlConnection(_connectionString))
            {
                try
                {
                    await conn.OpenAsync();
                    Console.WriteLine($"Database connection opened for query.");

                    // Use a using statement to ensure the command is disposed
                    using (var cmd = new NpgsqlCommand(sqlQuery, conn))
                    {
                        if (parameters != null)
                        {
                            cmd.Parameters.AddRange(parameters);
                        }

                        // Use a using statement to ensure the reader is disposed
                        using (var reader = await cmd.ExecuteReaderAsync())
                        {
                            Console.WriteLine($"Query executed: {sqlQuery}");
                            while (await reader.ReadAsync())
                            {
                                var row = new Dictionary<string, object>();
                                for (int i = 0; i < reader.FieldCount; i++)
                                {
                                    row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                                }
                                results.Add(row);
                            }
                            Console.WriteLine($"Retrieved {results.Count} rows.");
                        }
                    }
                }
                catch (NpgsqlException ex)
                {
                    Console.Error.WriteLine($"Database error executing query: {sqlQuery}\nError: {ex.Message}");
                    throw; // Re-throw the exception
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"An unexpected error occurred executing query: {sqlQuery}\nError: {ex.Message}");
                    throw; // Re-throw the exception
                }
                finally
                {
                    // Connection is automatically closed by the 'using' statement
                    Console.WriteLine($"Database connection closed after query.");
                }
            }

            return results;
        }

        /// <summary>
        /// Gets the names of all databases on the server.
        /// Queries pg_database.
        /// </summary>
        /// <returns>A list of database names.</returns>
        public async Task<List<string>> GetDatabaseNamesAsync()
        {
            string sql = "SELECT datname FROM pg_database WHERE datistemplate = false ORDER BY datname;";
            var results = await ExecuteQueryAsync(sql);
            return results.ConvertAll(row => row["datname"]?.ToString());
        }

        /// <summary>
        /// Gets the names of all schemas in the current database.
        /// Queries pg_namespace. Excludes system schemas by default.
        /// </summary>
        /// <param name="includeSystemSchemas">Whether to include system schemas like pg_catalog and information_schema.</param>
        /// <returns>A list of schema names.</returns>
        public async Task<List<string>> GetSchemaNamesAsync(bool includeSystemSchemas = false)
        {
            string sql = "SELECT nspname FROM pg_namespace";
            if (!includeSystemSchemas)
            {
                sql += " WHERE nspname NOT LIKE 'pg_%' AND nspname != 'information_schema'";
            }
            sql += " ORDER BY nspname;";

            var results = await ExecuteQueryAsync(sql);
            return results.ConvertAll(row => row["nspname"]?.ToString());
        }

        /// <summary>
        /// Gets the names of all tables in a specific schema.
        /// Queries pg_class and joins with pg_namespace.
        /// </summary>
        /// <param name="schemaName">The name of the schema.</param>
        /// <returns>A list of table names.</returns>
        public async Task<List<string>> GetTableNamesAsync(string schemaName)
        {
            if (string.IsNullOrEmpty(schemaName))
            {
                throw new ArgumentNullException(nameof(schemaName), "Schema name cannot be null or empty.");
            }

            // Query pg_class (relations) and filter by relkind = 'r' (regular table)
            // Join with pg_namespace to filter by schema name
            string sql = @"
            SELECT c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'r' AND n.nspname = @schemaName
            ORDER BY c.relname;";

            var parameters = new[] { new NpgsqlParameter("@schemaName", schemaName) };

            var results = await ExecuteQueryAsync(sql, parameters);
            return results.ConvertAll(row => row["relname"]?.ToString());
        }

        /// <summary>
        /// Gets metadata for all columns in a specific table within a schema.
        /// Queries pg_attribute and joins with pg_class and pg_namespace.
        /// </summary>
        /// <param name="schemaName">The name of the schema.</param>
        /// <param name="tableName">The name of the table.</param>
        /// <returns>A list of dictionaries, where each dictionary represents a column's metadata.</returns>
        public async Task<List<Dictionary<string, object>>> GetColumnMetadataAsync(string schemaName, string tableName)
        {
            if (string.IsNullOrEmpty(schemaName))
            {
                throw new ArgumentNullException(nameof(schemaName), "Schema name cannot be null or empty.");
            }
            if (string.IsNullOrEmpty(tableName))
            {
                throw new ArgumentNullException(nameof(tableName), "Table name cannot be null or empty.");
            }

            // Query pg_attribute (columns) and join with pg_class (table) and pg_namespace (schema)
            // Filter by table and schema name
            // Select relevant column metadata like name, data type, position, nullability, etc.
            string sql = @"
            SELECT
                a.attname AS column_name,
                pg_catalog.format_type(a.atttypid, a.atttypmod) AS data_type,
                a.attnum AS ordinal_position,
                NOT a.attnotnull AS is_nullable,
                (SELECT c.collname FROM pg_collation c WHERE c.oid = a.attcollation) AS collation_name,
                ad.adsrc AS default_value,
                a.attlen AS column_length,
                a.atttypmod AS type_modifier,
                a.attndims AS array_dimensions,
                a.attalign AS alignment,
                a.attstorage AS storage,
                a.attcompression AS compression,
                a.attstattarget AS statistics_target,
                a.attcacheoff AS cache_offset,
                a.atttypid AS type_oid,
                a.attrelid AS table_oid,
                a.attcollation AS collation_oid,
                a.attacl AS access_privileges,
                a.attoptions AS options,
                a.attfdwoptions AS fdw_options
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_attrdef ad ON ad.adrelid = c.oid AND ad.adnum = a.attnum -- Join for default values
            WHERE c.relkind = 'r' -- Regular table
              AND n.nspname = @schemaName
              AND c.relname = @tableName
              AND a.attnum > 0 -- Exclude system columns (oid, etc.)
              AND NOT a.attisdropped -- Exclude dropped columns
            ORDER BY a.attnum;"; // Order by column position

            var parameters = new[] {
            new NpgsqlParameter("@schemaName", schemaName),
            new NpgsqlParameter("@tableName", tableName)
        };

            return await ExecuteQueryAsync(sql, parameters);
        }


        /// <summary>
        /// Disposes the database connection if it's open.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposed)
            {
                if (disposing)
                {
                    // No managed resources to dispose directly in this class,
                    // as NpgsqlConnection is handled by the 'using' statement in ExecuteQueryAsync.
                    // If you were holding onto a persistent connection, you would dispose it here.
                }

                // Free unmanaged resources (none in this case)

                disposed = true;
            }
        }

        // // Override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~PgConnector()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }
    }


    // Example Usage:
    /*
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Replace with your actual PostgreSQL connection string
            string connectionString = "Host=localhost;Port=5432;Database=your_db;Username=your_user;Password=your_password;";

            try
            {
                using (var metadataReader = new PgConnector(connectionString))
                {
                    // Get database names
                    Console.WriteLine("Databases:");
                    var databases = await metadataReader.GetDatabaseNamesAsync();
                    foreach (var db in databases)
                    {
                        Console.WriteLine($"- {db}");
                    }
                    Console.WriteLine();

                    // Get schema names (excluding system schemas)
                    Console.WriteLine("User Schemas:");
                    var schemas = await metadataReader.GetSchemaNamesAsync();
                    foreach (var schema in schemas)
                    {
                        Console.WriteLine($"- {schema}");
                    }
                    Console.WriteLine();

                    // Get tables in a specific schema (e.g., 'public')
                    string targetSchema = "public"; // Replace with a schema in your database
                    Console.WriteLine($"Tables in schema '{targetSchema}':");
                    try
                    {
                        var tables = await metadataReader.GetTableNamesAsync(targetSchema);
                        if (tables.Count == 0)
                        {
                            Console.WriteLine($"(No tables found in schema '{targetSchema}')");
                        }
                        else
                        {
                            foreach (var table in tables)
                            {
                                Console.WriteLine($"- {table}");

                                // Get column metadata for a specific table
                                Console.WriteLine($"  Columns in table '{table}':");
                                var columns = await metadataReader.GetColumnMetadataAsync(targetSchema, table);
                                if (columns.Count == 0)
                                 {
                                     Console.WriteLine($"  (No columns found for table '{table}')");
                                 }
                                 else
                                 {
                                     foreach (var column in columns)
                                     {
                                         Console.WriteLine($"    - {column["column_name"]} ({column["data_type"]}) Nullable: {column["is_nullable"]}");
                                         // You can access other metadata like column["default_value"], column["ordinal_position"], etc.
                                     }
                                 }
                            }
                        }
                    }
                    catch (ArgumentNullException ex)
                    {
                         Console.Error.WriteLine($"Error getting tables/columns: {ex.Message}");
                    }
                    catch (NpgsqlException ex)
                    {
                         Console.Error.WriteLine($"Database error getting tables/columns: {ex.Message}");
                    }
                     catch (Exception ex)
                    {
                         Console.Error.WriteLine($"An unexpected error occurred getting tables/columns: {ex.Message}");
                    }
                } // The using statement ensures Dispose() is called
            }
            catch (ArgumentNullException ex)
            {
                Console.Error.WriteLine($"Configuration Error: {ex.Message}");
            }
            catch (NpgsqlException ex)
            {
                 Console.Error.WriteLine($"Database connection error: {ex.Message}");
                 Console.Error.WriteLine($"Ensure PostgreSQL is running and the connection string is correct.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred during setup: {ex.Message}");
            }

            Console.WriteLine("\nPress any key to exit.");
            Console.ReadKey();
        }
    }
    */

}
