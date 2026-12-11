using Microsoft.Data.SqlClient;
using Npgsql;
using Snowflake.Data.Client;
using System;
using System.Collections.Generic;
using System;
using System.Collections.Generic;
using System.Data.Common; // For DbConnection (base class)
using System.Data; // For CommandType

// Import namespaces for specific drivers
using Npgsql;
using Microsoft.Data.SqlClient;
using MySql.Data.MySqlClient;
using Oracle.ManagedDataAccess.Client; // For OracleConnection
using Snowflake.Data.Client;

namespace ValuePulse.Backend.Connectors.Model.Common
{ 
    public class DatabaseStatsCollector
    {
        /// <summary>
        /// Retrieves table statistics for PostgreSQL.
        /// </summary>
        /// <param name="connection">An open NpgsqlConnection.</param>
        /// <returns>A list of TableStats objects for PostgreSQL tables.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the connection is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if the connection is not open.</exception>
        /// <exception cref="NpgsqlException">Thrown if a database error occurs.</exception>
        public static List<TableStats> GetPostgresTableStats(NpgsqlConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("PostgreSQL connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for PostgreSQL stats
            // Fetches size, estimated rows (reltuples), live/dead tuples, last auto vacuum/analyze time
            var sql = @"
            SELECT
                c.relname AS TableName,
                n.nspname AS SchemaName,
                pg_relation_size(c.oid) AS TableSizeInBytes,
                -- reltuples is -1 until the table is first analyzed (PG14+); fall back to the live-tuple count
                -- instead of reporting -1 rows
                CASE WHEN c.reltuples >= 0 THEN c.reltuples::bigint ELSE s.n_live_tup END AS EstimatedRowCount,
                s.n_live_tup AS LiveRowCount,
                s.n_dead_tup AS DeadRowCount,
                GREATEST(s.last_autovacuum, s.last_autoanalyze) AS LastActivityTimestamp
            FROM
                pg_class c
            JOIN
                pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN
                pg_stat_user_tables s ON s.relid = c.oid
            WHERE
                c.relkind = 'r'
                AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            ORDER BY
                n.nspname, c.relname;";

            try
            {
                using (var cmd = new NpgsqlCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TableName"].ToString(),
                            SchemaName = reader["SchemaName"].ToString(),
                            TableSizeInBytes = reader["TableSizeInBytes"] != DBNull.Value ? Convert.ToInt64(reader["TableSizeInBytes"]) : (long?)null,
                            EstimatedRowCount = reader["EstimatedRowCount"] != DBNull.Value ? Convert.ToInt64(reader["EstimatedRowCount"]) : (long?)null,
                            LiveRowCount = reader["LiveRowCount"] != DBNull.Value ? Convert.ToInt64(reader["LiveRowCount"]) : (long?)null,
                            DeadRowCount = reader["DeadRowCount"] != DBNull.Value ? Convert.ToInt64(reader["DeadRowCount"]) : (long?)null,
                            LastActivityTimestamp = reader["LastActivityTimestamp"] != DBNull.Value ? reader.GetFieldValue<DateTime>("LastActivityTimestamp") : (DateTime?)null,
                            LastActivityDescription = "Last Auto Analyze/Vacuum"
                        });
                    }
                }
            }
            catch (NpgsqlException ex)
            {
                Console.Error.WriteLine($"Database error retrieving PostgreSQL stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving PostgreSQL stats: {ex.Message}");
                throw;
            }

