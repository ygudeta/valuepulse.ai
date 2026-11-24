using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    public class PostgresProfileProvider : ISqlDialectProfileProvider
    {
        public string QuoteIdentifier(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

        private bool IsNumeric(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("int") || t.Contains("decimal") || t.Contains("numeric") ||
                   t.Contains("float") || t.Contains("double") || t.Contains("serial") ||
                   t.Contains("real") || t.Contains("money");
        }

        private bool IsString(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("char") || t.Contains("text") || t.Contains("name") || t.Contains("character");
        }

        private bool IsUnsupported(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("json") || t.Contains("xml") || t.EndsWith("[]") || t.Contains("bytea") || t.Contains("uuid");
        }

        public string GetSafeNumericCast(string columnName, string dataType)
        {
            var quotedName = QuoteIdentifier(columnName);
            var lowerType = dataType?.ToLowerInvariant() ?? "";

            if (IsNumeric(lowerType))
                return $"CAST({quotedName} AS DOUBLE PRECISION)";

            if (lowerType.Contains("date") || lowerType.Contains("timestamp"))
                return $"EXTRACT(EPOCH FROM {quotedName})";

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
            return $"CAST(percentile_cont({percentile}) WITHIN GROUP (ORDER BY {safeCastExpr}) AS VARCHAR)";
        }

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
            if (!IsString(dataType ?? "")) return "CAST(NULL AS DOUBLE PRECISION)";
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
            // Postgres standard escaping is double single quotes
            var safeRegex = regexPattern.Replace("'", "''");

            // '!~' means "does not match regular expression"
            return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND {quotedCol} !~ '{safeRegex}' THEN 1 ELSE 0 END)";
        }
    }
}