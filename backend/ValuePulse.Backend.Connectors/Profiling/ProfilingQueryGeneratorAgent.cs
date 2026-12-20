using System.Linq;
using System.Text;
using System.Text.Json;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Models.Graph.DataQuality;

namespace ValuePulse.Backend.Connectors.AI
{
    public class ProfilingQueryGeneratorAgent
    {
        private readonly DialectProviderFactory _providerFactory;

        public ProfilingQueryGeneratorAgent(DialectProviderFactory providerFactory)
        {
            _providerFactory = providerFactory;
        }

        /// <param name="dialect">SqlGlot / profiling dialect string (e.g. <c>postgres</c>, <c>databricks</c>).</param>
        public string GenerateProfilingQuery(UnifiedTable table, string dialect, List<DQRuleVertex> activeRules)
        {
            var provider = _providerFactory.GetProvider(dialect);
            var quotedTableName = provider.GetQualifiedTableName(table);
            var sb = new StringBuilder();
            var dialectLower = NormalizeDialect(dialect);

            for (int i = 0; i < table.Columns.Count; i++)
            {
                var col = table.Columns[i];
                var safeCastExpr = provider.GetSafeNumericCast(col.Name, col.DataType);

                var colRules = activeRules
                    .Where(r => r.TargetName.Equals(col.Name, StringComparison.OrdinalIgnoreCase)
                             && !string.IsNullOrEmpty(r.ConfiguredConditionsJson))
                    .ToList();

                var customMetricsExpr = BuildCustomMetricsJsonExpression(provider, dialectLower, col, colRules, safeCastExpr);

                sb.AppendLine("SELECT");
                sb.AppendLine($"  '{col.Name.Replace("'", "''")}' AS column_name,");
                sb.AppendLine($"  CAST(COUNT(*) AS BIGINT) AS total_count,");
                sb.AppendLine($"  CAST(COUNT(*) - COUNT({provider.QuoteIdentifier(col.Name)}) AS BIGINT) AS null_count,");
                sb.AppendLine($"  {provider.GetDistinctCountExpression(col.Name, col.DataType)} AS distinct_count,");
                sb.AppendLine($"  {provider.GetCastedMinExpression(col.Name, col.DataType)} AS min_value,");
                sb.AppendLine($"  {provider.GetCastedMaxExpression(col.Name, col.DataType)} AS max_value,");
                sb.AppendLine($"  {provider.GetCastedAverageExpression(safeCastExpr)} AS avg_value,");
                sb.AppendLine($"  {provider.GetCastedStandardDeviationExpression(safeCastExpr)} AS stddev_value,");
                sb.AppendLine($"  {provider.GetCastedPercentileExpression(safeCastExpr, 0.25)} AS p25_value,");
                sb.AppendLine($"  {provider.GetCastedPercentileExpression(safeCastExpr, 0.50)} AS p50_value,");
                sb.AppendLine($"  {provider.GetCastedPercentileExpression(safeCastExpr, 0.75)} AS p75_value,");
                sb.AppendLine($"  {provider.GetCastedMinLengthExpression(col.Name, col.DataType)} AS min_length,");
                sb.AppendLine($"  {provider.GetCastedMaxLengthExpression(col.Name, col.DataType)} AS max_length,");
                sb.AppendLine($"  {provider.GetCastedAvgLengthExpression(col.Name, col.DataType)} AS avg_length,");
                sb.AppendLine($"  {customMetricsExpr} AS custom_metrics_json");

                sb.AppendLine($"FROM {quotedTableName}");

                if (i < table.Columns.Count - 1)
                    sb.AppendLine("UNION ALL");
            }

            return sb.ToString();
        }

        private static string NormalizeDialect(string? dialect)
        {
            if (string.IsNullOrWhiteSpace(dialect))
                return string.Empty;
            var d = dialect.Trim().ToLowerInvariant();
            return d switch
            {
                "postgresql" => "postgres",
                _ => d
            };
        }

        /// <summary>
        /// Failing-row counts the rules need, computed in the same pass: rows not matching a format, rows with a value
        /// outside the allowed list, rows outside a numeric range. Returned as one JSON object per column.
        /// </summary>
        private static string BuildCustomMetricsJsonExpression(
            ISqlDialectProfileProvider provider,
            string dialectLower,
            UnifiedColumn col,
            List<DQRuleVertex> colRules,
            string safeCastExpr)
        {
            if (colRules.Count == 0)
                return "'{}'";

            var quoted = provider.QuoteIdentifier(col.Name);
            var parts = new List<(string Key, string SqlExpr)>();
            foreach (var rule in colRules)
            {
                if (string.IsNullOrWhiteSpace(rule.Key)) continue;
                var type = (rule.RuleDefinitionId ?? "").ToLowerInvariant();
                using var doc = TryParse(rule.ConfiguredConditionsJson);
                var c = doc?.RootElement;

                if (type == "conformity")
                {
                    var regex = ExtractRegexFromRule(rule);
                    if (!string.IsNullOrEmpty(regex))
                    {
                        var sqlExpr = provider.GetRegexFailureCountExpression(col.Name, regex);
                        var wrapped = sqlExpr.Contains("CAST(NULL AS BIGINT)", StringComparison.OrdinalIgnoreCase)
                            ? "CAST(0 AS BIGINT)"
                            : $"COALESCE(({sqlExpr}), 0)";
                        parts.Add((rule.Key.Replace("'", "''"), wrapped));
                    }
                    var allowed = AllowedValues(c);
                    if (allowed.Count > 0)
                    {
                        var list = string.Join(", ", allowed.Select(v => $"'{v.Replace("'", "''")}'"));
                        parts.Add((rule.MetricKey("values"),
                            $"COALESCE(SUM(CASE WHEN {quoted} IS NOT NULL AND {StringCast(dialectLower, quoted)} NOT IN ({list}) THEN 1 ELSE 0 END), 0)"));
                    }
                }
                else if (type is "plausibility" or "accuracy")
                {
                    var min = Num(c, type == "accuracy" ? "minScore" : "minValue");
                    var max = Num(c, type == "accuracy" ? "maxScore" : "maxValue");
                    if (min == null && max == null) continue;
                    var tests = new List<string>();
                    if (min != null) tests.Add($"{safeCastExpr} < {min.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    if (max != null) tests.Add($"{safeCastExpr} > {max.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    parts.Add((rule.MetricKey("range"),
                        $"COALESCE(SUM(CASE WHEN {safeCastExpr} IS NOT NULL AND ({string.Join(" OR ", tests)}) THEN 1 ELSE 0 END), 0)"));
                }
            }

            if (parts.Count == 0)
                return "'{}'";

            return dialectLower switch
            {
                "databricks" or "spark" => BuildDatabricksJson(parts),
                "postgres" or "postgresql" => BuildPostgresJson(parts),
                "snowflake" => BuildSnowflakeJson(parts),
                "mysql" or "mariadb" => BuildMySqlJson(parts),
                "clickhouse" => BuildConcatJson(parts, "String", null),
                "oracle" or "oracledb" => BuildOracleJson(parts),
                // no JSON builder there (or keys that aren't identifiers): concatenate the object as text
                "tsql" or "mssql" or "sqlserver" => BuildConcatJson(parts, "VARCHAR(30)", "+"),
                "bigquery" => BuildConcatJson(parts, "STRING", null),
                _ => "'{}'"
            };
        }

        private static JsonDocument? TryParse(string? json)
        {
            try { return string.IsNullOrWhiteSpace(json) ? null : JsonDocument.Parse(json); } catch { return null; }
        }

        private static double? Num(JsonElement? c, string key)
        {
            if (c is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty(key, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        }

        /// <summary>Allowed values: a JSON array, or a comma-separated string.</summary>
        private static List<string> AllowedValues(JsonElement? c)
        {
            if (c is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty("allowedValues", out var v)) return new();
            var raw = v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())
                : (v.GetString() ?? "").Split(',');
            return raw.Select(x => x?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().Take(500).ToList();
        }

        private static string StringCast(string dialectLower, string expr) => dialectLower switch
        {
            "databricks" or "spark" or "bigquery" => $"CAST({expr} AS STRING)",
            "postgres" or "postgresql" => $"CAST({expr} AS TEXT)",
            "snowflake" => $"CAST({expr} AS VARCHAR)",
            "mysql" or "mariadb" => $"CAST({expr} AS CHAR)",
            "clickhouse" => $"toString({expr})",
            "oracle" or "oracledb" => $"TO_CHAR({expr})",
            "tsql" or "mssql" or "sqlserver" => $"CAST({expr} AS NVARCHAR(4000))",
            _ => expr
        };

        private static string BuildConcatJson(List<(string Key, string SqlExpr)> parts, string castType, string? plus)
        {
            var pieces = new List<string> { "'{'" };
            for (int i = 0; i < parts.Count; i++)
            {
                pieces.Add($"'{(i > 0 ? "," : "")}\"{parts[i].Key}\":'");
                pieces.Add($"CAST(COALESCE({parts[i].SqlExpr}, 0) AS {castType})");
            }
            pieces.Add("'}'");
            return plus != null ? $"({string.Join($" {plus} ", pieces)})" : $"CONCAT({string.Join(", ", pieces)})";
        }

        private static string BuildDatabricksJson(List<(string Key, string SqlExpr)> parts)
        {
            var structParts = new List<string>();
            foreach (var p in parts)
            {
                structParts.Add($"'{p.Key}'");
                structParts.Add(p.SqlExpr);
            }
            return $"TO_JSON(NAMED_STRUCT({string.Join(", ", structParts)}))";
        }

        private static string BuildPostgresJson(List<(string Key, string SqlExpr)> parts)
        {
            var args = new List<string>();
            foreach (var p in parts)
            {
                args.Add($"'{p.Key}'");
                args.Add(p.SqlExpr);
            }
            return $"COALESCE(json_build_object({string.Join(", ", args)})::text, '{{}}')";
        }

        private static string BuildSnowflakeJson(List<(string Key, string SqlExpr)> parts)
        {
            var args = new List<string>();
            foreach (var p in parts)
            {
                args.Add($"'{p.Key}'");
                args.Add(p.SqlExpr);
            }
            return $"TO_JSON(OBJECT_CONSTRUCT({string.Join(", ", args)}))";
        }

        private static string BuildMySqlJson(List<(string Key, string SqlExpr)> parts)
        {
            var args = new List<string>();
            foreach (var p in parts)
            {
                args.Add($"'{p.Key}'");
                args.Add(p.SqlExpr);
            }
            return $"CAST(JSON_OBJECT({string.Join(", ", args)}) AS CHAR)";
        }

        private static string BuildOracleJson(List<(string Key, string SqlExpr)> parts)
        {
            var args = string.Join(",", parts.Select(p => $"'{p.Key}' VALUE {p.SqlExpr}"));
            return $"(JSON_OBJECT({args} RETURNING VARCHAR2(4000)))";
        }

        private static string? ExtractRegexFromRule(DQRuleVertex rule)
        {
            try
            {
                using var doc = JsonDocument.Parse(rule.ConfiguredConditionsJson!);
                if (doc.RootElement.TryGetProperty("format", out var formatEl))
                    return formatEl.GetString();
            }
            catch { /* ignore */ }
            return null;
        }
    }
}
