using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.Profiling
{
    public class SqlServerProfileProvider : ISqlDialectProfileProvider
    {
        public string QuoteIdentifier(string name) => $"[{name.Replace("]", "]]")}]";

        private bool IsNumeric(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("int") || t.Contains("decimal") || t.Contains("numeric") ||
                   t.Contains("money") || t.Contains("float") || t.Contains("real");
        }

        private bool IsString(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("char") || t.Contains("text");
        }

        private bool IsUnsupported(string type)
        {
            var t = type.ToLowerInvariant();
            return t.Contains("xml") || t.Contains("geography") || t.Contains("geometry") ||
                   t.Contains("hierarchyid") || t.Contains("image") || t.Contains("binary");
        }

        public string GetSafeNumericCast(string columnName, string dataType)
        {
            var quotedName = QuoteIdentifier(columnName);
            var lowerType = dataType?.ToLowerInvariant() ?? "";

            if (IsNumeric(lowerType))
                return $"CAST({quotedName} AS FLOAT)";

            if (lowerType.Contains("date") || lowerType.Contains("time"))
                return $"CAST(DATEDIFF(second, '1970-01-01', {quotedName}) AS FLOAT)";

            return "NULL";
        }

        public string GetCastedMinExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS NVARCHAR(MAX))";
            return $"CAST(MIN({QuoteIdentifier(columnName)}) AS NVARCHAR(MAX))";
        }

        public string GetCastedMaxExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS NVARCHAR(MAX))";
            return $"CAST(MAX({QuoteIdentifier(columnName)}) AS NVARCHAR(MAX))";
        }

        public string GetDistinctCountExpression(string columnName, string dataType)
        {
            if (IsUnsupported(dataType ?? "")) return "CAST(NULL AS BIGINT)";
            return $"CAST(COUNT(DISTINCT {QuoteIdentifier(columnName)}) AS BIGINT)";
        }

        public string GetCastedAverageExpression(string safeCastExpr)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS NVARCHAR(MAX))";
            return $"CAST(AVG({safeCastExpr}) AS NVARCHAR(MAX))";
        }

        public string GetCastedStandardDeviationExpression(string safeCastExpr)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS NVARCHAR(MAX))";
            return $"CAST(STDEVP({safeCastExpr}) AS NVARCHAR(MAX))";
        }

        public string GetCastedPercentileExpression(string safeCastExpr, double percentile)
        {
            if (safeCastExpr == "NULL") return "CAST(NULL AS NVARCHAR(MAX))";
            return $"CAST(PERCENTILE_CONT({percentile}) WITHIN GROUP (ORDER BY {safeCastExpr}) OVER () AS NVARCHAR(MAX))";
        }

        public string GetCastedMinLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS INT)";
            return $"MIN(LEN({QuoteIdentifier(columnName)}))";
        }

        public string GetCastedMaxLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS INT)";
            return $"MAX(LEN({QuoteIdentifier(columnName)}))";
        }

        public string GetCastedAvgLengthExpression(string columnName, string dataType)
        {
            if (!IsString(dataType ?? "")) return "CAST(NULL AS FLOAT)";
            return $"AVG(CAST(LEN({QuoteIdentifier(columnName)}) AS FLOAT))";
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
            if (cols == "*")
                return $"SELECT TOP ({rowCount}) * FROM {fqn}";
            return $"SELECT TOP ({rowCount}) {cols} FROM {fqn}";
        }

        public string GetRegexFailureCountExpression(string columnName, string regexPattern)
        {
            // T-SQL does not support Regex natively. 
            // We return NULL so the query column exists but indicates no calculation was possible.
            return "CAST(NULL AS BIGINT)";
        }
    }
}