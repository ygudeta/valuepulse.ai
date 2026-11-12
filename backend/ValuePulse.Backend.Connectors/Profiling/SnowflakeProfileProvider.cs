using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;

public class SnowflakeProfileProvider : ISqlDialectProfileProvider
{
    public string QuoteIdentifier(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    private bool IsNumeric(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("int") || t.Contains("integer") || t.Contains("number") ||
               t.Contains("decimal") || t.Contains("numeric") || t.Contains("float") || t.Contains("double");
    }

    private bool IsString(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("char") || t.Contains("text") || t.Contains("string");
    }

    private bool IsUnsupported(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("object") || t.Contains("array") || t.Contains("variant") || t.Contains("geography") || t.Contains("binary");
    }

    public string GetSafeNumericCast(string columnName, string dataType)
    {
        var quotedName = QuoteIdentifier(columnName);
        var lowerType = dataType?.ToLowerInvariant() ?? "";

        if (IsNumeric(lowerType))
            return $"CAST({quotedName} AS DOUBLE)";

        if (lowerType.Contains("date") || lowerType.Contains("time"))
            return $"DATE_PART('epoch_second', {quotedName}::TIMESTAMP_NTZ)";

        return "NULL";
    }

    public string GetCastedMinExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS VARCHAR)";
        return $"CAST(MIN({QuoteIdentifier(columnName)}) AS VARCHAR)";
    }

    public string GetCastedMaxExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS VARCHAR)";
        return $"CAST(MAX({QuoteIdentifier(columnName)}) AS VARCHAR)";
    }

    public string GetDistinctCountExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS BIGINT)";
        return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS BIGINT)";
    }

    public string GetCastedAverageExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR)";
        return $"CAST(AVG({safeCastExpr}) AS VARCHAR)";
    }

    public string GetCastedStandardDeviationExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR)";
        return $"CAST(STDDEV_POP({safeCastExpr}) AS VARCHAR)";
    }

    public string GetCastedPercentileExpression(string safeCastExpr, double percentile)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR)";
        return $"CAST(PERCENTILE_CONT({percentile}) WITHIN GROUP (ORDER BY {safeCastExpr}) AS VARCHAR)";
    }

    public string GetCastedMinLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS INT)";
        return $"MIN(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedMaxLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS INT)";
        return $"MAX(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedAvgLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS DOUBLE)";
        return $"AVG(CAST(LENGTH({QuoteIdentifier(columnName)}) AS DOUBLE))";
    }

    public string GetQualifiedTableName(UnifiedTable table)
    {
        if (!string.IsNullOrEmpty(table.Database) && !string.IsNullOrEmpty(table.Schema))
            return $"{QuoteIdentifier(table.Database)}.{QuoteIdentifier(table.Schema)}.{QuoteIdentifier(table.Name)}";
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
        // Snowflake escapes single quotes with double single quotes
        var safeRegex = regexPattern.Replace("'", "''");

        return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND NOT REGEXP_LIKE({quotedCol}, '{safeRegex}') THEN 1 ELSE 0 END)";
    }
}