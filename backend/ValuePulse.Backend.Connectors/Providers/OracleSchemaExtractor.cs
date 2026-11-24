using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types; // Required for OracleDbType
using Polly;
using Polly.Retry;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;

namespace DatabaseSchemaExtractor.OracleModels
{
    // --- Model Classes for Oracle Schema ---

    public enum OracleConstraintType
    {
        PrimaryKey,
        ForeignKey,
        Unique,
        Check,
        Unknown
    }

    public class OracleObjectIdentifier
    {
        public string Name { get; set; }
        public string Owner { get; set; }

        public OracleObjectIdentifier(string name, string owner)
        {
            Name = name;
            Owner = owner?.ToUpperInvariant();
        }
    }

    public class OracleTableInfo : OracleObjectIdentifier
    {
        // Potentially add TableType if querying from ALL_OBJECTS or similar in the future
        // For now, GetTablesAsync queries ALL_TABLES, which are actual tables.
        public OracleTableInfo(string name, string owner) : base(name, owner) { }
    }

    public class OracleColumnInfo : OracleObjectIdentifier
    {
        public string TableName { get; }
        public int ColumnId { get; set; } // Ordinal position of the column
        public string DataType { get; set; }
        public long? MaxLengthBytes { get; set; } // DATA_LENGTH
        public long? MaxLengthChars { get; set; } // CHAR_LENGTH
        public int? NumericPrecision { get; set; } // DATA_PRECISION
        public int? NumericScale { get; set; } // DATA_SCALE
        public bool IsNullable { get; set; }
        public string DefaultValue { get; set; }
        public string FullDataType // Computed property
        {
            get
            {
                if (string.IsNullOrWhiteSpace(DataType)) return string.Empty;
                string type = DataType.ToUpperInvariant();
                switch (type)
                {
                    case "VARCHAR2":
                    case "NVARCHAR2":
                    case "CHAR":
                    case "NCHAR":
                        return $"{type}({MaxLengthChars ?? MaxLengthBytes})"; // Prefer CHAR_LENGTH if available
                    case "NUMBER":
                        if (NumericPrecision.HasValue && NumericScale.HasValue)
                        {
                            if (NumericPrecision == 0 && NumericScale == -127) // FLOAT representation
                                return "FLOAT"; // Or NUMBER if you prefer to show it as such
                            return $"NUMBER({NumericPrecision},{NumericScale})";
                        }
                        if (NumericPrecision.HasValue)
                        {
                            return $"NUMBER({NumericPrecision})";
                        }
                        return "NUMBER";
                    case "FLOAT": // Oracle FLOAT is NUMBER(38) or NUMBER depending on binary precision
                        return $"FLOAT({NumericPrecision ?? 38})"; // Precision for FLOAT is often in binary bits, not decimal digits
                    case "DATE":
                    case "TIMESTAMP":
                    case "BLOB":
                    case "CLOB":
                    case "NCLOB":
                    case "LONG":
                    case "RAW":
                    case "LONG RAW":
                        return type;
                    default:
                        if (type.StartsWith("TIMESTAMP")) return type; // Handles TIMESTAMP(6) WITH TIME ZONE etc.
                        return type;
                }
            }
        }


        public OracleColumnInfo(string name, string owner, string tableName) : base(name, owner)
        {
            TableName = tableName;
        }
    }

    public class OracleTableMetricsInfo : OracleObjectIdentifier
    {
        public long? RowCount { get; set; }
        public long? Blocks { get; set; } // Number of data blocks allocated
        public long? AverageRowLength { get; set; } // Average length of a row in bytes
        public DateTime? LastAnalyzed { get; set; }
        public decimal? SizeMB { get; set; } // Size of the table segment in MB
        public long? SizeBytes => SizeMB.HasValue ? (long)(SizeMB.Value * 1024 * 1024) : (long?)null;


        public OracleTableMetricsInfo(string name, string owner) : base(name, owner) { }
    }

