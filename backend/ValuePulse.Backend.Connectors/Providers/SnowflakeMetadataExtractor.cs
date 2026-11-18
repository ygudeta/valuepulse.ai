using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;
using Snowflake.Data.Client; // Needed for Snowflake ADO.NET provider
using ValuePulse.Backend.Connectors.Model.Common; // Assuming common models
using Microsoft.Extensions.Logging;
using System.Linq;

namespace ValuePulse.Backend.Connectors.Providers
{
    public class SnowflakeMetadataExtractor
    {
        private readonly string _connectionString;
        private readonly string _account;
        private readonly string _user;
        private readonly RSA _privateKey;
        private readonly ILogger<SnowflakeMetadataExtractor> _logger;

        public SnowflakeMetadataExtractor(
            string account,
            string user,
            string base64PrivateKey,
            ILogger<SnowflakeMetadataExtractor> logger)
        {
            _account = account;
            _user = user;
            _privateKey = LoadPrivateKeyFromBase64(base64PrivateKey);
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            string jwt = GenerateJwt();

            _connectionString = $"account={_account};user={_user};authenticator=snowflake_jwt;token={jwt};";
        }


        public SnowflakeMetadataExtractor(string connectionString)
        {
            _connectionString = connectionString;
        }

        public async Task TestConnectionAsync()
        {
            string jwt = GenerateJwt();

            var connectionString = $"account={_account};user={_user};authenticator=snowflake_jwt;token={jwt};";

            using var conn = new SnowflakeDbConnection { ConnectionString = connectionString };
            await conn.OpenAsync();

            Console.WriteLine("Connected to Snowflake with key pair auth.");
        }

        private string GenerateJwt()
        {
            var securityKey = new RsaSecurityKey(_privateKey);
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.RsaSha256);

            var now = DateTimeOffset.UtcNow;
            var jwtHandler = new JwtSecurityTokenHandler();

            var token = new JwtSecurityToken(
                issuer: _user,
                audience: $"{_account}.snowflakecomputing.com",
                notBefore: now.UtcDateTime,
                expires: now.AddMinutes(15).UtcDateTime,
                signingCredentials: credentials
            );

            return jwtHandler.WriteToken(token);
        }

        private RSA LoadPrivateKeyFromBase64(string base64Pkcs8)
        {
            byte[] privateKeyBytes = Convert.FromBase64String(base64Pkcs8);
            var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(privateKeyBytes, out _);
            return rsa;
        }

