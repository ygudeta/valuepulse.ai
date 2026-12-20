namespace ValuePulse.Backend.Connectors.Profiling
{
    public class DialectProviderFactory
    {
        public ISqlDialectProfileProvider GetProvider(string dialect)
        {
            return dialect?.ToLowerInvariant() switch
            {
                "databricks" or "spark" => new DatabricksProfileProvider(),
                "postgres" or "postgresql" => new PostgresProfileProvider(),
                "sqlserver" or "mssql" or "tsql" => new SqlServerProfileProvider(),
                "snowflake" => new SnowflakeProfileProvider(),
                "bigquery" => new BigQueryProfileProvider(),
                "oracle" or "oracledb" => new OracleProfileProvider(),
                "mysql" or "mariadb" => new MySqlProfileProvider(),
                "clickhouse" => new ClickHouseProfileProvider(),
                _ => throw new NotSupportedException($"The SQL dialect '{dialect}' is not supported for profiling.")
            };
        }

        /// <summary>Maps sqlglot strings and legacy platform labels to a profiling provider.</summary>
        public ISqlDialectProfileProvider GetProviderForKpiDialect(string dialect)
        {
            if (string.IsNullOrWhiteSpace(dialect))
                throw new ArgumentException("Dialect is required.", nameof(dialect));
            var normalized = dialect.Trim().ToLowerInvariant() switch
            {
                "postgresql" => "postgres",
                "sqlserver" or "sql server" => "tsql",
                "oracledb" => "oracle",
                "bigquery" => "bigquery",
                var x => x
            };
            return GetProvider(normalized);
        }
    }
}