using System.Text;
using System.Text.Json;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Builds each categorical column's value dictionary: the distinct stored values with row counts (read from the source
    /// database) and a drafted meaning per value. A person can certify or correct the meanings; certified ones are never
    /// overwritten. Sensitive, personal, identifier, date and high-cardinality columns get no dictionary, so no raw values
    /// of that kind are stored or sent to a model.
    /// </summary>
    public class ValueDictionaryService
    {
        private readonly ArangoGraphService _arango;
        private readonly AppDbContext _db;
        private readonly IServiceProvider _sp;
        private readonly OpenAIService _ai;
        private readonly ILogger<ValueDictionaryService> _logger;

        public ValueDictionaryService(ArangoGraphService arango, AppDbContext db, IServiceProvider sp, OpenAIService ai, ILogger<ValueDictionaryService> logger)
        {
            _arango = arango; _db = db; _sp = sp; _ai = ai; _logger = logger;
        }

        public sealed record TableResult(string Table, int Columns, int Dictionaries, int Meanings, List<string> Notes);

        /// <summary>Builds (or refreshes) the dictionaries for one table. <paramref name="draftMeanings"/>: ask the AI for
        /// meanings of values that have none yet (person-certified meanings are kept as they are).</summary>
        public async Task<TableResult> BuildForTableAsync(string tableKey, bool draftMeanings = true, long companyId = 0, CancellationToken ct = default)
        {
            var notes = new List<string>();
            var key = tableKey.StartsWith("Table/") ? tableKey[6..] : tableKey;
            var twc = await _arango.GetTableWithColumnsByIdAsync($"Table/{key}");
            if (twc?.Table == null) return new TableResult(key, 0, 0, 0, new() { "table not found" });
            var dbv = await _arango.GetDatabaseByTableIdAsync($"Table/{key}");
            if (dbv?.ConnectionId == null || !long.TryParse(dbv.ConnectionId, out var connId))
                return new TableResult(twc.Table.Name, 0, 0, 0, new() { "no connection" });
            var conn = await _db.Connections.FindAsync(new object[] { connId }, ct);
            if (conn == null) return new TableResult(twc.Table.Name, 0, 0, 0, new() { "connection missing" });

            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(conn.PlatformName?.ToLowerInvariant() ?? "") ?? "postgres";
            var tableSql = SqlIdentifierHelper.BuildQuotedFullName(twc.Table, dialect);
            var dicts = 0;
            var changed = new List<ColumnVertex>();

            foreach (var col in twc.Columns ?? new List<ColumnVertex>())
            {
                if (string.IsNullOrWhiteSpace(col.Name)) continue;
                var c = QuotedColumnFixer.QuoteIdentifier(col.Name, dialect);
                // Oracle cannot compare, group or count distinct large text (CLOB): read its first 400 characters as text
                if (DialectNormalizer.NormalizeForRules(dialect) == "oracle" && (col.DataType ?? "").Contains("clob", StringComparison.OrdinalIgnoreCase))
                    c = $"DBMS_LOB.SUBSTR({c}, 400, 1)";
                // 1. profile every column (sensitive ones: counts only, never their smallest/largest values)
                try
                {
                    col.DataProfile = await ProfileAsync(conn, tableSql, c, col, IsSensitive(col), key, dialect, ct);
                    changed.Add(col);
                }
                catch (Exception ex)
                {
                    notes.Add($"{col.Name} profile: {ex.Message[..Math.Min(100, ex.Message.Length)]}");
                }
                // 2. value dictionary for categorical, safe columns with few distinct values (quantities get a range, not a list)
                if (!IsCandidate(col)) continue;
                var distinct = col.DataProfile?.Distinct;
                if (IsNumericQuantity(col) && distinct is > 6)
                {
                    col.Values = null;
                    col.DistinctValues = (int?)distinct;
                    col.ValuesAt = DateTime.UtcNow;
                    if (!changed.Contains(col)) changed.Add(col);
                    continue;
                }
                if (distinct is 0 or > ColumnValueEntry.MaxValues)
                {
                    col.DistinctValues = (int?)distinct;
                    col.Values = null;
                    col.ValuesAt = DateTime.UtcNow;
                    if (!changed.Contains(col)) changed.Add(col);
                    continue;
                }
                try
                {
                    var rows = await QueryAsync(conn, $"SELECT {c} AS v, COUNT(*) AS n FROM {tableSql} WHERE {c} IS NOT NULL GROUP BY {c} ORDER BY COUNT(*) DESC",
                        ColumnValueEntry.MaxValues + 1, key, dialect, ct);
                    if (rows.Count == 0 || rows.Count > ColumnValueEntry.MaxValues)
                    {
                        col.DistinctValues = rows.Count;
                        col.Values = null;
                        col.ValuesAt = DateTime.UtcNow;
                        if (!changed.Contains(col)) changed.Add(col);
                        continue;
                    }
                    var previous = (col.Values ?? new()).ToDictionary(v => v.Value ?? "", v => v);
                    col.Values = rows.Select(r =>
                    {
                        var value = r.Count > 0 ? Convert.ToString(r[0], System.Globalization.CultureInfo.InvariantCulture) : null;
                        var count = r.Count > 1 && long.TryParse(Convert.ToString(r[1], System.Globalization.CultureInfo.InvariantCulture), out var n) ? n : 0;
                        var entry = new ColumnValueEntry { Value = value, Count = count };
                        // keep meanings already drafted or certified for values that are still there
                        if (value != null && previous.TryGetValue(value, out var old))
                            (entry.Meaning, entry.MeaningBy, entry.MeaningByName, entry.MeaningAt) = (old.Meaning, old.MeaningBy, old.MeaningByName, old.MeaningAt);
                        return entry;
                    }).ToList();
                    col.DistinctValues = rows.Count;
                    col.ValuesAt = DateTime.UtcNow;
                    if (!changed.Contains(col)) changed.Add(col);
                    dicts++;
                }
                catch (Exception ex)
                {
                    notes.Add($"{col.Name}: {ex.Message[..Math.Min(120, ex.Message.Length)]}");
                }
            }

            var meanings = 0;
            if (draftMeanings)
            {
                var needing = changed.Where(c => c.Values?.Any(v => string.IsNullOrWhiteSpace(v.Meaning) && v.MeaningBy != "person") == true).ToList();
                if (needing.Count > 0)
                {
                    try { meanings = await DraftMeaningsAsync(twc.Table, needing, companyId, ct); }
                    catch (Exception ex) { notes.Add("meanings: " + ex.Message[..Math.Min(160, ex.Message.Length)]); }
                }
            }

            var facts = 0;
            if (draftMeanings)
            {
                try { facts = await DraftFactsAsync(twc.Table, twc.Columns ?? new(), companyId, ct); }
                catch (Exception ex) { notes.Add("facts: " + ex.Message[..Math.Min(160, ex.Message.Length)]); }
                foreach (var col in (twc.Columns ?? new()).Where(c => c.Facts != null && !changed.Contains(c))) changed.Add(col);
            }
            if (facts > 0) notes.Add($"{facts} column facts drafted");

            foreach (var col in changed)
            {
                var patch = new Dictionary<string, object>
                {
                    ["values"] = (object?)col.Values ?? new List<ColumnValueEntry>(),
                    ["distinctValues"] = col.DistinctValues ?? (int?)col.DataProfile?.Distinct ?? 0,
                    ["valuesAt"] = col.ValuesAt ?? DateTime.UtcNow,
                };
                if (col.DataProfile != null) patch["dataProfile"] = col.DataProfile;
                if (col.Facts != null) patch["facts"] = col.Facts;
                await _arango.UpdateVertexAsync(col.Id, patch);
            }
            return new TableResult(twc.Table.Name, twc.Columns?.Count ?? 0, dicts, meanings, notes);
        }

        internal static bool IsNumericQuantity(ColumnVertex col)
        {
            var t = (col.DataType ?? "").ToLowerInvariant();
            var numeric = new[] { "int", "long", "double", "float", "decimal", "numeric", "real", "number", "money" }.Any(t.Contains);
            if (!numeric) return false;
            var kind = ClassificationTaxonomy.KindFor(col.Classification, col.SemanticProfile?.PrimaryRole)?.ToLowerInvariant() ?? "";
            return kind == "measure" || !string.IsNullOrWhiteSpace(col.Classification?.Unit);
        }

        /// <summary>
        /// Drafts each column's structured facts in one call per table: a short label and, only when it changes how to
        /// query, a rule of use. Built from observed profile, values and keys; facts a person confirmed are kept.
        /// </summary>
        private async Task<int> DraftFactsAsync(TableVertex table, List<ColumnVertex> cols, long companyId, CancellationToken ct)
        {
            var todo = cols.Where(c => !string.IsNullOrWhiteSpace(c.Name) && c.Facts?.By != "person").ToList();
            if (todo.Count == 0) return 0;
            var sb = new StringBuilder();
            sb.AppendLine($"Table `{table.FullName ?? table.Name}`{(string.IsNullOrWhiteSpace(table.Summary) ? "" : $": {table.Summary}")}");
            sb.AppendLine();
            sb.AppendLine("For each column write:");
            sb.AppendLine("- label: what it is in at most 6 words (no 'The ...' sentence), e.g. 'operational state', 'total passenger seats'.");
            sb.AppendLine("- rule: ONLY if it changes how a query should use the column, at most 20 words; otherwise an empty string. Examples:");
            sb.AppendLine("  scale or range meaning ('0-100 rating, higher = better'), what zero or empty means ('0 = no business cabin, not missing'),");
            sb.AppendLine("  comparison direction ('earlier date = older'), how it derives from other columns when the names and values show it");
            sb.AppendLine("  (mark it 'appears to'), or that every row shares one value ('all rows synthetic'). Never restate the label.");
            sb.AppendLine("Use only the evidence shown (observed facts, values, keys); never invent business meaning.");
            sb.AppendLine();
            foreach (var c in todo)
            {
                sb.AppendLine($"Column `{c.Name}` ({c.DataType}){(c.IsPrimaryKey ? " primary key" : "")}{(c.IsForeignKey ? $" references {c.ReferencedTable}" : "")}: {c.Description ?? ""}");
                var obs = ValuePulse.Backend.Connectors.AI.SemanticDiscoveryAgent.ObservedLine(c);
                if (obs != null) sb.AppendLine("  observed: " + obs);
                if (c.Values is { Count: > 0 } v)
                    sb.AppendLine("  values: " + string.Join("; ", v.Take(10).Select(x => $"'{x.Value}' ({x.Count}){(string.IsNullOrWhiteSpace(x.Meaning) ? "" : " = " + x.Meaning)}")));
            }
            sb.AppendLine();
            sb.AppendLine("Return JSON only: {\"columns\": [{\"column\": \"<name>\", \"label\": \"...\", \"rule\": \"...\"}]}");
            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = companyId > 0 ? companyId : null, ComponentId = "column-facts-agent", ComponentName = "Column Facts Agent", TierKey = "tier2"
            }, ct);
            var json = raw.Trim(); var s0 = json.IndexOf('{'); var e0 = json.LastIndexOf('}');
            if (s0 < 0 || e0 <= s0) return 0;
            using var doc = JsonDocument.Parse(json[s0..(e0 + 1)]);
            var n = 0;
            foreach (var item in doc.RootElement.GetProperty("columns").EnumerateArray())
            {
                var name = item.TryGetProperty("column", out var cn) ? cn.GetString() : null;
                var col = todo.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (col == null) continue;
                string? Get(string k) => item.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString()?.Trim() : null;
                var label = Get("label"); var rule = Get("rule");
                if (string.IsNullOrWhiteSpace(label)) continue;
                col.Facts = new ColumnFacts { Label = label, Rule = string.IsNullOrWhiteSpace(rule) ? null : rule, By = "ai", At = DateTime.UtcNow };
                n++;
            }
            return n;
        }

        internal static bool IsSensitive(ColumnVertex col)
        {
            var sens = (col.Classification?.Sensitivity ?? col.Sensitivity ?? "").ToLowerInvariant();
            return col.SemanticProfile?.IsPII == true || sens is "confidential" or "restricted";
        }

        /// <summary>Counts, range and text format of one column; falls back step by step for types that cannot be
        /// compared (large text, binary) so every column gets at least its row and null counts.</summary>
        private async Task<ColumnDataProfile> ProfileAsync(ConnectionDB conn, string tableSql, string c, ColumnVertex col, bool sensitive,
            string key, string dialect, CancellationToken ct)
        {
            var attempts = sensitive
                ? new[] { $"SELECT COUNT(*) AS r, COUNT({c}) AS nn, COUNT(DISTINCT {c}) AS d FROM {tableSql}", $"SELECT COUNT(*) AS r, COUNT({c}) AS nn FROM {tableSql}" }
                : new[]
                {
                    $"SELECT COUNT(*) AS r, COUNT({c}) AS nn, COUNT(DISTINCT {c}) AS d, MIN({c}) AS mn, MAX({c}) AS mx FROM {tableSql}",
                    $"SELECT COUNT(*) AS r, COUNT({c}) AS nn, COUNT(DISTINCT {c}) AS d FROM {tableSql}",
                    $"SELECT COUNT(*) AS r, COUNT({c}) AS nn FROM {tableSql}",
                };
            Exception? last = null;
            foreach (var sql in attempts)
            {
                try
                {
                    var rows = await QueryAsync(conn, sql, 1, key, dialect, ct);
                    if (rows.Count == 0) continue;
                    var r = rows[0];
                    string? At(int i) => r.Count > i ? Convert.ToString(r[i], System.Globalization.CultureInfo.InvariantCulture) : null;
                    long? L(int i) => long.TryParse(At(i), out var v) ? v : null;
                    var p = new ColumnDataProfile { Rows = L(0), NonNull = L(1), Distinct = L(2), ProfiledAt = DateTime.UtcNow };
                    if (p.Rows is > 0 && p.NonNull != null) p.EmptyPct = Math.Round(100.0 * (p.Rows.Value - p.NonNull.Value) / p.Rows.Value, 1);
                    if (r.Count > 4)
                    {
                        p.Min = Clip(At(3)); p.Max = Clip(At(4));
                        p.Format = DetectFormat(p.Min, p.Max, col.DataType);
                    }
                    return p;
                }
                catch (Exception ex) { last = ex; }
            }
            throw last ?? new InvalidOperationException("profile query returned no rows");
        }

        private static string? Clip(string? v) => v == null ? null : v.Length <= 60 ? v : v[..60] + "...";

        /// <summary>Text pattern of dates and codes stored as text, read from the smallest and largest values.</summary>
        internal static string? DetectFormat(string? min, string? max, string? dataType)
        {
            var t = (dataType ?? "").ToLowerInvariant();
            if (t.Contains("date") || t.Contains("time")) return "native date/time";
            string? One(string? v)
            {
                if (string.IsNullOrWhiteSpace(v)) return null;
                v = v.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}(:\d{2})?(\.\d+)?$")) return "YYYY-MM-DD hh:mm:ss";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}$")) return "YYYY-MM-DD";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{4}/\d{2}/\d{2}$")) return "YYYY/MM/DD";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{1,2}/\d{1,2}/\d{4}$")) return "M/D/YYYY or D/M/YYYY";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^(19|20)\d{2}(0[1-9]|1[0-2])$")) return "YYYYMM";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^(19|20)\d{2}(0[1-9]|1[0-2])(0[1-9]|[12]\d|3[01])$")) return "YYYYMMDD";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{2}(0[1-9]|1[0-2])(0[1-9]|[12]\d|3[01])$")) return "YYMMDD";
                if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{1,2}:\d{2}(:\d{2})?(\.\d+)?$")) return "time (m:ss or h:mm:ss)";
                return null;
            }
            var a = One(min); var b = One(max);
            return a != null && a == b ? a : null;
        }

        /// <summary>A column gets a dictionary when it can be categorical and is safe to sample.</summary>
        internal static bool IsCandidate(ColumnVertex col)
        {
            if (col == null || string.IsNullOrWhiteSpace(col.Name)) return false;
            // a few low-cardinality personal attributes (gender) hold no identifying values; every other personal or
            // sensitive column keeps its values out of the catalog and out of prompts
            var lowCardinalityPersonal = string.Equals(col.Classification?.AttributeKey, "class.gender", StringComparison.OrdinalIgnoreCase);
            if (col.SemanticProfile?.IsPII == true && !lowCardinalityPersonal) return false;
            var sens = (col.Classification?.Sensitivity ?? col.Sensitivity ?? "").ToLowerInvariant();
            if (sens is "confidential" or "restricted" && !lowCardinalityPersonal) return false;
            if (col.IsPrimaryKey || col.IsForeignKey) return false;
            var kind = ClassificationTaxonomy.KindFor(col.Classification, col.SemanticProfile?.PrimaryRole)?.ToLowerInvariant() ?? "";
            if (kind is "identifier" or "date" or "datetime" or "time" or "text") return false;
            var type = (col.DataType ?? "").ToLowerInvariant();
            if (type.Contains("date") || type.Contains("time") || type.Contains("blob") || type.Contains("binary") || type.Contains("json")) return false;
            if (type.Contains("float") || type.Contains("double") || type.Contains("real") || type.Contains("decimal") || type.Contains("numeric") || type.Contains("money"))
                return kind == "category";
            return true;
        }

        private async Task<int> DraftMeaningsAsync(TableVertex table, List<ColumnVertex> cols, long companyId, CancellationToken ct)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Table `{table.FullName ?? table.Name}`{(string.IsNullOrWhiteSpace(table.Summary) ? "" : $": {table.Summary}")}");
            sb.AppendLine();
            sb.AppendLine("For each column below, say what each stored value means in business terms. Use the column name, its description,");
            sb.AppendLine("the value itself and its frequency. Spell out codes and abbreviations (e.g. 'F' = female, 'POPLATEK MESICNE' = monthly");
            sb.AppendLine("statement issuance) and translate non-English values. If a meaning cannot be told from this evidence, return an empty");
            sb.AppendLine("string for that value rather than guessing. Keep each meaning under 12 words.");
            sb.AppendLine();
            foreach (var c in cols)
            {
                var desc = c.Description ?? c.SemanticProfile?.Description ?? "";
                sb.AppendLine($"Column `{c.Name}` ({c.DataType}){(desc.Length > 0 ? $": {desc}" : "")}");
                sb.AppendLine("  values: " + string.Join(", ", c.Values!.Select(v => $"'{v.Value}' ({v.Count})")));
            }
            sb.AppendLine();
            sb.AppendLine("Return JSON only: {\"columns\": [{\"column\": \"<name>\", \"values\": {\"<value>\": \"<meaning or empty>\"}}]}");

            var raw = await _ai.GetChatCompletionAsync(sb.ToString(), new AiModelRequestContext
            {
                CompanyId = companyId > 0 ? companyId : null, ComponentId = "value-meaning-agent", ComponentName = "Value Meaning Agent", TierKey = "tier2"
            }, ct);
            var json = raw.Trim();
            var s = json.IndexOf('{'); var e = json.LastIndexOf('}');
            if (s < 0 || e <= s) return 0;
            using var doc = JsonDocument.Parse(json[s..(e + 1)]);
            var n = 0;
            foreach (var item in doc.RootElement.GetProperty("columns").EnumerateArray())
            {
                var name = item.TryGetProperty("column", out var cn) ? cn.GetString() : null;
                var col = cols.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (col?.Values == null || !item.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object) continue;
                foreach (var p in vals.EnumerateObject())
                {
                    var entry = col.Values.FirstOrDefault(v => v.Value == p.Name);
                    var meaning = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()?.Trim() : null;
                    if (entry == null || entry.MeaningBy == "person" || string.IsNullOrWhiteSpace(meaning)) continue;
                    (entry.Meaning, entry.MeaningBy, entry.MeaningAt) = (meaning, "ai", DateTime.UtcNow);
                    n++;
                }
            }
            return n;
        }

        private async Task<List<List<object>>> QueryAsync(ConnectionDB conn, string sql, int limit, string tableKey, string dialect, CancellationToken ct)
        {
            var q = new QueryRequestModel
            {
                SystemRun = true, Input = sql, Limit = limit, UserId = "ValueDictionary", SessionId = "values-" + Guid.NewGuid().ToString("N")[..8],
                DatabaseId = conn.Id.ToString(), TableId = tableKey, Dialect = dialect,
            };
            using var scope = _sp.CreateScope();
            var sp = scope.ServiceProvider;
            var result = conn.PlatformName?.ToLowerInvariant() switch
            {
                "postgresql" or "postgres" => await sp.GetRequiredService<PostgresRepository>().ExecutePostgresQueryAsync(conn, q, ct),
                "mysql" or "mariadb" => await sp.GetRequiredService<MySQLRepository>().ExecuteMySqlQueryAsync(conn, q, ct),
                "clickhouse" => await sp.GetRequiredService<ClickHouseRepository>().ExecuteClickHouseQueryAsync(conn, q, ct),
                "oracledb" => await sp.GetRequiredService<OracleRepository>().ExecuteOracleQueryAsync(conn, q, ct),
                "mssql" => await sp.GetRequiredService<SQLServerRepository>().ExecuteSqlServerQueryAsync(conn, q, ct),
                "databricks" => await sp.GetRequiredService<DatabricksRepository>().ExecuteQuery(conn, q, ct),
                "snowflake" => await sp.GetRequiredService<SnowflakeRepository>().ExecuteQuery(conn, q, ct),
                "bigquery" => await sp.GetRequiredService<BigQueryRepository>().ExecuteQuery(conn, q, ct),
                _ => throw new NotSupportedException($"value dictionary: unsupported platform {conn.PlatformName}")
            };
            if (result?.Success == false) throw new InvalidOperationException(result.ErrorMessage ?? "query failed");
            return result?.Output?.Rows?.Data ?? new List<List<object>>();
        }

    }
}
