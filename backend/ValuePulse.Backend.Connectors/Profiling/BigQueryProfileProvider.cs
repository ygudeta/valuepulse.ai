using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    public class BigQueryProfileProvider : ISqlDialectProfileProvider
    {
        public string QuoteIdentifier(string name) => $"`{name.Replace("`", "``")}`";

        private bool IsNumeric(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("int") || t.Contains("float") || t.Contains("double") ||
                   t.Contains("decimal") || t.Contains("numeric") || t.Contains("bignumeric") ||
                   t.Contains("smallnumeric");
        }

        private bool IsString(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("string") || t.Contains("char") || t.Contains("text") || t.Contains("varchar");
        }

        private bool IsUnsupported(string type)
        {
            var t = type.ToLowerInvariant();
            return t.StartsWith("struct") || t.StartsWith("array") || t.StartsWith("map") ||
                   t.Contains("bytes") || t.Contains("geography") || t.Contains("json");
        }

        public string GetSafeNumericCast(string columnName, string dataType)
        {
            var quotedName = QuoteIdentifier(columnName);
            var lowerType = dataType?.ToLowerInvariant() ?? "";

            if (IsNumeric(lowerType))
                return $"CAST({quotedName} AS FLOAT64)";

            if (lowerType.Contains("date") || lowerType.Contains("timestamp"))
                return $"UNIX_SECONDS(CAST({quotedName} AS TIMESTAMP))";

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
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS INT64)";
            return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS INT64)";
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
            return $"CAST(PERCENTILE_CONT({safeCastExpr}, {percentile}) OVER () AS STRING)";
        }

        public string GetCastedMinLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS INT64)";
            return $"MIN(LENGTH({QuoteIdentifier(columnName)}))";
        }

        public string GetCastedMaxLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS INT64)";
            return $"MAX(LENGTH({QuoteIdentifier(columnName)}))";
        }

        public string GetCastedAvgLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS FLOAT64)";
            return $"AVG(CAST(LENGTH({QuoteIdentifier(columnName)}) AS FLOAT64))";
        }

        public string GetQualifiedTableName(UnifiedTable table)
        {
            if (!string.IsNullOrEmpty(table.Database) && !string.IsNullOrEmpty(table.Schema))
                return $"`{table.Database}`.`{table.Schema}`.`{table.Name}`";
            if (!string.IsNullOrEmpty(table.Schema))
                return $"`{table.Schema}`.`{table.Name}`";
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
            var safeRegex = regexPattern.Replace("'", "\\'");
            return $"SUM(CASE WHEN {quotedCol} IS NOT NULL AND NOT REGEXP_CONTAINS(CAST({quotedCol} AS STRING), r'{safeRegex}') THEN 1 ELSE 0 END)";
        }
    }
}