            return statsList;
        }

        /// <summary>
        /// Retrieves table statistics for SQL Server.
        /// </summary>
        /// <param name="connection">An open SqlConnection.</param>
        /// <returns>A list of TableStats objects for SQL Server tables.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the connection is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if the connection is not open.</exception>
        /// <exception cref="SqlException">Thrown if a database error occurs.</exception>
        public static List<TableStats> GetSqlServerTableStats(SqlConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("SQL Server connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for SQL Server stats
            // Fetches size (sum of partition pages), estimated rows (sum of partition rows),
            // and max index update time (proxy for last DML).
            // Live/Dead rows are not directly available in system views.
            var sql = @"
            SELECT
                t.name AS TableName,
                s.name AS SchemaName,
                SUM(a.total_pages) * 8 * 1024 AS TableSizeInBytes,
                SUM(p.rows) AS EstimatedRowCount,
                (SELECT MAX(last_user_update) FROM sys.dm_db_index_usage_stats WHERE object_id = t.object_id AND database_id = DB_ID()) AS LastActivityTimestamp
            FROM
                sys.tables t
            INNER JOIN
                sys.schemas s ON t.schema_id = s.schema_id
            INNER JOIN
                sys.indexes i ON t.object_id = i.object_id
            INNER JOIN
                sys.partitions p ON i.object_id = p.object_id AND i.index_id = p.index_id
            INNER JOIN
                sys.allocation_units a ON p.partition_id = a.container_id
            WHERE
                t.is_ms_shipped = 0
            GROUP BY
                t.name, s.name, t.object_id
            ORDER BY
                s.name, t.name;";

            try
            {
                using (var cmd = new SqlCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TableName"].ToString(),
                            SchemaName = reader["SchemaName"].ToString(),
                            TableSizeInBytes = reader["TableSizeInBytes"] != DBNull.Value ? Convert.ToInt64(reader["TableSizeInBytes"]) : (long?)null,
                            EstimatedRowCount = reader["EstimatedRowCount"] != DBNull.Value ? Convert.ToInt64(reader["EstimatedRowCount"]) : (long?)null,
                            LiveRowCount = null, // Not directly available
                            DeadRowCount = null, // Not directly available
                            LastActivityTimestamp = reader["LastActivityTimestamp"] != DBNull.Value ? reader.GetFieldValue<DateTime>("LastActivityTimestamp") : (DateTime?)null,
                            LastActivityDescription = "Proxy via Max Index Update (Volatile)"
                        });
                    }
                }
            }
            catch (SqlException ex)
            {
                Console.Error.WriteLine($"Database error retrieving SQL Server stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving SQL Server stats: {ex.Message}");
                throw;
            }

            return statsList;
        }

        /// <summary>
        /// Retrieves table statistics for MySQL.
        /// </summary>
        /// <param name="connection">An open MySqlConnection.</param>
        /// <returns>A list of TableStats objects for MySQL tables.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the connection is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if the connection is not open.</exception>
        /// <exception cref="MySqlException">Thrown if a database error occurs.</exception>
        public static List<TableStats> GetMySqlTableStats(MySqlConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("MySQL connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for MySQL stats using information_schema
            // Fetches size (data + index length), estimated rows, and update time (proxy).
            // Live/Dead rows are not directly available.
            var sql = @"
            SELECT
                TABLE_NAME AS TableName,
                TABLE_SCHEMA AS SchemaName,
                (DATA_LENGTH + INDEX_LENGTH) AS TableSizeInBytes,
                TABLE_ROWS AS EstimatedRowCount,
                UPDATE_TIME AS LastActivityTimestamp
            FROM
                information_schema.tables
            WHERE
                TABLE_TYPE = 'BASE TABLE'
                AND TABLE_SCHEMA NOT IN ('mysql', 'information_schema', 'performance_schema', 'sys')
            ORDER BY
                TABLE_SCHEMA, TABLE_NAME;"
            ;

            try
            {
                using (var cmd = new MySqlCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TableName"].ToString(),
                            SchemaName = reader["SchemaName"].ToString(),
                            TableSizeInBytes = reader["TableSizeInBytes"] != DBNull.Value ? Convert.ToInt64(reader["TableSizeInBytes"]) : (long?)null,
                            EstimatedRowCount = reader["EstimatedRowCount"] != DBNull.Value ? Convert.ToInt64(reader["EstimatedRowCount"]) : (long?)null,
                            LiveRowCount = null, // Not directly available
                            DeadRowCount = null, // Not directly available
                            LastActivityTimestamp = reader["LastActivityTimestamp"] != DBNull.Value ? reader.GetFieldValue<DateTime>("LastActivityTimestamp") : (DateTime?)null,
                            LastActivityDescription = "Proxy via information_schema.tables.UPDATE_TIME"
                        });
                    }
                }
            }
            catch (MySqlException ex)
            {
                Console.Error.WriteLine($"Database error retrieving MySQL stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving MySQL stats: {ex.Message}");
                throw;
            }

            return statsList;
        }

        /// <summary>
        /// Retrieves table statistics for Oracle.
        /// </summary>
        /// <param name="connection">An open OracleConnection.</param>
        /// <returns>A list of TableStats objects for Oracle tables.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the connection is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if the connection is not open.</exception>
        /// <exception cref="OracleException">Thrown if a database error occurs.</exception>
        public static List<TableStats> GetOracleTableStats(OracleConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("Oracle connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for Oracle stats using ALL_TABLES, ALL_OBJECTS, and DBA_SEGMENTS (for size)
            // Fetches size (sum of segment bytes), estimated rows, and last DDL time.
            // Live/Dead rows are not directly available, and last update is DDL, not DML.
            var sql = @"
            SELECT
                t.TABLE_NAME AS TableName,
                t.OWNER AS SchemaName,
                (SELECT SUM(bytes) FROM DBA_SEGMENTS WHERE SEGMENT_NAME = t.TABLE_NAME AND OWNER = t.OWNER AND SEGMENT_TYPE IN ('TABLE', 'TABLE PARTITION', 'TABLE SUBPARTITION', 'INDEX', 'INDEX PARTITION', 'INDEX SUBPARTITION', 'LOB', 'LOB PARTITION', 'LOB SEGMENT', 'LOB SUBPARTITION')) AS TableSizeInBytes,
                t.NUM_ROWS AS EstimatedRowCount,
                o.LAST_DDL_TIME AS LastActivityTimestamp
            FROM
                ALL_TABLES t -- Use DBA_TABLES if permissions allow for all tables
            JOIN
                ALL_OBJECTS o ON t.OWNER = o.OWNER AND t.TABLE_NAME = o.OBJECT_NAME AND o.OBJECT_TYPE = 'TABLE'
            WHERE
                t.OWNER NOT IN ('SYS', 'SYSTEM', 'PUBLIC' /* add other system/sample schemas */)
            ORDER BY
                t.OWNER, t.TABLE_NAME";

            try
            {
                using (var cmd = new OracleCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TableName"].ToString(),
                            SchemaName = reader["SchemaName"].ToString(),
                            TableSizeInBytes = reader["TableSizeInBytes"] != DBNull.Value ? Convert.ToInt64(reader["TableSizeInBytes"]) : (long?)null,
                            EstimatedRowCount = reader["EstimatedRowCount"] != DBNull.Value ? Convert.ToInt64(reader["EstimatedRowCount"]) : (long?)null,
                            LiveRowCount = null, // Not directly available
                            DeadRowCount = null, // Not directly available
                            LastActivityTimestamp = reader["LastActivityTimestamp"] != DBNull.Value ? reader.GetFieldValue<DateTime>("LastActivityTimestamp") : (DateTime?)null,
                            LastActivityDescription = "Last DDL Change Time"
                        });
                    }
                }
            }
            catch (OracleException ex)
            {
                Console.Error.WriteLine($"Database error retrieving Oracle stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving Oracle stats: {ex.Message}");
                throw;
            }

            return statsList;
        }


        
        public static List<TableStats> GetRedshiftTableStats(NpgsqlConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("Redshift connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for Redshift stats using SVV_TABLE_INFO
            // Fetches size (in MB, converted), estimated rows.
            // Live/Dead rows and Last DML time are not readily available.
            var sql = @"
            SELECT
                ""table"" AS TableName,
                schema AS SchemaName,
                size * 1024 * 1024 AS TableSizeInBytes,
                row_count AS EstimatedRowCount
            FROM
                SVV_TABLE_INFO
            WHERE
                schema NOT IN ('pg_catalog', 'information_schema', 'pg_internal')
            ORDER BY
                schema, ""table"";";

            try
            {
                using (var cmd = new NpgsqlCommand(sql, connection))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TableName"].ToString(),
                            SchemaName = reader["SchemaName"].ToString(),
                            TableSizeInBytes = reader["TableSizeInBytes"] != DBNull.Value ? Convert.ToInt64(reader["TableSizeInBytes"]) : (long?)null,
                            EstimatedRowCount = reader["EstimatedRowCount"] != DBNull.Value ? Convert.ToInt64(reader["EstimatedRowCount"]) : (long?)null,
                            LiveRowCount = null, // Not applicable/available
                            DeadRowCount = null, // Not applicable/available
                            LastActivityTimestamp = null, // Not readily available
                            LastActivityDescription = "Row count & Size from SVV_TABLE_INFO (No Last DML time)"
                        });
                    }
                }
            }
            catch (NpgsqlException ex) // Catches NpgsqlException as it uses the Npgsql driver
            {
                Console.Error.WriteLine($"Database error retrieving Redshift stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving Redshift stats: {ex.Message}");
                throw;
            }

            return statsList;
        }


        /// <summary>
        /// Retrieves table statistics for Snowflake.
        /// </summary>
        /// <param name="connection">An open SnowflakeDbConnection.</param>
        /// <returns>A list of TableStats objects for Snowflake tables.</returns>
        /// <exception cref="ArgumentNullException">Thrown if the connection is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if the connection is not open.</exception>
        /// <exception cref="SnowflakeDbException">Thrown if a database error occurs.</exception>
        public static List<TableStats> GetSnowflakeTableStats(SnowflakeDbConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (connection.State != ConnectionState.Open) throw new InvalidOperationException("Snowflake connection is not open.");

            var statsList = new List<TableStats>();
            // SQL Query for Snowflake stats using ACCOUNT_USAGE.TABLES
            // Fetches size (bytes), row count, and last DML timestamp.
            // Live/Dead rows concept doesn't apply in the same way.
            // Requires ACCOUNT_USAGE role and note potential data latency.
            var sql = @"
            SELECT
                TABLE_NAME AS TableName,
                TABLE_SCHEMA AS SchemaName,
                BYTES AS TableSizeInBytes,
                ROW_COUNT AS EstimatedRowCount,
                LAST_DML AS LastActivityTimestamp
            FROM
                SNOWFLAKE.ACCOUNT_USAGE.TABLES
            WHERE
                DELETED IS NULL
                AND TABLE_CATALOG = CURRENT_DATABASE() -- Filter for the current database
                AND TABLE_SCHEMA NOT IN ('INFORMATION_SCHEMA', 'ACCOUNT_USAGE')
            ORDER BY
                TABLE_SCHEMA, TABLE_NAME;";

            try
            {
                using (var cmd = new SnowflakeDbCommand(connection, sql))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        statsList.Add(new TableStats
                        {
                            TableName = reader["TABLE_NAME"].ToString(),
                            SchemaName = reader["TABLE_SCHEMA"].ToString(),
                            TableSizeInBytes = reader["BYTES"] != DBNull.Value ? Convert.ToInt64(reader["BYTES"]) : (long?)null,
                            EstimatedRowCount = reader["ROW_COUNT"] != DBNull.Value ? Convert.ToInt64(reader["ROW_COUNT"]) : (long?)null,
                            LiveRowCount = null, // Not applicable/available
                            DeadRowCount = null, // Not applicable/available
                            LastActivityTimestamp = reader["LAST_DML"] != DBNull.Value ? reader.GetFieldValue<DateTime>("LAST_DML") : (DateTime?)null,
                            LastActivityDescription = "Last DML Change (from ACCOUNT_USAGE, potential latency)"
                        });
                    }
                }
            }
            catch (SnowflakeDbException ex)
            {
                Console.Error.WriteLine($"Database error retrieving Snowflake stats: {ex.Message}");
                throw;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"An unexpected error occurred retrieving Snowflake stats: {ex.Message}");
                throw;
            }

            return statsList;
        }
    } 
}
