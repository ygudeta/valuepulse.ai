namespace ValuePulse.Backend.Connectors.SqLGlot
{
    public static class SqlDialectMapper
    {
        private static readonly Dictionary<SqlDialect, string> _dialectToSqlGlot = new()
        {
            { SqlDialect.BigQuery, "bigquery" },
            { SqlDialect.ClickHouse, "clickhouse" },
            { SqlDialect.Databricks, "databricks" },
            { SqlDialect.Doris, "doris" },
            { SqlDialect.Drill, "drill" },
            { SqlDialect.DuckDB, "duckdb" },
            { SqlDialect.Hive, "hive" },
            { SqlDialect.MySQL, "mysql" },
            { SqlDialect.Oracle, "oracle" },
            { SqlDialect.Postgres, "postgres" },
            { SqlDialect.Presto, "presto" },
            { SqlDialect.Redshift, "redshift" },
            { SqlDialect.Snowflake, "snowflake" },
            { SqlDialect.Spark, "spark" },
            { SqlDialect.SQLite, "sqlite" },
            { SqlDialect.StarRocks, "starrocks" },
            { SqlDialect.Tableau, "tableau" },
            { SqlDialect.Teradata, "teradata" },
            { SqlDialect.Trino, "trino" },
            { SqlDialect.TSQL, "tsql" }
        };

        public static string ToSqlGlotString(this SqlDialect dialect)
        {
            return _dialectToSqlGlot[dialect];
        }

        

        public static SqlDialect? FromSqlGlotString(string sqlglotName)
        {
            foreach (var kvp in _dialectToSqlGlot)
            {
                if (kvp.Value.Equals(sqlglotName, StringComparison.OrdinalIgnoreCase))
                    return kvp.Key;
            }
            return null;
        }

        public static IEnumerable<string> AllSqlGlotStrings()
        {
            return _dialectToSqlGlot.Values;
        }

        public static IEnumerable<SqlDialect> AllDialects()
        {
            return _dialectToSqlGlot.Keys;
        }

        public static SqlDialect? MapPlatformToSqlDialect(string platform)
        {
            return platform?.ToLowerInvariant() switch
            {
                "postgresql" => SqlDialect.Postgres,
                "mysql" or "mariadb" => SqlDialect.MySQL, // sqlglot reads MariaDB as MySQL
                "clickhouse" => SqlDialect.ClickHouse,
                "oracledb" => SqlDialect.Oracle,
                "mssql" => SqlDialect.TSQL,
                "databricks" => SqlDialect.Databricks,
                "snowflake" => SqlDialect.Snowflake,
                "bigquery" => SqlDialect.BigQuery,
                _ => null
            };
        }

        public static string? MapPlatformToSqlDialectString(string platform)
        {
            return platform?.ToLowerInvariant() switch
            {
                "postgresql" => ToSqlGlotString(SqlDialect.Postgres),
                "mysql" or "mariadb" => ToSqlGlotString(SqlDialect.MySQL),
                "clickhouse" => ToSqlGlotString(SqlDialect.ClickHouse),
                "oracledb" => ToSqlGlotString(SqlDialect.Oracle),
                "mssql" => ToSqlGlotString(SqlDialect.TSQL),
                "databricks" => ToSqlGlotString(SqlDialect.Databricks),
                "snowflake" => ToSqlGlotString(SqlDialect.Snowflake),
                "bigquery" => ToSqlGlotString(SqlDialect.BigQuery),
                _ => null
            };
        }

        public static string GetLlmDialectPromptName(string platform)
        {
            return platform?.ToLowerInvariant() switch
            {
                "mssql" or "sqlserver" or "sql server" =>
                    "T-SQL / Microsoft SQL Server (ALWAYS use square brackets [ ] for identifiers. NEVER use backticks ` or double quotes).",

                "databricks" =>
                    "Databricks / Spark SQL (ALWAYS use backticks ` for table and column identifiers. NEVER use square brackets).",

                "mysql" =>
                    "MySQL (ALWAYS use backticks ` for table and column identifiers. NEVER use square brackets).",

                "mariadb" =>
                    "MariaDB (MySQL-compatible: ALWAYS use backticks ` for table and column identifiers. NEVER use square brackets. Read-only: SELECT only).",

                "clickhouse" =>
                    "ClickHouse (use backticks ` or double quotes \" for identifiers with spaces or reserved words. Types are case-sensitive: use toString(), toDate(), toFloat64() for casts; count distinct with uniqExact(); arrays with arrayJoin() or has(). Read-only: SELECT only, no semicolons, no SETTINGS clause).",

                "postgresql" or "postgres" =>
                    "PostgreSQL (Use standard SQL. Use double quotes \" for identifiers ONLY if escaping is strictly necessary).",

                "oracledb" or "oracle" =>
                    "Oracle DB (Use standard ANSI SQL. Use double quotes \" for identifiers ONLY if escaping is strictly necessary).",

                "snowflake" =>
                    "Snowflake (Use standard SQL. Identifiers are usually uppercase. Use double quotes \" ONLY if escaping is strictly necessary).",

                "bigquery" =>
                    "Google BigQuery (Use standard SQL. Use backticks ` for identifiers. Use STRUCT, ARRAY, UNNEST for nested types. LIMIT without OFFSET for pagination.)",

                _ => platform != null ? $"{platform} (Use standard ANSI SQL)" : "Standard ANSI SQL"
            };
        }

    }


    public enum SqlDialect
    {
        BigQuery,
        ClickHouse,
        Databricks,
        Doris,
        Drill,
        DuckDB,
        Hive,
        MySQL,
        Oracle,
        Postgres,
        Presto,
        Redshift,
        Snowflake,
        Spark,
        SQLite,
        StarRocks,
        Tableau,
        Teradata,
        Trino,
        TSQL
    }

}