    public class OracleConstraintInfo : OracleObjectIdentifier
    {
        public string TableName { get; }
        public OracleConstraintType Type { get; set; }
        public List<string> Columns { get; set; } = new List<string>();
        public string ReferencedTableOwner { get; set; } // For FK
        public string ReferencedTableName { get; set; } // For FK
        public string ReferencedConstraintName { get; set; } // For FK, name of the PK/UK in the referenced table
        public List<string> ReferencedColumns { get; set; } = new List<string>(); // For FK
        public string SearchCondition { get; set; } // For Check constraints
        public bool IsEnabled { get; set; }
        public bool IsDeferrable { get; set; }
        public bool IsInitiallyDeferred { get; set; }
        public string Validated { get; set; } // e.g. VALIDATED, NOT VALIDATED


        public OracleConstraintInfo(string name, string owner, string tableName) : base(name, owner)
        {
            TableName = tableName;
        }
    }

    public class OracleTableDetail
    {
        public OracleTableInfo TableInfo { get; set; }
        public List<OracleColumnInfo> Columns { get; set; } = new List<OracleColumnInfo>();
        public OracleTableMetricsInfo Metrics { get; set; }
        public List<OracleConstraintInfo> Constraints { get; set; } = new List<OracleConstraintInfo>();

        public OracleTableDetail(OracleTableInfo tableInfo)
        {
            TableInfo = tableInfo;
        }
    }

    public class OracleSchemaContents
    {
        public string Owner { get; }
        public List<OracleTableDetail> Tables { get; set; } = new List<OracleTableDetail>();

        public OracleSchemaContents(string owner)
        {
            Owner = owner?.ToUpperInvariant();
        }
    }
}

namespace DatabaseSchemaExtractor
{
    using DatabaseSchemaExtractor.OracleModels; // Using the models namespace
    using Oracle.EntityFrameworkCore.Storage.Internal;

    public class OracleSchemaExtractor : IDisposable
    {
        private readonly OracleConnection _connection;
        private readonly string _defaultOwner;

        public OracleSchemaExtractor(string connectionString, string defaultOwner)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentNullException(nameof(connectionString));
            if (string.IsNullOrWhiteSpace(defaultOwner)) // defaultOwner is the schema/user we are targeting
                throw new ArgumentNullException(nameof(defaultOwner));

            _connection = new OracleConnection(connectionString);
            _defaultOwner = defaultOwner.ToUpperInvariant();

            // Connection is opened on demand by EnsureOpenAsync and closed after each
            // public query operation to avoid holding pooled Oracle sessions for long periods.
        }

        // Transient Oracle error numbers that indicate a dropped network connection or
        // temporary instance unavailability (safe to retry with a fresh round-trip).
        private static readonly int[] TransientOracleErrors =
        {
            12570, 12571, 12537, 12560, 12609, // TNS / network packet failures
            3113, 3114, 3135,                   // end-of-channel / server closed connection
            1089, 1090, 1012,                   // instance shutdown / not available
            1033, 1034, 1041,                   // startup / init in progress
            2396, 28,                           // session killed / exceeded idle time
            4060, 4061, 4063, 4066, 4068,       // service / instance temporarily unavailable
            1013                                // user-requested cancel (CommandTimeout firing)
        };

        private static bool IsTransientOracleError(OracleException ex) =>
            Array.IndexOf(TransientOracleErrors, ex.Number) >= 0;

        /// <summary>
        /// Bounds how long a single query attempt may hang on a dead/unreachable network path
        /// before being cancelled and handed to the retry policy. Without this a dropped
        /// connection waits ~120s for the OS TCP timeout (ETIMEDOUT), making retries useless.
        /// </summary>
        private const int CommandTimeoutSeconds = 60;