        private string EscapeIdentifier(string identifier)
        {
            return $"\"{identifier.Replace("\"", "\"\"")}\"";
        }

        private string EscapeLiteral(string literal)
        {
            return $"'{literal.Replace("'", "''")}'";
        }


        public async Task<List<string>> GetDatabasesAsync()
        {
            var list = new List<string>();
            var query = "SHOW DATABASES";

            try
            {
                using var conn = new SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();
                using var cmd = new SnowflakeDbCommand(conn, query);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    list.Add(reader.GetString(1)); // Database name is in second column
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to retrieve list of databases.");
                return new List<string>(); // Return empty list on failure
            }

            return list;
        }

        public async Task<List<string>> GetSchemasAsync(string databaseName)
        {
            var list = new List<string>();
            var query = $"SHOW SCHEMAS IN DATABASE {EscapeIdentifier(databaseName)}";

            try
            {
                using var conn = new SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();
                using var cmd = new SnowflakeDbCommand(conn, query);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var schema = reader.GetString(1); // Schema name in second column
                    // every database has INFORMATION_SCHEMA (Snowflake's own metadata views): not data to catalog
                    if (!string.Equals(schema, "INFORMATION_SCHEMA", StringComparison.OrdinalIgnoreCase)) list.Add(schema);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to retrieve schemas for database {DatabaseName}.", databaseName);
                return new List<string>(); // Return empty list on failure
            }

            return list;
        }

        public async Task<List<_SnowflakeTableInfo>> GetTablesAsync(string databaseName, string schemaName)
        {
            var list = new List<_SnowflakeTableInfo>();

            var query = $@"
            SELECT 
                TABLE_CATALOG,
                TABLE_SCHEMA,
                TABLE_NAME,
                TABLE_TYPE,
                ROW_COUNT,
                CREATED,
                COMMENT
            FROM {EscapeIdentifier(databaseName)}.INFORMATION_SCHEMA.TABLES
            WHERE TABLE_SCHEMA = {EscapeLiteral(schemaName)}
            ORDER BY TABLE_NAME;";

            try
            {
                using var conn = new SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();
                using var cmd = new SnowflakeDbCommand(conn, query);
                using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var rawCreated = reader.GetValue(5);
                    DateTime createdOn;

                    if (rawCreated == DBNull.Value)
                    {
                        createdOn = DateTime.MinValue;
                    }
                    else if (rawCreated is DateTimeOffset dto)
                    {
                        createdOn = dto.UtcDateTime;
                    }
                    else if (rawCreated is DateTime dt)
                    {
                        createdOn = dt;
                    }
                    else
                    {
                        createdOn = DateTime.MinValue; // fallback for unexpected type
                    }

                    var tableInfo = new _SnowflakeTableInfo
                    {
                        Database = reader.IsDBNull(0) ? null : reader.GetString(0),
                        Schema = reader.IsDBNull(1) ? null : reader.GetString(1),
                        Name = reader.IsDBNull(2) ? null : reader.GetString(2),
                        Kind = reader.IsDBNull(3) ? null : reader.GetString(3), // TABLE, VIEW, etc.
                        RowCount = reader.IsDBNull(4) ? 0 : reader.GetInt64(4),
                        CreatedOn = createdOn,
                        Bytes = 0, // Optional: populate via GetTableMetricsAsync if needed
                        Comment = reader.IsDBNull(6) ? null : reader.GetString(6)
                    };

                    list.Add(tableInfo);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to retrieve tables for {DatabaseName}.{SchemaName}.", databaseName, schemaName);
                return new List<_SnowflakeTableInfo>(); // Return empty list on failure
            }

            return list;
        }

        public async Task<List<_SnowflakeColumnInfo>> GetColumnsAsync(string databaseName, string schemaName, string tableName)
        {
            var list = new List<_SnowflakeColumnInfo>();
            var query = $"SHOW COLUMNS IN TABLE {EscapeIdentifier(databaseName)}.{EscapeIdentifier(schemaName)}.{EscapeIdentifier(tableName)}";

            try
            {
                using var conn = new SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();
                using var cmd = new SnowflakeDbCommand(conn, query);
                using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    list.Add(new _SnowflakeColumnInfo
                    {
                        Name = reader.GetString(2),          // Name is in 3rd column
                        DataType = reader.GetString(3),      // DataType 4th column
                        IsNullable = reader.GetString(4) == "Y",
                        IsPrimaryKey = reader.GetString(5) == "Y",
                        HasForeignKey = reader.GetString(6) == "Y"
                    });
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to retrieve columns for table {DatabaseName}.{SchemaName}.{TableName}.", databaseName, schemaName, tableName);
                return new List<_SnowflakeColumnInfo>(); // Return empty list on failure
            }

            return list;
        }

        public async Task<_SnowflakeTableMetrics?> GetTableMetricsAsync(string databaseName, string schemaName, string tableName)
        {
            var query = $@"
            SELECT
                t.TABLE_SCHEMA,
                t.TABLE_NAME,
                tsm.ACTIVE_BYTES + tsm.TIME_TRAVEL_BYTES + tsm.FAILSAFE_BYTES AS TOTAL_BYTES,
                t.ROW_COUNT,
                t.LAST_ALTERED
            FROM
                {EscapeIdentifier(databaseName)}.INFORMATION_SCHEMA.TABLES t
            LEFT JOIN
                {EscapeIdentifier(databaseName)}.INFORMATION_SCHEMA.TABLE_STORAGE_METRICS tsm
                ON t.TABLE_CATALOG = tsm.TABLE_CATALOG
                AND t.TABLE_SCHEMA = tsm.TABLE_SCHEMA
                AND t.TABLE_NAME = tsm.TABLE_NAME
            WHERE
                t.TABLE_SCHEMA = {EscapeLiteral(schemaName)}
                AND t.TABLE_NAME = {EscapeLiteral(tableName)}
                AND t.TABLE_CATALOG = {EscapeLiteral(databaseName)};";

            try
            {
                using var conn = new SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();
                using var cmd = new SnowflakeDbCommand(conn, query);
                using var reader = await cmd.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    var rawDate = reader.GetValue(4);
                    DateTime alteredDate;

                    if (rawDate == DBNull.Value)
                        alteredDate = DateTime.MinValue;
                    else if (rawDate is DateTimeOffset dto)
                        alteredDate = dto.UtcDateTime;
                    else if (rawDate is DateTime dt)
                        alteredDate = dt;
                    else
                        alteredDate = DateTime.MinValue;

                    return new _SnowflakeTableMetrics
                    {
                        Schema = reader.GetString(0),
                        Name = reader.GetString(1),
                        SizeInBytes = reader.IsDBNull(2) ? 0 : reader.GetInt64(2),
                        RowCount = reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
                        LastAltered = alteredDate
                    };
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to retrieve table metrics for {DatabaseName}.{SchemaName}.{TableName}.", databaseName, schemaName, tableName);
                return null; // Return null on failure
            }

            return null;
        }

        public async Task<List<_SnowflakeConstraint>> GetTableConstraintsAsync(
            string databaseName, string schemaName, string tableName)
        {
            var constraints = new List<_SnowflakeConstraint>();
            var query = @"
                SELECT
                    tc.CONSTRAINT_NAME, tc.CONSTRAINT_TYPE, tc.TABLE_SCHEMA, tc.TABLE_NAME,
                    kcu.COLUMN_NAME, rc.UNIQUE_CONSTRAINT_SCHEMA, rc.UNIQUE_CONSTRAINT_NAME,
                    ref_tc.TABLE_NAME AS REFERENCED_TABLE_NAME,
                    ref_kcu.COLUMN_NAME AS REFERENCED_COLUMN_NAME,
                    rc.MATCH_OPTION, rc.UPDATE_RULE, rc.DELETE_RULE
                FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
                JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                    ON tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
                   AND tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                LEFT JOIN INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc
                    ON tc.CONSTRAINT_SCHEMA = rc.CONSTRAINT_SCHEMA
                   AND tc.CONSTRAINT_NAME = rc.CONSTRAINT_NAME
                LEFT JOIN INFORMATION_SCHEMA.TABLE_CONSTRAINTS ref_tc
                    ON rc.UNIQUE_CONSTRAINT_SCHEMA = ref_tc.CONSTRAINT_SCHEMA
                   AND rc.UNIQUE_CONSTRAINT_NAME = ref_tc.CONSTRAINT_NAME
                LEFT JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE ref_kcu
                    ON rc.UNIQUE_CONSTRAINT_SCHEMA = ref_kcu.CONSTRAINT_SCHEMA
                   AND rc.UNIQUE_CONSTRAINT_NAME = ref_kcu.CONSTRAINT_NAME
                   AND kcu.ORDINAL_POSITION = ref_kcu.ORDINAL_POSITION
                WHERE tc.TABLE_SCHEMA = @schemaName
                  AND tc.TABLE_NAME = @tableName
                ORDER BY tc.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;";

            try
            {
                using var conn = new Snowflake.Data.Client.SnowflakeDbConnection(_connectionString);
                await conn.OpenAsync();

                using (var useDbCmd = conn.CreateCommand())
                {
                    useDbCmd.CommandText = $"USE DATABASE {EscapeIdentifier(databaseName)}";
                    await useDbCmd.ExecuteNonQueryAsync();
                }

                using var cmd = conn.CreateCommand();
                cmd.CommandText = query;

                cmd.Parameters.Add(new SnowflakeDbParameter { ParameterName = "schemaName", Value = schemaName });
                cmd.Parameters.Add(new SnowflakeDbParameter { ParameterName = "tableName", Value = tableName });

                using var reader = await cmd.ExecuteReaderAsync();
                var constraintMap = new Dictionary<string, _SnowflakeConstraint>();

                while (await reader.ReadAsync())
                {
                    var constraintName = reader.GetString(0);
                    if (!constraintMap.TryGetValue(constraintName, out var constraint))
                    {
                        constraint = new _SnowflakeConstraint
                        {
                            Name = constraintName,
                            Type = reader.GetString(1),
                            Schema = reader.GetString(2),
                            Table = reader.GetString(3),
                            Columns = new List<string>()
                        };
                        constraintMap[constraintName] = constraint;

                        if (constraint.Type == "FOREIGN KEY")
                        {
                            constraint.ForeignKeyDetails = new _SnowflakeForeignKeyDetails
                            {
                                UniqueConstraintSchema = reader.IsDBNull(5) ? null : reader.GetString(5),
                                UniqueConstraintName = reader.IsDBNull(6) ? null : reader.GetString(6),
                                ReferencedTable = reader.IsDBNull(7) ? null : reader.GetString(7),
                                MatchOption = reader.IsDBNull(9) ? null : reader.GetString(9),
                                UpdateRule = reader.IsDBNull(10) ? null : reader.GetString(10),
                                DeleteRule = reader.IsDBNull(11) ? null : reader.GetString(11),
                                ReferencedColumns = new List<string>()
                            };
                        }
                    }

                    constraint.Columns.Add(reader.GetString(4));
                    if (constraint.Type == "FOREIGN KEY" && !reader.IsDBNull(8))
                    {
                        constraint.ForeignKeyDetails.ReferencedColumns.Add(reader.GetString(8));
                    }
                }
                constraints = constraintMap.Values.ToList();
            }
            catch (SnowflakeDbException ex) when (ex.Message.Contains("does not exist or not authorized", StringComparison.OrdinalIgnoreCase))
            {
                _logger?.LogWarning(ex,
                    "Permission error accessing INFORMATION_SCHEMA for {db}.{schema}. This is likely fixable by running 'GRANT IMPORTED PRIVILEGES ON DATABASE {db} TO ROLE <your_role>;' in Snowflake.",
                    databaseName, schemaName);
                return new List<_SnowflakeConstraint>(); // Return empty list, don't crash
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to get constraints for {Database}.{Schema}.{Table}", databaseName, schemaName, tableName);
                return new List<_SnowflakeConstraint>(); // Return empty list on generic failure
            }

            return constraints;
        }
    }


    // Models

    public class _SnowflakeTableInfo
    {
        public DateTime CreatedOn { get; set; }
        public string Name { get; set; }
        public string Database { get; set; }
        public string Schema { get; set; }
        public string Kind { get; set; } // e.g., 'BASE TABLE', 'VIEW'
        public long Bytes { get; set; } // Table size in bytes (optional)
        public long RowCount { get; set; }
        public string Comment { get; set; }
    }

    public class _SnowflakeColumnInfo
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public bool IsNullable { get; set; }
        public bool IsPrimaryKey { get; set; }
        public bool HasForeignKey { get; set; }
    }

    public class _SnowflakeTableMetrics
    {
        public string Schema { get; set; }
        public string Name { get; set; }
        public long SizeInBytes { get; set; }
        public long RowCount { get; set; }
        public DateTime LastAltered { get; set; } // Represents freshness
    }

    public class _SnowflakeConstraint
    {
        public string Name { get; set; }
        public string Type { get; set; } // e.g., 'PRIMARY KEY', 'FOREIGN KEY', 'UNIQUE'
        public string Schema { get; set; }
        public string Table { get; set; }
        public List<string> Columns { get; set; } = new List<string>(); // Columns involved in this constraint
        public _SnowflakeForeignKeyDetails? ForeignKeyDetails { get; set; }
    }

    public class _SnowflakeForeignKeyDetails
    {
        public string? UniqueConstraintSchema { get; set; }
        public string? UniqueConstraintName { get; set; }
        public string? ReferencedTable { get; set; }
        public List<string> ReferencedColumns { get; set; } = new List<string>();
        public string? MatchOption { get; set; }
        public string? UpdateRule { get; set; }
        public string? DeleteRule { get; set; }
    }
}