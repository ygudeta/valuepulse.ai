using MySql.Data.MySqlClient;
using System.Data;


 
namespace DatabaseSchemaExtractor
{
    public class ColumnInfo
    {
        public string ColumnName { get; set; }
        public int OrdinalPosition { get; set; }
        public string DataType { get; set; }
        public string IsNullable { get; set; } // "YES"/"NO" or "Y"/"N"
        public string ColumnDefault { get; set; }
        public long? CharacterMaximumLength { get; set; } // Use nullable long for potential large values
        public int? NumericPrecision { get; set; }
        public int? NumericScale { get; set; }
        public string ExtraInfo { get; set; } // For things like AUTO_INCREMENT in MySQL
        public string ColumnType { get; set; } // Full type definition
    }

    public class TableMetrics
    {
        public long? TableRows { get; set; } // Estimated rows
        public long? DataLength { get; set; } // Size in bytes
        public long? IndexLength { get; set; } // Size in bytes
        public DateTime? CreateTime { get; set; }
        public DateTime? UpdateTime { get; set; } // MySQL specific
        public DateTime? LastAnalyzed { get; set; } // Oracle specific
        public decimal? SizeMB { get; set; } // Oracle specific segment size
        // Add other relevant metrics as needed
    }

    public class ConstraintInfo
    {
        public string ConstraintName { get; set; }
        public string ConstraintType { get; set; } // e.g., PRIMARY KEY, FOREIGN KEY, UNIQUE, CHECK
        public List<string> Columns { get; set; } = new List<string>();
        public string ReferencedTableSchema { get; set; } // For FKs
        public string ReferencedTableName { get; set; } // For FKs
        public List<string> ReferencedColumns { get; set; } = new List<string>(); // For FKs
        public string CheckClause { get; set; } // For CHECK constraints (Oracle)
    }

    public class TableSchemaInfo
    {
        public List<ColumnInfo> Columns { get; set; } = new List<ColumnInfo>();
        public TableMetrics Metrics { get; set; }
        public Dictionary<string, List<ConstraintInfo>> Constraints { get; set; } = new Dictionary<string, List<ConstraintInfo>>(); // Grouped by type
    }
    // --- MySQL Extractor ---

    public class MySqlSchemaExtractor : IDisposable
    {
        private readonly MySqlConnection _connection;
        private readonly string _databaseName;

        public MySqlSchemaExtractor(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ArgumentNullException(nameof(connectionString));
            }

            _connection = new MySqlConnection(connectionString);
            try
            {
                _connection.Open();
                _databaseName = _connection.Database; // Get database name from connection
                Console.WriteLine($"Successfully connected to MySQL database: {_databaseName} on {_connection.DataSource}");
            }
            catch (MySqlException ex)
            {
                Console.WriteLine($"Error connecting to MySQL: {ex.Message}");
                // Handle connection error appropriately (e.g., log, rethrow specific exception)
                throw;
            }
        }

