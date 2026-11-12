using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    public class DatabricksProfileProvider : ISqlDialectProfileProvider
    {
        public string QuoteIdentifier(string name) => $"`{name.Replace("`", "``")}`";

        private bool IsNumeric(string type)
        {
            var t = type.ToLowerInvariant();
            // Spark SQL names: LONG (= BIGINT), SHORT (= SMALLINT), BYTE (= TINYINT) are numbers too
            return t.Contains("int") || t.Contains("double") || t.Contains("float") ||
                   t.Contains("decimal") || t.Contains("numeric") || t == "long" || t == "short" || t == "byte";
        }

        private bool IsString(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("string") || t.Contains("char") || t.Contains("text") || t.Contains("varchar");
        }

        private bool IsUnsupported(string type)
        {
            var t = type.ToLowerInvariant();
            return t.StartsWith("struct") || t.StartsWith("array") || t.StartsWith("map") || t.Contains("binary");
        }

        public string GetSafeNumericCast(string columnName, string dataType)
        {
            var quotedName = QuoteIdentifier(columnName);
            var lowerType = dataType?.ToLowerInvariant() ?? "";

            if (IsNumeric(lowerType))
                return $"CAST({quotedName} AS DOUBLE)";

            if (lowerType.Contains("date")) return $"UNIX_SECONDS(TO_TIMESTAMP({quotedName}))";
            if (lowerType.Contains("timestamp")) return $"UNIX_TIMESTAMP({quotedName})";

            return "NULL";
        }

        public string GetCastedMinExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS STRING)";
            return $"CAST(MIN({QuoteIdentifier(columnName)}) AS STRING)";
        }

        public string GetCastedMaxExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS STRING)";
            return $"CAST(MAX({QuoteIdentifier(columnName)}) AS STRING)";
        }

        public string GetDistinctCountExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS BIGINT)";
            return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS BIGINT)";
        }

        public string GetCastedAverageExpression(string safeCastExpr)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS STRING)";
            return $"CAST(AVG({safeCastExpr}) AS STRING)";
        }

        public string GetCastedStandardDeviationExpression(string safeCastExpr)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS STRING)";
            return $"CAST(STDDEV_POP({safeCastExpr}) AS STRING)";
        }

        public string GetCastedPercentileExpression(string safeCastExpr, double percentile)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS STRING)";
            return $"CAST(approx_percentile({safeCastExpr}, {percentile}) AS STRING)";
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
            // Databricks uses RLIKE (Java regex syntax)
            // We count 1 if it DOES NOT match the pattern
            var quotedCol = QuoteIdentifier(columnName);
            // Escape single quotes in the regex to prevent SQL injection issues
            var safeRegex = regexPattern.Replace("'", "\\'");

            return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND NOT {quotedCol} RLIKE '{safeRegex}' THEN 1 ELSE 0 END)";
        }
    }
}