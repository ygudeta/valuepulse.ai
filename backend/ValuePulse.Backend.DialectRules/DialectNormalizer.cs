namespace ValuePulse.Backend.DialectRules;

/// <summary>
/// Maps runtime / sqlglot dialect labels to keys used by <see cref="SqlDialectPromptRules.GetBaseRules"/>.
/// Aligns with profiling <c>GetProviderForKpiDialect</c> normalization where applicable.
/// </summary>
public static class DialectNormalizer
{
    /// <summary>Normalized keys: postgres, mysql, oracle, tsql, databricks, snowflake.</summary>
    public static string NormalizeForRules(string? dialect)
    {
        if (string.IsNullOrWhiteSpace(dialect))
            return "mysql";

        var d = dialect.Trim().ToLowerInvariant();
        return d switch
        {
            "postgresql" or "postgres" => "postgres",
            "oracledb" or "oracle" => "oracle",
            "sqlserver" or "sql server" or "mssql" or "tsql" => "tsql",
            "mysql" or "mariadb" => "mysql", // MariaDB reads and writes the MySQL dialect
            "clickhouse" => "clickhouse",
            "snowflake" => "snowflake",
            "databricks" or "spark" => "databricks",
            "bigquery" => "bigquery",
            _ => d
        };
    }
}