        private static readonly AsyncRetryPolicy TransientRetryPolicy = Policy
            .Handle<OracleException>(IsTransientOracleError)
            .Or<TimeoutException>()
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt)));

        /// <summary>
        /// Ensures the underlying connection is open, reopening it if a transient
        /// network drop left it Closed/Broken before a retry.
        /// </summary>
        private async Task EnsureOpenAsync()
        {
            if (_connection.State == ConnectionState.Open) return;
            if (_connection.State == ConnectionState.Broken)
                await _connection.CloseAsync();
            await _connection.OpenAsync();
        }

        /// <summary>
        /// Returns the pooled connection immediately after each query so multiple
        /// concurrent extractors do not monopolize Oracle sessions.
        /// </summary>
        private async Task ReleaseConnectionAsync()
        {
            if (_connection?.State == ConnectionState.Open)
                await _connection.CloseAsync();
        }

        // Helper to safely get string, handling DBNull
        private string GetString(DbDataReader reader, int ordinal, string defaultValue = null) => reader.IsDBNull(ordinal) ? defaultValue : reader.GetString(ordinal);
        private int? GetNullableInt32(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? (int?)null : reader.GetInt32(ordinal);
        private long? GetNullableInt64(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? (long?)null : reader.GetInt64(ordinal);
        private decimal? GetNullableDecimal(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? (decimal?)null : reader.GetDecimal(ordinal);
        private DateTime? GetNullableDateTime(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? (DateTime?)null : reader.GetDateTime(ordinal);
        private bool GetBoolean(DbDataReader reader, int ordinal, string trueValue = "Y") => !reader.IsDBNull(ordinal) && reader.GetString(ordinal).Equals(trueValue, StringComparison.OrdinalIgnoreCase);


        private async Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string query, params OracleParameter[] parameters)
        {
            var results = new List<Dictionary<string, object>>();
            await TransientRetryPolicy.ExecuteAsync(async () =>
            {
                results.Clear();
                await EnsureOpenAsync();
                using (var command = new OracleCommand(query, _connection))
                {
                    command.BindByName = true;
                    command.CommandTimeout = CommandTimeoutSeconds;
                    if (parameters != null)
                    {
                        command.Parameters.AddRange(parameters);
                    }

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : SafeValue(reader, i);
                            }
                            results.Add(row);
                        }
                    }
                }
            });
            return results;
        }

        public async Task<List<OracleTableInfo>> GetTablesAsync(string owner = null)
        {
            try
            {
                string targetOwner = (owner ?? _defaultOwner).ToUpperInvariant();
                string query = @"
                SELECT TABLE_NAME, OWNER
                FROM ALL_TABLES
                WHERE OWNER = :owner
                ORDER BY TABLE_NAME";
                var parameters = new OracleParameter[] { new OracleParameter("owner", OracleDbType.Varchar2) { Value = targetOwner } };

                var queryResults = await ExecuteQueryAsync(query, parameters);
                return queryResults.Select(row => new OracleTableInfo(
                                                row["TABLE_NAME"]?.ToString(),
                                                row["OWNER"]?.ToString()))
                                   .ToList();
            }
            finally
            {
                await ReleaseConnectionAsync();
            }
        }

        public async Task<List<OracleColumnInfo>> GetColumnsAsync(string tableName, string owner = null)
        {
            try
            {
                string targetOwner = (owner ?? _defaultOwner).ToUpperInvariant();
                string query = @"
                SELECT
                    COLUMN_NAME, COLUMN_ID, DATA_TYPE, DATA_LENGTH, CHAR_LENGTH,
                    DATA_PRECISION, DATA_SCALE, NULLABLE, DATA_DEFAULT
                FROM ALL_TAB_COLUMNS
                WHERE OWNER = :owner AND TABLE_NAME = :tableName
                ORDER BY COLUMN_ID";
                var parameters = new OracleParameter[] {
                    new OracleParameter("owner", OracleDbType.Varchar2) { Value = targetOwner },
                    new OracleParameter("tableName", OracleDbType.Varchar2) { Value = tableName }
                };

                var queryResults = await ExecuteQueryAsync(query, parameters);
                var columns = new List<OracleColumnInfo>();
                foreach (var row in queryResults)
                {
                    columns.Add(new OracleColumnInfo(row["COLUMN_NAME"]?.ToString(), targetOwner, tableName)
                    {
                        ColumnId = Convert.ToInt32(row["COLUMN_ID"]),
                        DataType = row["DATA_TYPE"]?.ToString(),
                        MaxLengthBytes = row["DATA_LENGTH"] == DBNull.Value ? (long?)null : Convert.ToInt64(row["DATA_LENGTH"]),
                        MaxLengthChars = row["CHAR_LENGTH"] == DBNull.Value ? (long?)null : Convert.ToInt64(row["CHAR_LENGTH"]),
                        NumericPrecision = row["DATA_PRECISION"] == DBNull.Value ? (int?)null : Convert.ToInt32(row["DATA_PRECISION"]),
                        NumericScale = row["DATA_SCALE"] == DBNull.Value ? (int?)null : Convert.ToInt32(row["DATA_SCALE"]),
                        IsNullable = "Y".Equals(row["NULLABLE"]?.ToString(), StringComparison.OrdinalIgnoreCase),
                        DefaultValue = row["DATA_DEFAULT"]?.ToString()?.Trim()
                    });
                }
                return columns;
            }
            finally
            {
                await ReleaseConnectionAsync();
            }
        }

        public async Task<OracleTableMetricsInfo> GetTableMetricsAsync(string tableName, string owner = null)
        {
            try
            {
                string targetOwner = (owner ?? _defaultOwner).ToUpperInvariant();
                string query = @"
                SELECT NUM_ROWS, BLOCKS, AVG_ROW_LEN, LAST_ANALYZED
                FROM ALL_TABLES
                WHERE OWNER = :owner AND TABLE_NAME = :tableName";
                var parameters = new OracleParameter[] {
                    new OracleParameter("owner", OracleDbType.Varchar2) { Value = targetOwner },
                    new OracleParameter("tableName", OracleDbType.Varchar2) { Value = tableName }
                };

                var queryResults = await ExecuteQueryAsync(query, parameters);
                var metrics = new OracleTableMetricsInfo(tableName, targetOwner);

                if (queryResults.Any())
                {
                    var row = queryResults.First();
                    metrics.RowCount = row["NUM_ROWS"] == DBNull.Value ? (long?)null : Convert.ToInt64(row["NUM_ROWS"]);
                    metrics.Blocks = row["BLOCKS"] == DBNull.Value ? (long?)null : Convert.ToInt64(row["BLOCKS"]);
                    metrics.AverageRowLength = row["AVG_ROW_LEN"] == DBNull.Value ? (long?)null : Convert.ToInt64(row["AVG_ROW_LEN"]);
                    metrics.LastAnalyzed = row["LAST_ANALYZED"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(row["LAST_ANALYZED"]);
                }

                metrics.SizeMB = await GetTableSizeMBAsync(tableName, targetOwner);
                return metrics;
            }
            finally
            {
                await ReleaseConnectionAsync();
            }
        }

        private async Task<decimal?> GetTableSizeMBAsync(string tableName, string owner)
        {
            // DBA_SEGMENTS requires elevated privileges (SELECT_CATALOG_ROLE / DBA). Many cloud
            // Oracle users (e.g. AWS RDS master user) lack it and hit ORA-00942, which previously
            // threw out of GetTableMetricsAsync and silently skipped the whole table. Strategy:
            // try DBA_SEGMENTS first (covers other-owner tables), fall back to USER_SEGMENTS
            // (current user's tables, always readable), then degrade to null gracefully.
            const string dbaQuery = @"
                SELECT SUM(BYTES)/1024/1024 AS SIZE_MB
                FROM DBA_SEGMENTS
                WHERE OWNER = :owner AND SEGMENT_NAME = :tableName AND SEGMENT_TYPE = 'TABLE'";
            var dbaParams = new OracleParameter[] {
                 new OracleParameter("owner", OracleDbType.Varchar2) { Value = owner },
                 new OracleParameter("tableName", OracleDbType.Varchar2) { Value = tableName }
            };

            const string userQuery = @"
                SELECT SUM(BYTES)/1024/1024 AS SIZE_MB
                FROM USER_SEGMENTS
                WHERE SEGMENT_NAME = :tableName AND SEGMENT_TYPE = 'TABLE'";
            var userParams = new OracleParameter[] {
                 new OracleParameter("tableName", OracleDbType.Varchar2) { Value = tableName }
            };

            try
            {
                var sizeResult = await ExecuteQueryAsync(dbaQuery, dbaParams);
                if (sizeResult.Any() && sizeResult[0]["SIZE_MB"] != DBNull.Value)
                {
                    return Convert.ToDecimal(sizeResult[0]["SIZE_MB"]);
                }
                return null;
            }
            catch (OracleException ex) when (ex.Number == 942 || ex.Number == 1031) // table/view does not exist OR insufficient privileges
            {
                try
                {
                    var userResult = await ExecuteQueryAsync(userQuery, userParams);
                    if (userResult.Any() && userResult[0]["SIZE_MB"] != DBNull.Value)
                    {
                        return Convert.ToDecimal(userResult[0]["SIZE_MB"]);
                    }
                    return null;
                }
                catch
                {
                    return null;
                }
            }
        }

        public async Task<List<OracleConstraintInfo>> GetConstraintsAsync(string tableName, string owner = null)
        {
            string targetOwner = (owner ?? _defaultOwner).ToUpperInvariant();
            string query = @"
                SELECT
                    ac.CONSTRAINT_NAME, ac.CONSTRAINT_TYPE, acc.COLUMN_NAME, acc.POSITION,
                    ac.R_OWNER, ac.R_CONSTRAINT_NAME, rc.TABLE_NAME as REFERENCED_TABLE_NAME, rcc.COLUMN_NAME as REFERENCED_COLUMN_NAME,
                    ac.SEARCH_CONDITION, ac.STATUS, ac.DEFERRABLE, ac.DEFERRED, ac.VALIDATED
                FROM ALL_CONSTRAINTS ac
                JOIN ALL_CONS_COLUMNS acc ON ac.OWNER = acc.OWNER AND ac.CONSTRAINT_NAME = acc.CONSTRAINT_NAME AND ac.TABLE_NAME = acc.TABLE_NAME
                LEFT JOIN ALL_CONSTRAINTS rc ON ac.R_OWNER = rc.OWNER AND ac.R_CONSTRAINT_NAME = rc.CONSTRAINT_NAME
                LEFT JOIN ALL_CONS_COLUMNS rcc ON rc.OWNER = rcc.OWNER AND rc.CONSTRAINT_NAME = rcc.CONSTRAINT_NAME AND acc.POSITION = rcc.POSITION
                WHERE ac.OWNER = :owner AND ac.TABLE_NAME = :tableName
                ORDER BY ac.CONSTRAINT_NAME, acc.POSITION";

            var parameters = new OracleParameter[] {
                new OracleParameter("owner", OracleDbType.Varchar2) { Value = targetOwner },
                new OracleParameter("tableName", OracleDbType.Varchar2) { Value = tableName }
            };

            var tempConstraints = new Dictionary<string, OracleConstraintInfo>();
            try
            {
                await TransientRetryPolicy.ExecuteAsync(async () =>
                {
                    tempConstraints.Clear();
                    await EnsureOpenAsync();
                    using (var command = new OracleCommand(query, _connection))
                    {
                        command.BindByName = true;
                        command.CommandTimeout = CommandTimeoutSeconds;
                        command.Parameters.AddRange(parameters);
                        command.InitialLONGFetchSize = -1; // For SEARCH_CONDITION (LONG type)

                        using (var reader = await command.ExecuteReaderAsync())
                        {
                            while (await reader.ReadAsync())
                            {
                                string name = GetString(reader, reader.GetOrdinal("CONSTRAINT_NAME"));
                                if (string.IsNullOrEmpty(name)) continue;

                                if (!tempConstraints.TryGetValue(name, out var constraint))
                                {
                                    string typeCode = GetString(reader, reader.GetOrdinal("CONSTRAINT_TYPE"));
                                    constraint = new OracleConstraintInfo(name, targetOwner, tableName)
                                    {
                                        Type = typeCode switch
                                        {
                                            "P" => OracleConstraintType.PrimaryKey,
                                            "R" => OracleConstraintType.ForeignKey,
                                            "U" => OracleConstraintType.Unique,
                                            "C" => OracleConstraintType.Check,
                                            _ => OracleConstraintType.Unknown
                                        },
                                        ReferencedTableOwner = GetString(reader, reader.GetOrdinal("R_OWNER")),
                                        ReferencedTableName = GetString(reader, reader.GetOrdinal("REFERENCED_TABLE_NAME")),
                                        ReferencedConstraintName = GetString(reader, reader.GetOrdinal("R_CONSTRAINT_NAME")),
                                        SearchCondition = GetString(reader, reader.GetOrdinal("SEARCH_CONDITION")), // Fetched as string
                                        IsEnabled = "ENABLED".Equals(GetString(reader, reader.GetOrdinal("STATUS")), StringComparison.OrdinalIgnoreCase),
                                        IsDeferrable = "DEFERRABLE".Equals(GetString(reader, reader.GetOrdinal("DEFERRABLE")), StringComparison.OrdinalIgnoreCase),
                                        IsInitiallyDeferred = "DEFERRED".Equals(GetString(reader, reader.GetOrdinal("DEFERRED")), StringComparison.OrdinalIgnoreCase),
                                        Validated = GetString(reader, reader.GetOrdinal("VALIDATED"))
                                    };
                                    tempConstraints[name] = constraint;
                                }

                                string colName = GetString(reader, reader.GetOrdinal("COLUMN_NAME"));
                                if (!string.IsNullOrEmpty(colName) && !constraint.Columns.Contains(colName))
                                {
                                    constraint.Columns.Add(colName);
                                }

                                if (constraint.Type == OracleConstraintType.ForeignKey)
                                {
                                    string refColName = GetString(reader, reader.GetOrdinal("REFERENCED_COLUMN_NAME"));
                                    if (!string.IsNullOrEmpty(refColName) && !constraint.ReferencedColumns.Contains(refColName))
                                    {
                                        constraint.ReferencedColumns.Add(refColName);
                                    }
                                }
                            }
                        }
                    }
                });
                return tempConstraints.Values.ToList();
            }
            finally
            {
                await ReleaseConnectionAsync();
            }
        }

        public async Task<OracleSchemaContents> GetAllSchemaInfoAsync(string owner = null)
        {
            string targetOwner = (owner ?? _defaultOwner).ToUpperInvariant();
            var schemaContents = new OracleSchemaContents(targetOwner);
            var tables = await GetTablesAsync(targetOwner);

            foreach (var tableInfo in tables)
            {
                var tableDetail = new OracleTableDetail(tableInfo)
                {
                    Columns = await GetColumnsAsync(tableInfo.Name, targetOwner),
                    Metrics = await GetTableMetricsAsync(tableInfo.Name, targetOwner),
                    Constraints = await GetConstraintsAsync(tableInfo.Name, targetOwner)
                };
                schemaContents.Tables.Add(tableDetail);
            }
            return schemaContents;
        }

        
        public async Task<List<string>> GetAllOwnersAsync()
        {
            // Query ALL_TABLES instead of ALL_USERS: ALL_USERS returns every account (most empty),
            // which produced phantom schemas with zero tables. DISTINCT OWNER here yields only
            // schemas that actually own tables the connected user can see.
            var sql = @"SELECT DISTINCT OWNER AS USERNAME FROM ALL_TABLES ORDER BY OWNER";

            var queryResults = await ExecuteQueryAsync(sql);

            var allOwners = queryResults
                .Select(row => row.TryGetValue("USERNAME", out var val) ? val?.ToString().ToUpperInvariant() : null)
                .Where(name => !string.IsNullOrEmpty(name))
                .ToList();

            var systemSchemas = new HashSet<string>
            {
                "SYS", "SYSTEM", "SYSMAN", "OUTLN", "XDB", "DBSNMP", "ORDSYS", "ORDDATA",
                "ORDPLUGINS", "SI_INFORMTN_SCHEMA", "WMSYS", "OLAPSYS", "MDSYS", "CTXSYS",
                "DVSYS", "GGSYS", "AUDSYS", "APPQOSSYS", "OJVMSYS", "REMOTE_SCHEDULER_AGENT",
                "DVF", "ANONYMOUS", "EXFSYS", "LBACSYS", "WK_TEST", "WKPROXY", "WKSYS",
                "TSMSYS", "APEX_PUBLIC_USER", "FLOWS_FILES", "APEX_040000", "APEX_050000",
                "APEX_190200", "ORDADMIN", "SPATIAL_CSW_ADMIN_USR", "SPATIAL_WFS_ADMIN_USR",
                "PUBLIC"
            };

            var filteredOwners = allOwners
                .Where(owner => !systemSchemas.Contains(owner))
                .ToList();

            return filteredOwners;
        } 


        public void Dispose()
        {
            _connection?.Close(); // Ensure connection is closed before disposing
            _connection?.Dispose();
        }
    
        /// <summary>Oracle NUMBER beyond 28 digits (an average) read as OracleDecimal rounded to 28 digits, instead of throwing.</summary>
        private static object SafeValue(System.Data.Common.DbDataReader reader, int i)
        {
            try { return reader.GetValue(i); }
            catch (InvalidCastException) when (reader is Oracle.ManagedDataAccess.Client.OracleDataReader oracle)
            {
                return Oracle.ManagedDataAccess.Types.OracleDecimal.SetPrecision(oracle.GetOracleDecimal(i), 28).Value;
            }
        }
}
}
