using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    public interface ISqlDialectProfileProvider
    {
        string QuoteIdentifier(string name);
        string GetSafeNumericCast(string columnName, string dataType);
        string GetQualifiedTableName(UnifiedTable table);

        /// <summary>
        /// Read-only sample query (LIMIT/TOP/FETCH) for KPI regeneration; uses the same FQN rules as profiling.
        /// </summary>
        string BuildSampleRowsSelectSql(UnifiedTable table, int rowCount);

        // --- Provider is responsible for the full, casted expression ---
        string GetCastedMinExpression(string columnName, string dataType);
        string GetCastedMaxExpression(string columnName, string dataType);
        string GetCastedAverageExpression(string safeCastColumnName);
        string GetCastedStandardDeviationExpression(string safeCastColumnName);
        string GetCastedPercentileExpression(string safeCastExpr, double percentile);
        string GetCastedMinLengthExpression(string columnName, string dataType);
        string GetCastedMaxLengthExpression(string columnName, string dataType);
        string GetCastedAvgLengthExpression(string columnName, string dataType);
        string GetDistinctCountExpression(string columnName, string dataType);

        
        string GetRegexFailureCountExpression(string columnName, string regexPattern);
    }
}