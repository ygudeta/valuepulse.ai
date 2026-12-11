using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;

public class OracleProfileProvider : ISqlDialectProfileProvider
{
    public string QuoteIdentifier(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    private bool IsNumeric(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("number") || t.Contains("float") || t.Contains("integer") || t.Contains("real");
    }

    private bool IsString(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("char") || t.Contains("clob");
    }

    private bool IsUnsupported(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains("xml") || t.Contains("json") || t.Contains("blob") || t.Contains("bfile") || t.Contains("raw");
    }

    public string GetSafeNumericCast(string columnName, string dataType)
    {
        var quotedName = QuoteIdentifier(columnName);
        var lowerType = dataType?.ToLowerInvariant() ?? "";

        if (IsNumeric(lowerType))
            return $"TO_NUMBER({quotedName})";

        if (lowerType.Contains("date") || lowerType.Contains("timestamp"))
            return $"(CAST({quotedName} AS DATE) - DATE '1970-01-01') * 86400";

        return "NULL";
    }

    public string GetCastedMinExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS VARCHAR2(4000))";
        return $"CAST(MIN({QuoteIdentifier(columnName)}) AS VARCHAR2(4000))";
    }

    public string GetCastedMaxExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS VARCHAR2(4000))";
        return $"CAST(MAX({QuoteIdentifier(columnName)}) AS VARCHAR2(4000))";
    }

    public string GetDistinctCountExpression(string columnName, string dataType)
    {
        if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS NUMBER)";
        return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS NUMBER)";
    }

    public string GetCastedAverageExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR2(4000))";
        return $"CAST(AVG({safeCastExpr}) AS VARCHAR2(4000))";
    }

    public string GetCastedStandardDeviationExpression(string safeCastExpr)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR2(4000))";
        return $"CAST(STDDEV_POP({safeCastExpr}) AS VARCHAR2(4000))";
    }

    public string GetCastedPercentileExpression(string safeCastExpr, double percentile)
    {
        if (safeCastExpr == "NULL") return "CAST(NULL AS VARCHAR2(4000))";
        return $"CAST(PERCENTILE_CONT({percentile}) WITHIN GROUP (ORDER BY {safeCastExpr}) AS VARCHAR2(4000))";
    }

    public string GetCastedMinLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS NUMBER)";
        return $"MIN(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedMaxLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS NUMBER)";
        return $"MAX(LENGTH({QuoteIdentifier(columnName)}))";
    }

    public string GetCastedAvgLengthExpression(string columnName, string dataType)
    {
        if (!IsString(dataType ?? "")) return "CAST(NULL AS NUMBER)";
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
        return $"SELECT {cols} FROM {fqn} FETCH FIRST {rowCount} ROWS ONLY";
    }

    public string GetRegexFailureCountExpression(string columnName, string regexPattern)
    {
        var quotedCol = QuoteIdentifier(columnName);
        // Oracle escapes single quotes with double single quotes
        var safeRegex = regexPattern.Replace("'", "''");

        return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND NOT REGEXP_LIKE({quotedCol}, '{safeRegex}') THEN 1 ELSE 0 END)";
    }
}