        private async Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string query, params MySqlParameter[] parameters)
        {
            var results = new List<Dictionary<string, object>>();
            try
            {
                using (var command = new MySqlCommand(query, _connection))
                {
                    if (parameters != null)
                    {
                        command.Parameters.AddRange(parameters);
                    }

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); // Case-insensitive keys
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                // Handle potential DBNull values
                                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                            }
                            results.Add(row);
                        }
                    }
                }
            }
            catch (MySqlException ex)
            {
                Console.WriteLine($"Error executing MySQL query: {ex.Message}\nQuery: {query}");
                // Consider logging the full exception
            }
            return results;
        }

        public async Task<List<string>> GetTablesAsync()
        {
            Console.WriteLine($"\n--- Fetching Tables for schema: {_databaseName} ---");
            string query = @"
                SELECT TABLE_NAME
                FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = @databaseName AND TABLE_TYPE = 'BASE TABLE'
                ORDER BY TABLE_NAME;";

            var parameters = new MySqlParameter[] {
                new MySqlParameter("@databaseName", MySqlDbType.VarChar) { Value = _databaseName }
            };

            var queryResults = await ExecuteQueryAsync(query, parameters);
            var tables = new List<string>();
            foreach (var row in queryResults)
            {
                tables.Add(row["TABLE_NAME"]?.ToString());
            }
            return tables;
        }

        public async Task<List<ColumnInfo>> GetColumnsAsync(string tableName)
        {
            Console.WriteLine($"\n--- Fetching Columns for table: {tableName} ---");
            string query = @"
                SELECT
                    COLUMN_NAME,
                    ORDINAL_POSITION,
                    COLUMN_DEFAULT,
                    IS_NULLABLE,
                    DATA_TYPE,
                    CHARACTER_MAXIMUM_LENGTH,
                    NUMERIC_PRECISION,
                    NUMERIC_SCALE,
                    COLUMN_TYPE,
                    COLUMN_KEY,
                    EXTRA
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = @databaseName AND TABLE_NAME = @tableName
                ORDER BY ORDINAL_POSITION;";

            var parameters = new MySqlParameter[] {
                new MySqlParameter("@databaseName", MySqlDbType.VarChar) { Value = _databaseName },
                new MySqlParameter("@tableName", MySqlDbType.VarChar) { Value = tableName }
            };

            var queryResults = await ExecuteQueryAsync(query, parameters);
            var columns = new List<ColumnInfo>();

            foreach (var row in queryResults)
            {
                columns.Add(new ColumnInfo
                {
                    ColumnName = row["COLUMN_NAME"]?.ToString(),
                    OrdinalPosition = Convert.ToInt32(row["ORDINAL_POSITION"]), // Safe if not null
                    ColumnDefault = row["COLUMN_DEFAULT"]?.ToString(),
                    IsNullable = row["IS_NULLABLE"]?.ToString(),
                    DataType = row["DATA_TYPE"]?.ToString(),
                    CharacterMaximumLength = row["CHARACTER_MAXIMUM_LENGTH"] == null ? (long?)null : Convert.ToInt64(row["CHARACTER_MAXIMUM_LENGTH"]),
                    NumericPrecision = row["NUMERIC_PRECISION"] == null ? (int?)null : Convert.ToInt32(row["NUMERIC_PRECISION"]),
                    NumericScale = row["NUMERIC_SCALE"] == null ? (int?)null : Convert.ToInt32(row["NUMERIC_SCALE"]),
                    ColumnType = row["COLUMN_TYPE"]?.ToString(),
                    ExtraInfo = row["EXTRA"]?.ToString() // Contains AUTO_INCREMENT etc.
                });
            }
            return columns;
        }

        public async Task<TableMetrics> GetTableMetricsAsync(string tableName)
        {
            Console.WriteLine($"\n--- Fetching Metrics for table: {tableName} ---");
            string query = @"
                SELECT
                    TABLE_ROWS,
                    DATA_LENGTH,
                    INDEX_LENGTH,
                    CREATE_TIME,
                    UPDATE_TIME
                FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = @databaseName AND TABLE_NAME = @tableName;";

            var parameters = new MySqlParameter[] {
                new MySqlParameter("@databaseName", MySqlDbType.VarChar) { Value = _databaseName },
                new MySqlParameter("@tableName", MySqlDbType.VarChar) { Value = tableName }
            };

            var queryResults = await ExecuteQueryAsync(query, parameters);

            if (queryResults.Count > 0)
            {
                var row = queryResults[0];
                return new TableMetrics
                {
                    TableRows = row["TABLE_ROWS"] == null ? (long?)null : Convert.ToInt64(row["TABLE_ROWS"]),
                    DataLength = row["DATA_LENGTH"] == null ? (long?)null : Convert.ToInt64(row["DATA_LENGTH"]),
                    IndexLength = row["INDEX_LENGTH"] == null ? (long?)null : Convert.ToInt64(row["INDEX_LENGTH"]),
                    CreateTime = row["CREATE_TIME"] == null ? (DateTime?)null : Convert.ToDateTime(row["CREATE_TIME"]),
                    UpdateTime = row["UPDATE_TIME"] == null ? (DateTime?)null : Convert.ToDateTime(row["UPDATE_TIME"])
                };
            }
            return null; // Or return new TableMetrics() if preferred
        }

        public async Task<Dictionary<string, List<ConstraintInfo>>> GetConstraintsAsync(string tableName)
        {
            Console.WriteLine($"\n--- Fetching Constraints for table: {tableName} ---");
            string query = @"
                SELECT
                    tc.CONSTRAINT_NAME,
                    tc.CONSTRAINT_TYPE,
                    kcu.COLUMN_NAME,
                    kcu.ORDINAL_POSITION,
                    kcu.REFERENCED_TABLE_SCHEMA,
                    kcu.REFERENCED_TABLE_NAME,
                    kcu.REFERENCED_COLUMN_NAME
                FROM information_schema.TABLE_CONSTRAINTS AS tc
                JOIN information_schema.KEY_COLUMN_USAGE AS kcu
                  ON tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
                  AND tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                  AND tc.TABLE_NAME = kcu.TABLE_NAME
                WHERE tc.TABLE_SCHEMA = @databaseName AND tc.TABLE_NAME = @tableName
                ORDER BY tc.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;";

            var parameters = new MySqlParameter[] {
                new MySqlParameter("@databaseName", MySqlDbType.VarChar) { Value = _databaseName },
                new MySqlParameter("@tableName", MySqlDbType.VarChar) { Value = tableName }
            };

            var queryResults = await ExecuteQueryAsync(query, parameters);
            var constraints = new Dictionary<string, ConstraintInfo>(); // Temp dict to group by name

            foreach (var row in queryResults)
            {
                string name = row["CONSTRAINT_NAME"]?.ToString();
                string type = row["CONSTRAINT_TYPE"]?.ToString(); // PRIMARY KEY, FOREIGN KEY, UNIQUE
                string colName = row["COLUMN_NAME"]?.ToString();

                if (!constraints.ContainsKey(name))
                {
                    constraints[name] = new ConstraintInfo
                    {
                        ConstraintName = name,
                        ConstraintType = type,
                        ReferencedTableSchema = row["REFERENCED_TABLE_SCHEMA"]?.ToString(),
                        ReferencedTableName = row["REFERENCED_TABLE_NAME"]?.ToString()
                    };
                }

                constraints[name].Columns.Add(colName);
                // Only add referenced column if it exists for this row (relevant for FKs)
                if (row["REFERENCED_COLUMN_NAME"] != null)
                {
                    constraints[name].ReferencedColumns.Add(row["REFERENCED_COLUMN_NAME"]?.ToString());
                }
            }

            // Group by constraint type
            var groupedConstraints = new Dictionary<string, List<ConstraintInfo>>();
            foreach (var constraint in constraints.Values)
            {
                if (!groupedConstraints.ContainsKey(constraint.ConstraintType))
                {
                    groupedConstraints[constraint.ConstraintType] = new List<ConstraintInfo>();
                }
                groupedConstraints[constraint.ConstraintType].Add(constraint);
            }

            return groupedConstraints;
        }

        public async Task<Dictionary<string, TableSchemaInfo>> GetAllSchemaInfoAsync()
        {
            Console.WriteLine($"\n=== Fetching All Schema Info for: {_databaseName} ===");
            var schemaInfo = new Dictionary<string, TableSchemaInfo>();
            var tables = await GetTablesAsync();

            foreach (var table in tables)
            {
                Console.WriteLine($"\nProcessing table: {table}");
                schemaInfo[table] = new TableSchemaInfo
                {
                    Columns = await GetColumnsAsync(table),
                    Metrics = await GetTableMetricsAsync(table),
                    Constraints = await GetConstraintsAsync(table)
                };
            }
            Console.WriteLine("\n=== Finished Fetching Schema Info ===");
            return schemaInfo;
        } 

        public void Dispose()
        {
            if (_connection?.State == ConnectionState.Open)
            {
                _connection.Close();
            }
            _connection?.Dispose();
        }
    }


}

