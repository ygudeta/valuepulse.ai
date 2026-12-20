using System.Globalization;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.Providers;

/// <summary>Profiling SQL for ClickHouse: identifiers in backticks, every statistic returned as text or Int64/Float64.</summary>
public class ClickHouseProfileProvider : ISqlDialectProfileProvider
{
    public string QuoteIdentifier(string name) => "`" + name.Replace("\\", "\\\\").Replace("`", "\\`") + "`";

    private static string Base(string? type) => ColumnTypeNotes.ClickHouseBase(type).Type;

    private static bool IsNumeric(string t) =>
        t.StartsWith("Int", StringComparison.OrdinalIgnoreCase) || t.StartsWith("UInt", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("Float", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Decimal", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("Bool", StringComparison.OrdinalIgnoreCase);

    private static bool IsDateTime(string t) => t.StartsWith("Date", StringComparison.OrdinalIgnoreCase);

    private static bool IsString(string t) =>
        t.StartsWith("String", StringComparison.OrdinalIgnoreCase) || t.StartsWith("FixedString", StringComparison.OrdinalIgnoreCase);

    /// <summary>Arrays, maps, tuples, JSON and the like: no min/max/average, shown as text only.</summary>
    private static bool IsUnsupported(string t) =>
        t.StartsWith("Array", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Map", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("Tuple", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Nested", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("JSON", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Object", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("AggregateFunction", StringComparison.OrdinalIgnoreCase);

    private const string NullText = "CAST(NULL AS Nullable(String))";
    private const string NullInt = "CAST(NULL AS Nullable(Int64))";
    private const string NullFloat = "CAST(NULL AS Nullable(Float64))";

    public string GetSafeNumericCast(string columnName, string dataType)
    {
        var q = QuoteIdentifier(columnName);
        var t = Base(dataType);
        if (IsNumeric(t)) return $"toFloat64({q})";
        if (IsDateTime(t)) return $"toFloat64(toUnixTimestamp({q}))";
        return "NULL";
    }

    public string GetCastedMinExpression(string columnName, string dataType) =>
        IsUnsupported(Base(dataType)) ? NullText : $"toString(min({QuoteIdentifier(columnName)}))";

    public string GetCastedMaxExpression(string columnName, string dataType) =>
        IsUnsupported(Base(dataType)) ? NullText : $"toString(max({QuoteIdentifier(columnName)}))";

    public string GetDistinctCountExpression(string columnName, string dataType) =>
        IsUnsupported(Base(dataType)) ? NullInt : $"toInt64(uniqExact({QuoteIdentifier(columnName)}))";

    public string GetCastedAverageExpression(string safeCastExpr) =>
        safeCastExpr == "NULL" ? NullText : $"toString(avg({safeCastExpr}))";

    public string GetCastedStandardDeviationExpression(string safeCastExpr) =>
        safeCastExpr == "NULL" ? NullText : $"toString(stddevPop({safeCastExpr}))";

    public string GetCastedPercentileExpression(string safeCastExpr, double percentile) =>
        safeCastExpr == "NULL" ? NullText : $"toString(quantileExact({percentile.ToString("0.####", CultureInfo.InvariantCulture)})({safeCastExpr}))";

    // lengthUTF8 is UInt64: cast to Int64, or the UNION ALL with other columns' NULL (Nullable(Int64)) has no common type
    // (ClickHouse error 386 NO_COMMON_TYPE) and the whole profile fails
    public string GetCastedMinLengthExpression(string columnName, string dataType) =>
        IsString(Base(dataType)) ? $"toInt64(min(lengthUTF8({QuoteIdentifier(columnName)})))" : NullInt;

    public string GetCastedMaxLengthExpression(string columnName, string dataType) =>
        IsString(Base(dataType)) ? $"toInt64(max(lengthUTF8({QuoteIdentifier(columnName)})))" : NullInt;

    public string GetCastedAvgLengthExpression(string columnName, string dataType) =>
        IsString(Base(dataType)) ? $"avg(lengthUTF8({QuoteIdentifier(columnName)}))" : NullFloat;

    public string GetQualifiedTableName(UnifiedTable table) =>
        string.IsNullOrEmpty(table.Schema) ? QuoteIdentifier(table.Name) : $"{QuoteIdentifier(table.Schema)}.{QuoteIdentifier(table.Name)}";

    public string BuildSampleRowsSelectSql(UnifiedTable table, int rowCount)
    {
        var cols = SampleRowsSelectSqlHelper.SelectColumnsFromTable(this, table);
        return $"SELECT {cols} FROM {GetQualifiedTableName(table)} LIMIT {rowCount}";
    }

    public string GetRegexFailureCountExpression(string columnName, string regexPattern)
    {
        var q = QuoteIdentifier(columnName);
        var lit = "'" + regexPattern.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        return $"SUM(CASE WHEN {q} IS NOT NULL AND NOT match(toString({q}), {lit}) THEN 1 ELSE 0 END)";
    }
}
