using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;

public class MySqlProfileProvider : ISqlDialectProfileProvider
{
    public string QuoteIdentifier(string name) => $"`{name.Replace("`", "``")}`";

    private bool IsNumeric(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("int") || t.Contains("decimal") || t.Contains("numeric") ||
               t.Contains("float") || t.Contains("double") || t.Contains("bit");
    }

    private bool IsString(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("char") || t.Contains("text") || t.Contains("enum") || t.Contains("set");
    }

    private bool IsUnsupported(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("json") || t.Contains("blob") || t.Contains("geometry") || t.Contains("binary");
    }

    public string GetSafeNumericCast(string columnName, string dataType)
    {
        var quotedName = QuoteIdentifier(columnName);
        var lowerType = dataType?.ToLowerInvariant() ?? "";

        if (IsNumeric(lowerType))
            return $"CAST({quotedName} AS DOUBLE)";

        if (lowerType.Contains("date") || lowerType.Contains("time"))
            return $"CAST(UNIX_TIMESTAMP({quotedName}) AS DOUBLE)";

        return "NULL";
    }

    public string GetCastedMinExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS CHAR)";
        return $"CAST(MIN({QuoteIdentifier(columnName)}) AS CHAR)";
    }

    public string GetCastedMaxExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS CHAR)";
        return $"CAST(MAX({QuoteIdentifier(columnName)}) AS CHAR)";
    }

    public string GetDistinctCountExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS BIGINT)";
        return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS BIGINT)";
    }

    public string GetCastedAverageExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS CHAR)";
        return $"CAST(AVG({safeCastExpr}) AS CHAR)";
    }

    public string GetCastedStandardDeviationExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS CHAR)";
        return $"CAST(STDDEV_POP({safeCastExpr}) AS CHAR)";
    }

    public string GetCastedPercentileExpression(string safeCastExpr, double percentile) => "CAST(NULL AS CHAR)";

    public string GetCastedMinLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS BIGINT)";
        return $"MIN(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedMaxLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS BIGINT)";
        return $"MAX(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedAvgLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS DOUBLE)";
        return $"AVG(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetQualifiedTableName(UnifiedTable table)
    {
        if (!string.IsNullOrEmpty(table.Schema))
            return $"{QuoteIdentifier(table.Schema)}.{QuoteIdentifier(table.Name)}";
        return QuoteIdentifier(table.Name);
    }

    public string BuildSampleRowsSelectSql(UnifiedTable table, int rowCount)
    {
        var fqn = GetQualifiedTableName(table);
        var cols = SampleRowsSelectSqlHelper.SelectColumnsFromTable(this, table);
        return $"SELECT {cols} FROM {fqn} LIMIT {rowCount}";
    }

    public string GetRegexFailureCountExpression(string columnName, string regexPattern)
    {
        var quotedCol = QuoteIdentifier(columnName);
        // MySQL and MariaDB read backslash escapes in '...' (default sql_mode): a pattern's own backslashes are doubled, or
        // \s would reach the regex engine as a plain "s" (and "alonso@example.test" would fail a format check)
        var safeRegex = regexPattern.Replace("\\", "\\\\").Replace("'", "\\'");

        return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND NOT ({quotedCol} REGEXP '{safeRegex}') THEN 1 ELSE 0 END)";
    }
}