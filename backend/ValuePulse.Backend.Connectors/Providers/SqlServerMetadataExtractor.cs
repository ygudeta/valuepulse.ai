using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace ValuePulse.Backend.Connectors.Providers
{
    public class SqlServerMetadataExtractor
    {
        private readonly string _connectionString;
        private readonly int _commandTimeout;

        public SqlServerMetadataExtractor(string connectionString, int commandTimeout = 300)
        {
            _connectionString = connectionString;
            _commandTimeout = commandTimeout;
        }

        /// <summary>
        /// Opens a connection and switches the session to READ UNCOMMITTED so the
        /// metadata scan does not block or be blocked by the live workload.
        /// </summary>
        private async Task<SqlConnection> OpenConnectionAsync(CancellationToken ct)
        {
            var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            using (var iso = new SqlCommand("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED", conn))
            {
                iso.CommandTimeout = _commandTimeout;
                await iso.ExecuteNonQueryAsync(ct);
            }
            return conn;
        }

        private SqlCommand CreateCommand(string query, SqlConnection conn)
        {
            return new SqlCommand(query, conn) { CommandTimeout = _commandTimeout };
        }

        /// <summary>
        /// Builds a parameterized "column IN (@s0,@s1,...)" filter. Returns null when
        /// no schemas are supplied (meaning: no filter).
        /// </summary>
        private static string BuildSchemaInClause(
            string column,
            IReadOnlyCollection<string> schemas,
            out List<SqlParameter> parameters)
        {
            parameters = new List<SqlParameter>();
            if (schemas == null || schemas.Count == 0)
            {
                return null;
            }

            var names = new List<string>(schemas.Count);
            int i = 0;
            foreach (var s in schemas)
            {
                var pName = $"@s{i++}";
                parameters.Add(new SqlParameter(pName, s ?? (object)DBNull.Value));
                names.Add(pName);
            }
            return $"{column} IN ({string.Join(", ", names)})";
        }

        private static void Attach(SqlCommand cmd, IEnumerable<SqlParameter> parameters)
        {
            if (parameters == null) return;
            foreach (var p in parameters)
            {
                cmd.Parameters.Add(p);
            }
        }

        public async Task<List<string>> GetSchemasAsync(CancellationToken ct = default)
        {
            var list = new List<string>();

            var query = @"
                    SELECT name
                    FROM sys.schemas
                    WHERE name NOT IN (
                            'guest',
                            'INFORMATION_SCHEMA',
                            'sys',
                            'db_accessadmin',
                            'db_backupoperator',
                            'db_datareader',
                            'db_datawriter',
                            'db_ddladmin',
                            'db_denydatareader',
                            'db_denydatawriter',
                            'db_owner',
                            'db_securityadmin'
                    )
                    AND principal_id IS NOT NULL
                    ORDER BY name";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(reader.GetString(0));
            }

            return list;
        }

        public async Task<List<SqlTableInfo>> GetTablesAsync(CancellationToken ct = default)
        {
            var list = new List<SqlTableInfo>();

            var query = @"
                            SELECT
                                s.name AS SchemaName,
                                t.name AS TableName,
                                SUM(CASE WHEN p.index_id IN (0,1) THEN p.rows ELSE 0 END) AS [RowCount],
                                t.create_date,
                                t.modify_date
                            FROM sys.tables t
                            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                            LEFT JOIN sys.partitions p ON p.object_id = t.object_id
                            GROUP BY s.name, t.name, t.create_date, t.modify_date
                            ORDER BY s.name, t.name;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlTableInfo
                {
                    Schema = reader.GetString(0),
                    Name = reader.GetString(1),
                    RowCount = reader.IsDBNull(2) ? 0 : reader.GetInt64(2),
                    CreatedAt = reader.GetDateTime(3),
                    LastModifiedAt = reader.GetDateTime(4)
                });
            }

            return list;
        }

        public async Task<List<SqlTableInfo>> GetTablesBySchemaAsync(string schemaName, CancellationToken ct = default)
        {
            var list = new List<SqlTableInfo>();

            var query = @"
                            SELECT
                                s.name AS SchemaName,
                                t.name AS TableName,
                                SUM(CASE WHEN p.index_id IN (0,1) THEN p.rows ELSE 0 END) AS [RowCount],
                                t.create_date,
                                t.modify_date
                            FROM sys.tables t
                            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                            LEFT JOIN sys.partitions p ON p.object_id = t.object_id
                            WHERE s.name = @SchemaName
                            GROUP BY s.name, t.name, t.create_date, t.modify_date
                            ORDER BY s.name, t.name;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            cmd.Parameters.AddWithValue("@SchemaName", schemaName);

            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlTableInfo
                {
                    Schema = reader.GetString(0),
                    Name = reader.GetString(1),
                    RowCount = reader.IsDBNull(2) ? 0 : reader.GetInt64(2),
                    CreatedAt = reader.GetDateTime(3),
                    LastModifiedAt = reader.GetDateTime(4)
                });
            }

            return list;
        }

        public async Task<List<SqlColumnInfo>> GetColumnsAsync(
            IReadOnlyCollection<string> schemas = null,
            CancellationToken ct = default)
        {
            var list = new List<SqlColumnInfo>();

            var whereClause = BuildSchemaInClause("TABLE_SCHEMA", schemas, out var schemaParams);

            var query = @"
            SELECT
                TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE,
                IS_NULLABLE, CHARACTER_MAXIMUM_LENGTH, COLUMN_DEFAULT
            FROM INFORMATION_SCHEMA.COLUMNS";

            if (whereClause != null)
            {
                query += " WHERE " + whereClause;
            }
            query += " ORDER BY TABLE_SCHEMA, TABLE_NAME, ORDINAL_POSITION;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            Attach(cmd, schemaParams);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlColumnInfo
                {
                    Schema = reader.GetString(0),
                    Table = reader.GetString(1),
                    Name = reader.GetString(2),
                    DataType = reader.GetString(3),
                    IsNullable = reader.GetString(4) == "YES",
                    MaxLength = reader.IsDBNull(5) ? null : (int?)reader.GetInt32(5),
                    DefaultValue = reader.IsDBNull(6) ? null : reader.GetString(6)
                });
            }

            return list;
        }

        public async Task<List<SqlPrimaryKeyInfo>> GetPrimaryKeysAsync(
            IReadOnlyCollection<string> schemas = null,
            CancellationToken ct = default)
        {
            var list = new List<SqlPrimaryKeyInfo>();

            var whereClause = BuildSchemaInClause("tc.TABLE_SCHEMA", schemas, out var schemaParams);

            var query = @"
            SELECT
                tc.TABLE_SCHEMA,
                tc.TABLE_NAME,
                kcu.COLUMN_NAME,
                tc.CONSTRAINT_NAME,
                kcu.ORDINAL_POSITION
            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
            JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
              ON tc.CONSTRAINT_CATALOG = kcu.CONSTRAINT_CATALOG
             AND tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
             AND tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
             AND tc.TABLE_SCHEMA = kcu.TABLE_SCHEMA
             AND tc.TABLE_NAME = kcu.TABLE_NAME
            WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'";

            if (whereClause != null)
            {
                query += " AND " + whereClause;
            }
            query += " ORDER BY tc.TABLE_SCHEMA, tc.TABLE_NAME, kcu.ORDINAL_POSITION;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            Attach(cmd, schemaParams);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlPrimaryKeyInfo
                {
                    Schema = reader.GetString(0),
                    Table = reader.GetString(1),
                    Column = reader.GetString(2),
                    ConstraintName = reader.GetString(3),
                    OrdinalPosition = reader.IsDBNull(4) ? 0 : reader.GetInt32(4)
                });
            }

            return list;
        }

        public async Task<List<SqlForeignKeyInfo>> GetForeignKeysAsync(
            IReadOnlyCollection<string> schemas = null,
            CancellationToken ct = default)
        {
            var list = new List<SqlForeignKeyInfo>();

            var whereClause = BuildSchemaInClause("sch1.name", schemas, out var schemaParams);

            var query = @"
            SELECT
                fk.name AS ForeignKey,
                sch1.name AS SchemaName,
                tab1.name AS TableName,
                col1.name AS ColumnName,
                sch2.name AS RefSchema,
                tab2.name AS RefTable,
                col2.name AS RefColumn,
                fkc.constraint_column_id AS Ordinal,
                fk.delete_referential_action_desc AS DeleteRule,
                fk.update_referential_action_desc AS UpdateRule,
                fk.is_disabled AS IsDisabled
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.tables tab1 ON fkc.parent_object_id = tab1.object_id
            INNER JOIN sys.schemas sch1 ON tab1.schema_id = sch1.schema_id
            INNER JOIN sys.columns col1 ON fkc.parent_object_id = col1.object_id AND fkc.parent_column_id = col1.column_id
            INNER JOIN sys.tables tab2 ON fkc.referenced_object_id = tab2.object_id
            INNER JOIN sys.schemas sch2 ON tab2.schema_id = sch2.schema_id
            INNER JOIN sys.columns col2 ON fkc.referenced_object_id = col2.object_id AND fkc.referenced_column_id = col2.column_id";

            if (whereClause != null)
            {
                query += " WHERE " + whereClause;
            }
            query += " ORDER BY sch1.name, tab1.name, fk.name, fkc.constraint_column_id;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            Attach(cmd, schemaParams);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlForeignKeyInfo
                {
                    ForeignKey = reader.GetString(0),
                    Schema = reader.GetString(1),
                    Table = reader.GetString(2),
                    Column = reader.GetString(3),
                    ReferencedSchema = reader.GetString(4),
                    ReferencedTable = reader.GetString(5),
                    ReferencedColumn = reader.GetString(6),
                    Ordinal = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                    DeleteRule = reader.IsDBNull(8) ? null : reader.GetString(8),
                    UpdateRule = reader.IsDBNull(9) ? null : reader.GetString(9),
                    IsDisabled = reader.IsDBNull(10) ? false : reader.GetBoolean(10)
                });
            }

            return list;
        }

        public async Task<List<SqlIndexInfo>> GetIndexesAsync(
            IReadOnlyCollection<string> schemas = null,
            CancellationToken ct = default)
        {
            var list = new List<SqlIndexInfo>();

            var whereClause = BuildSchemaInClause("sch.name", schemas, out var schemaParams);

            var query = @"
            SELECT
                sch.name AS SchemaName,
                tab.name AS TableName,
                ind.name AS IndexName,
                col.name AS ColumnName,
                ind.is_unique,
                ind.is_primary_key,
                ic.key_ordinal
            FROM sys.indexes ind
            INNER JOIN sys.index_columns ic ON ind.object_id = ic.object_id AND ind.index_id = ic.index_id
            INNER JOIN sys.columns col ON ic.object_id = col.object_id AND ic.column_id = col.column_id
            INNER JOIN sys.tables tab ON ind.object_id = tab.object_id
            INNER JOIN sys.schemas sch ON tab.schema_id = sch.schema_id
            WHERE ind.is_primary_key = 0 AND ind.is_disabled = 0";

            if (whereClause != null)
            {
                query += " AND " + whereClause;
            }
            query += " ORDER BY sch.name, tab.name, ind.name, ic.key_ordinal;";

            using var conn = await OpenConnectionAsync(ct);
            using var cmd = CreateCommand(query, conn);
            Attach(cmd, schemaParams);
            using var reader = await cmd.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                list.Add(new SqlIndexInfo
                {
                    Schema = reader.GetString(0),
                    Table = reader.GetString(1),
                    IndexName = reader.GetString(2),
                    Column = reader.GetString(3),
                    IsUnique = reader.GetBoolean(4),
                    IsPrimaryKey = reader.GetBoolean(5),
                    KeyOrdinal = reader.IsDBNull(6) ? 0 : reader.GetInt32(6)
                });
            }

            return list;
        }
    }

    public class SqlTableInfo
    {
        public string Schema { get; set; }
        public string Name { get; set; }
        public long RowCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime LastModifiedAt { get; set; }
    }

    public class SqlColumnInfo
    {
        public string Schema { get; set; }
        public string Table { get; set; }
        public string Name { get; set; }
        public string DataType { get; set; }
        public bool IsNullable { get; set; }
        public int? MaxLength { get; set; }
        public string DefaultValue { get; set; }
    }

    public class SqlPrimaryKeyInfo
    {
        public string Schema { get; set; }
        public string Table { get; set; }
        public string Column { get; set; }
        public string ConstraintName { get; set; }
        public int OrdinalPosition { get; set; }
    }

    public class SqlForeignKeyInfo
    {
        public string ForeignKey { get; set; }
        public string Schema { get; set; }
        public string Table { get; set; }
        public string Column { get; set; }
        public string ReferencedSchema { get; set; }
        public string ReferencedTable { get; set; }
        public string ReferencedColumn { get; set; }
        public int Ordinal { get; set; }
        public string DeleteRule { get; set; }
        public string UpdateRule { get; set; }
        public bool IsDisabled { get; set; }
    }

    public class SqlIndexInfo
    {
        public string Schema { get; set; }
        public string Table { get; set; }
        public string IndexName { get; set; }
        public string Column { get; set; }
        public bool IsUnique { get; set; }
        public bool IsPrimaryKey { get; set; }
        public int KeyOrdinal { get; set; }
    }
}
