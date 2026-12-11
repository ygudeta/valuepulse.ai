using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>The ontology-grounded SQL answer to one question (see <see cref="OntologyGraphExplorerService.AnswerWithSqlAsync"/>).</summary>
    public sealed class SqlEngineAnswer
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public string Question { get; set; }
        /// <summary>How the question was read (grain, measure, filters), in plain words.</summary>
        public string Reading { get; set; }
        /// <summary>One or two sentences that answer the question from the result.</summary>
        public string Summary { get; set; }
        /// <summary>The chosen query, unpaged: the whole answer, not a page of it.</summary>
        public string Sql { get; set; }
        public List<string> Columns { get; set; } = new();
        /// <summary>The first rows of the result (at most 1,000).</summary>
        public List<List<object>> Rows { get; set; } = new();
        public List<string> Tables { get; set; } = new();
        /// <summary>Candidate queries written / that ran / that returned the chosen result.</summary>
        public int Candidates { get; set; }
        public int Ran { get; set; }
        public int Agreeing { get; set; }
        public Dictionary<string, long> Timings { get; set; } = new();
        /// <summary>The chosen query's result as executed (columns with types), for the chart and table views.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public ValuePulse.Backend.Models.API.Explorer.QueryModel Query { get; set; }
    }

    /// <summary>
    /// Ontology-grounded SQL engine: retrieve only the entities a question needs (plus the entities that connect them),
    /// write several candidate queries against that schema with its checked join keys, value lists and certified
    /// definitions, run them, repair the ones that fail, and keep the result most candidates agree on.
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        private static readonly AiModelRequestContext SqlEngineLlm = new()
        {
            ComponentId = "pulseiq-sql-engine",
            ComponentName = "PulseIQ SQL engine",
            TierKey = "tier2",
        };

        private const int EngineCandidates = 3;
        private const int EngineMaxEntities = 12;
        private const int EngineRowCap = 1000;

        private static readonly string[] CandidateStyles =
        {
            "Write the most direct query for the most literal reading of the question.",
            "First decide which table records the fact the question is about (an order, an invoice, a transaction...) and at what grain; then write the query.",
            "Write it with CTEs if that helps, and make sure joins don't multiply rows: aggregate child rows before joining them to their parent.",
        };

        public async Task<SqlEngineAnswer> AnswerWithSqlAsync(string productId, string question, string previous = null, CancellationToken ct = default)
        {
            var answer = new SqlEngineAnswer { Question = question?.Trim() };
            var total = System.Diagnostics.Stopwatch.StartNew();
            var phase = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await UseViewerAsync(productId);
                if (string.IsNullOrWhiteSpace(answer.Question)) return Fail("Ask a question.");
                var ontology = await _arango.GetOntologyByProductIdAsync(productId);
                if (ontology?.Content?.Entities == null) return Fail("This product has no ontology yet.");
                var connection = await GetProductConnectionAsync(productId);
                if (connection == null) return Fail("This product has no data connection.");
                var dialect = GetDialect(connection);

                // the catalog (entities, columns, checked join pairs) only changes with the ontology: cached per version and viewer
                var catalogKey = $"sql-engine-catalog:{productId}:{(_viewerIsOwner ? "o" : "r")}:{ontology.Version}";
                if (!_cache.TryGetValue(catalogKey, out Catalog catalog) || catalog == null)
                {
                    catalog = await BuildCatalogAsync(ontology.Content);
                    _cache.Set(catalogKey, catalog, TimeSpan.FromMinutes(10));
                }
                if (catalog.Entities.Count == 0) return Fail("None of this ontology's entities are mapped to data yet.");
                var definitions = await DefinitionsAsync(productId);
                answer.Timings["catalog"] = phase.ElapsedMilliseconds; phase.Restart();

                // 1. schema linking: only the entities this question needs, plus the ones that connect them
                var picked = catalog.Entities.Count <= EngineMaxEntities
                    ? catalog.Entities.ToList()
                    : await PickEntitiesAsync(answer.Question, previous, catalog, ct);
                picked = ConnectEntities(catalog, picked);
                var scoped = new Catalog();
                scoped.Entities.AddRange(picked);
                scoped.Links.AddRange(catalog.Links.Where(l => picked.Contains(l.From) && picked.Contains(l.To)));
                await AddValueListsAsync(scoped, connection, dialect);
                answer.Tables = picked.Select(e => e.TableName).ToList();
                answer.Timings["link"] = phase.ElapsedMilliseconds; phase.Restart();

                // 2-3. candidates in parallel, each written, run and (once) repaired on its own; as soon as two agree
                // on the same result the answer is known and the rest are not waited for
                var schema = RenderEngineSchema(scoped, dialect);
                var pending = Enumerable.Range(0, EngineCandidates).Select(i => Task.Run(async () =>
                {
                    var style = CandidateStyles[i % CandidateStyles.Length];
                    var d = await WriteCandidateAsync(answer.Question, previous, schema, definitions, dialect, style, null, ct);
                    if (d?.Sql == null) return null;
                    var run = await RunCandidateAsync(connection, d, dialect);
                    if (run.Error != null || run.Rows.Count == 0)
                    {
                        var problem = run.Error != null
                            ? $"The database rejected it: {Trim(run.Error, 400)}"
                            : "It returned no rows. Check the filter values against the value lists and date ranges, and the join keys. If the question really has no matching data, return the same query.";
                        var fixedDraft = await WriteCandidateAsync(answer.Question, previous, schema, definitions, dialect, style, (d.Sql, problem), ct);
                        if (fixedDraft?.Sql != null && fixedDraft.Sql != d.Sql)
                        {
                            var second = await RunCandidateAsync(connection, fixedDraft, dialect);
                            if (second.Error == null && (run.Error != null || second.Rows.Count > 0)) return second;
                        }
                    }
                    return run;
                }, ct)).ToList();
                var runs = new List<EngineRun>();
                while (pending.Count > 0)
                {
                    var done = await Task.WhenAny(pending);
                    pending.Remove(done);
                    runs.Add(await done);
                    var agreed = runs.Where(r => r != null && r.Error == null && r.Rows.Count > 0)
                        .GroupBy(r => r.Fingerprint).Any(g => g.Count() >= 2);
                    if (agreed) break;
                }
                answer.Candidates = runs.Count(r => r?.Draft?.Sql != null) + pending.Count;
                answer.Timings["candidates"] = phase.ElapsedMilliseconds; phase.Restart();

                // 4. keep the result most candidates agree on (ties: one with rows, then the earliest candidate)
                var ok = runs.Where(r => r != null && r.Error == null).ToList();
                answer.Ran = ok.Count;
                if (ok.Count == 0)
                    return Fail(runs.FirstOrDefault(r => r?.Error != null)?.Error is string e ? $"None of the queries ran: {Trim(e, 300)}" : "No query could be written for this question.");
                var best = ok.GroupBy(r => r.Fingerprint)
                    .OrderByDescending(g => g.Count())
                    .ThenByDescending(g => g.First().Rows.Count > 0)
                    .ThenBy(g => g.Min(r => r.Order))
                    .First();
                var chosen = best.OrderBy(r => r.Order).First();
                answer.Agreeing = best.Count();
                answer.Sql = chosen.Draft.Sql;
                answer.Reading = chosen.Draft.Reading;
                answer.Columns = chosen.Columns;
                answer.Rows = chosen.Rows;
                answer.Query = chosen.Query;
                if (answer.Query != null) { answer.Query.Input = chosen.Draft.Sql; answer.Query.ExecutedSql ??= chosen.Draft.Sql; }

                // 5. say the answer in words
                answer.Summary = await SummarizeAsync(answer, ct);
                answer.Timings["summary"] = phase.ElapsedMilliseconds;
                answer.Timings["total"] = total.ElapsedMilliseconds;
                answer.Success = true;
                _logger.LogInformation("SQL engine for product {Product}: {Tables} tables, {Ran}/{Candidates} candidates ran, {Agree} agree, {Ms} ms ({Phases})",
                    productId, answer.Tables.Count, answer.Ran, answer.Candidates, answer.Agreeing, total.ElapsedMilliseconds,
                    string.Join(" ", answer.Timings.Select(t => $"{t.Key}={t.Value}")));
                return answer;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "SQL engine failed for product {Product}", productId);
                return Fail("The SQL engine failed: " + Trim(ex.Message, 200));
            }

            SqlEngineAnswer Fail(string error)
            {
                answer.Error = error;
                answer.Timings["total"] = total.ElapsedMilliseconds;
                return answer;
            }
        }

        // ------------------------------------------------------------------ schema linking

        private async Task<List<CatalogEntity>> PickEntitiesAsync(string question, string previous, Catalog catalog, CancellationToken ct)
        {
            var list = new StringBuilder();
            foreach (var e in catalog.Entities)
            {
                var cols = string.Join(", ", e.Columns.Where(c => !e.Hidden.Contains(c.Name) && !IsAuditColumn(c.Name)).Take(25).Select(c => c.Name));
                list.AppendLine($"- {EntityKey(e)} | {e.Entity.Name} | {e.TableName} | {Trim(e.Entity.Description, 140)} | columns: {cols}");
            }
            var prompt = $@"Pick the entities (tables) needed to answer the question with SQL.
QUESTION: ""{question}""{(string.IsNullOrWhiteSpace(previous) ? "" : $"\n(Follow-up. Previous question: \"{previous}\".)")}

Include every entity whose columns the query must read (facts, the things they are grouped by or filtered on, names to show).
Prefer current tables over *_archive / history tables unless the question asks about history or past versions.
Pick at most {EngineMaxEntities - 2}. Entities that connect them are added automatically.

ENTITIES (id | name | table | description | columns)
{list}
Return ONLY JSON: {{""entities"": [""<id>"", ...]}}";
            try
            {
                var raw = await _openAi.GetChatCompletionAsync(prompt, SqlEngineLlm, ct);
                using var doc = JsonDocument.Parse(ExtractJsonObject(raw) ?? "{}");
                var ids = doc.RootElement.TryGetProperty("entities", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? arr.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList()
                    : new List<string>();
                var picked = ids.Select(catalog.Find).Where(e => e != null).Distinct().ToList();
                if (picked.Count > 0) return picked;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "SQL engine: entity picking failed; using every entity");
            }
            return catalog.Entities.ToList();
        }

        /// <summary>Adds the entities on the shortest relationship path between each pair of picked entities.</summary>
        private static List<CatalogEntity> ConnectEntities(Catalog catalog, List<CatalogEntity> picked)
        {
            var result = picked.Distinct().ToList();
            if (result.Count < 2) return result;
            var adj = catalog.Entities.ToDictionary(e => e, _ => new List<CatalogEntity>());
            foreach (var l in catalog.Links)
            {
                if (!adj.ContainsKey(l.From) || !adj.ContainsKey(l.To)) continue;
                adj[l.From].Add(l.To); adj[l.To].Add(l.From);
            }
            var anchors = result.ToList();
            for (var i = 0; i < anchors.Count; i++)
                for (var j = i + 1; j < anchors.Count; j++)
                {
                    var path = ShortestPath(adj, anchors[i], anchors[j]);
                    if (path == null || path.Count > 4) continue; // unrelated or only far apart: not a join the question implies
                    foreach (var e in path.Where(e => !result.Contains(e)))
                        if (result.Count < EngineMaxEntities) result.Add(e);
                }
            return result;
        }

        private static List<CatalogEntity> ShortestPath(Dictionary<CatalogEntity, List<CatalogEntity>> adj, CatalogEntity from, CatalogEntity to)
        {
            var prev = new Dictionary<CatalogEntity, CatalogEntity> { [from] = null };
            var queue = new Queue<CatalogEntity>(); queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur == to) break;
                foreach (var n in adj[cur].Where(n => !prev.ContainsKey(n))) { prev[n] = cur; queue.Enqueue(n); }
            }
            if (!prev.ContainsKey(to)) return null;
            var path = new List<CatalogEntity>();
            for (var cur = to; cur != null; cur = prev[cur]) path.Insert(0, cur);
            return path;
        }

        private static string EntityKey(CatalogEntity e) => e.Entity.ShortId ?? e.Entity.Id;

        private static string RenderEngineSchema(Catalog scoped, string dialect)
        {
            var sb = new StringBuilder();
            foreach (var e in scoped.Entities)
            {
                sb.AppendLine($"TABLE {QuoteIdentifier(e.TableName, dialect)}  -- {e.Entity.Name}: {Trim(e.Entity.Description, 200)}");
                if (!string.IsNullOrWhiteSpace(e.Pk)) sb.AppendLine($"  primary key: {e.Pk}");
                foreach (var c in e.Columns.Where(c => !e.Hidden.Contains(c.Name)).Take(60))
                {
                    var line = new StringBuilder($"  {c.Name} {c.DataType}");
                    var label = c.SemanticProfile?.DisplayName;
                    var meaning = !string.IsNullOrWhiteSpace(c.Description) ? c.Description : c.BusinessMeaning;
                    if (!string.IsNullOrWhiteSpace(label) && !string.Equals(label, c.Name, StringComparison.OrdinalIgnoreCase)) line.Append($" -- {label}");
                    if (!string.IsNullOrWhiteSpace(meaning)) line.Append($" -- {Trim(meaning, 140)}");
                    if (e.ValueLists.TryGetValue(c.Name, out var values) && values.Count > 0)
                        line.Append($" -- values: {string.Join(", ", values.Take(12).Select(v => $"'{v}'"))}");
                    if (e.DateRanges.TryGetValue(c.Name, out var range) && range?.Length == 2)
                        line.Append($" -- range {range[0]} to {range[1]}");
                    if (IsAuditColumn(c.Name)) line.Append(" -- row lineage, not a business attribute");
                    sb.AppendLine(line.ToString());
                }
                sb.AppendLine();
            }
            var joins = new List<string>();
            foreach (var l in scoped.Links)
            {
                foreach (var (toCol, fromCol) in LinkPairs(l.To, l.From, l.Rel))
                    joins.Add($"  {QuoteIdentifier(l.From.TableName, dialect)}.{fromCol} = {QuoteIdentifier(l.To.TableName, dialect)}.{toCol}   -- {l.From.Entity.Name} {l.Verb} {l.To.Entity.Name}");
            }
            if (joins.Count > 0)
            {
                sb.AppendLine("JOINS (checked join keys; join these tables only on these columns)");
                foreach (var j in joins.Distinct()) sb.AppendLine(j);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ candidates

        private sealed class EngineDraft
        {
            public string Reading { get; set; }
            public string Grain { get; set; }
            public List<string> Columns { get; set; }
            public string Sql { get; set; }
        }

        private sealed class EngineRun
        {
            public EngineDraft Draft { get; set; }
            public int Order { get; set; }
            public string Error { get; set; }
            public List<string> Columns { get; set; } = new();
            public List<List<object>> Rows { get; set; } = new();
            public string Fingerprint { get; set; }
            public ValuePulse.Backend.Models.API.Explorer.QueryModel Query { get; set; }
        }

        private int _candidateOrder;

        private async Task<EngineDraft> WriteCandidateAsync(string question, string previous, string schema, string definitions, string dialect,
            string style, (string Sql, string Problem)? repair, CancellationToken ct)
        {
            var prompt = $@"You write ONE {DialectName(dialect)} SQL query that answers a business question exactly.

QUESTION: ""{question}""{(string.IsNullOrWhiteSpace(previous) ? "" : $"\n(Follow-up in a chat. Previous question: \"{previous}\". Carry over its subject, period and filters unless this question replaces them.)")}
Today is {DateTime.UtcNow:yyyy-MM-dd}.
{(string.IsNullOrWhiteSpace(definitions) ? "" : $"\nBUSINESS DEFINITIONS (certified by the data owners; when the question uses one of these terms, use exactly this meaning)\n{definitions}\n")}
SCHEMA
{schema}
RULES
- Answer exactly what is asked, nothing more. Output only the columns the question asks for:
  ""which / who / what X"" -> X's name (add its id only if names can repeat); a count or total -> one clearly named column.
  ""list X with Y and Z"" -> exactly those columns.
- Grain: ""per / by / for each X"" -> one row per X. ""the most / highest / earliest X"" -> ORDER BY ... LIMIT 1.
  ""top N"" -> LIMIT N. Otherwise NO LIMIT: return every row that answers the question.
  When ties must be broken to pick one row (""pick 1 if several share it""), break them by the primary key ascending.
- Use the exact values shown in the value lists (spelling and case). Dates as ISO literals. Periods are half-open
  (>= start AND < day after end) on date-and-time columns.
- Counting things reached through a join: COUNT(DISTINCT key). Totals over child rows (order lines, invoice lines): compute
  per parent first when the question is about the parent (order value = sum of its lines' quantity * unit price).
- Use only the tables and columns in SCHEMA, and only the listed JOINS. Never join on row-lineage columns.
- Prefer current tables over *_archive / history tables unless the question asks about history. Tables that have an
  *_archive / history twin already hold only current rows: don't filter them on validity columns (valid from / valid to).
  Only for a question about a point in time filter validity ranges, and then with < / >= comparisons, never equality
  (an open end like 9999-12-31 is often stored with a time part).
- Read-only: a single SELECT or WITH statement. No comments.
APPROACH: {style}
{(repair is { } r ? $"\nYOUR PREVIOUS QUERY:\n{r.Sql}\nPROBLEM: {r.Problem}\nFix it.\n" : "")}
Return ONLY JSON:
{{""reading"": ""one sentence: what you compute, at what grain, with which filters"",
  ""grain"": ""one row per ..."", ""columns"": [""output column names""], ""sql"": ""...""}}";
            try
            {
                var raw = await _openAi.GetChatCompletionAsync(prompt, SqlEngineLlm, ct);
                var block = ExtractJsonObject(raw);
                if (block == null) return null;
                var d = JsonSerializer.Deserialize<EngineDraft>(block, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true });
                if (d == null || string.IsNullOrWhiteSpace(d.Sql)) return null;
                d.Sql = d.Sql.Trim().TrimEnd(';').Trim();
                if (!Regex.IsMatch(d.Sql, @"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(d.Sql, @"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|CREATE|TRUNCATE|GRANT|REVOKE|COPY|CALL|EXEC)\b", RegexOptions.IgnoreCase))
                    return null; // read-only questions only
                return d;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "SQL engine: a candidate could not be written");
                return null;
            }
        }

        private async Task<EngineRun> RunCandidateAsync(ConnectionDB connection, EngineDraft draft, string dialect)
        {
            var run = new EngineRun { Draft = draft, Order = Interlocked.Increment(ref _candidateOrder) };
            try
            {
                var q = await ExecuteRawSqlAsync(connection, draft.Sql, dialect, EngineRowCap, 0);
                if (q == null || !q.Success && !string.IsNullOrWhiteSpace(q.ErrorMessage))
                {
                    run.Error = q?.ErrorMessage ?? "no result";
                    return run;
                }
                run.Query = q;
                run.Columns = q.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new();
                run.Rows = q.Output?.Rows?.Data ?? new();
                run.Fingerprint = Fingerprint(run.Rows);
            }
            catch (Exception ex)
            {
                run.Error = ex.Message;
            }
            return run;
        }

        /// <summary>Order-insensitive signature of a result: rows sorted, each row's values normalised and sorted (column
        /// names and order don't matter; numbers to 4 decimals).</summary>
        private static string Fingerprint(List<List<object>> rows)
        {
            static string Cell(object v)
            {
                if (v == null) return "∅";
                if (v is JsonElement je) v = je.ValueKind switch
                {
                    JsonValueKind.Number => je.GetDouble(), JsonValueKind.Null => null, JsonValueKind.True => true,
                    JsonValueKind.False => false, _ => je.ToString(),
                };
                if (v == null) return "∅";
                if (v is IConvertible && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && v is not string)
                    return Math.Round(d, 4).ToString("R", CultureInfo.InvariantCulture);
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "";
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)) return Math.Round(ds, 4).ToString("R", CultureInfo.InvariantCulture);
                return s.ToLowerInvariant();
            }
            var lines = rows.Select(r => string.Join("\u001f", r.Select(Cell).OrderBy(x => x, StringComparer.Ordinal))).OrderBy(x => x, StringComparer.Ordinal);
            var text = rows.Count + "\u001e" + string.Join("\u001e", lines);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        private async Task<string> SummarizeAsync(SqlEngineAnswer a, CancellationToken ct)
        {
            var sample = new StringBuilder();
            sample.AppendLine(string.Join(" | ", a.Columns));
            foreach (var r in a.Rows.Take(15)) sample.AppendLine(string.Join(" | ", r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))));
            var prompt = $@"Answer the question in one or two plain sentences from the query result. Use only numbers in the result,
with thousands separators; round money to 2 decimals. If the result is empty, say no matching data was found and, if the
reading explains why (e.g. the period is outside the data), say so. No preamble.

QUESTION: ""{a.Question}""
READING: {a.Reading}
RESULT ({a.Rows.Count}{(a.Rows.Count >= EngineRowCap ? "+" : "")} rows):
{sample}";
            try { return (await _openAi.GetChatCompletionAsync(prompt, SqlEngineLlm, ct))?.Trim(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "SQL engine: summary skipped");
                return a.Rows.Count == 0 ? "No matching data was found." : $"{a.Rows.Count:N0} rows.";
            }
        }

        private static string DialectName(string dialect) => dialect switch
        {
            "postgres" or "postgresql" => "PostgreSQL",
            "mysql" => "MySQL",
            "sqlserver" or "tsql" => "SQL Server (T-SQL)",
            "oracle" => "Oracle",
            "snowflake" => "Snowflake",
            "bigquery" => "BigQuery",
            "databricks" => "Databricks SQL",
            "sqlite" => "SQLite",
            _ => dialect,
        };

        private static string Trim(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";
    }
}
