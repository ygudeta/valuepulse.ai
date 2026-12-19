using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;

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
        /// <summary>The question before this one in the chat (follow-ups), if any.</summary>
        public string Previous { get; set; }
        /// <summary>Candidate queries written / that ran / that returned the chosen result.</summary>
        public int Candidates { get; set; }
        public int Ran { get; set; }
        public int Agreeing { get; set; }
        public Dictionary<string, long> Timings { get; set; } = new();
        /// <summary>The entities the chosen query reads and the joins between them (plus neighbours), for the thinking panel.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public ValuePulse.Backend.Models.API.Semantic.OntologyTracePreview Preview { get; set; }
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

        /// <summary>Writes the deciding query when the first two candidates disagree. Same tier as the engine: on 200 fresh BIRD
        /// questions a Sonnet tie-break scored no better than Haiku (69.5% vs 70.0%) at 60% more cost.</summary>
        private static readonly AiModelRequestContext SqlTieBreakLlm = new()
        {
            ComponentId = "pulseiq-sql-tiebreak",
            ComponentName = "PulseIQ SQL tie-break",
            TierKey = "tier2",
        };

        private const int EngineMaxEntities = 12;
        private const int EngineRowCap = 1000;
        private const int EngineMaxColumns = 150;

        // Two different first candidates, so that agreement means something: one literal, one that reasons about grain.
        private static readonly string[] CandidateStyles =
        {
            "LITERAL: the most direct query for the most literal reading of the question. Return exactly the columns it names, " +
            "values as stored, and only the filters the question, its hints or the business definitions state.",
            "GRAIN: first decide which table records the fact the question is about (an order, an invoice, a transaction...) and at " +
            "what grain; make sure joins don't multiply rows (aggregate child rows before joining them to their parent); then write the query.",
        };

        public async Task<SqlEngineAnswer> AnswerWithSqlAsync(string productId, string question, string previous = null, CancellationToken ct = default, bool summarize = true, bool showMeasure = false, string previousSql = null)
        {
            var answer = new SqlEngineAnswer { Question = question?.Trim(), Previous = previous };
            // the previous query only means something next to the previous question
            if (string.IsNullOrWhiteSpace(previous)) previousSql = null;
            var total = System.Diagnostics.Stopwatch.StartNew();
            var phase = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await UseViewerAsync(productId);
                if (string.IsNullOrWhiteSpace(answer.Question)) return Fail("Ask a question.");
                // a saved computed property ("at risk") answers from its own definition, the same as the Data tab
                var computedAnswer = await TryAnswerComputedAsync(productId, answer.Question, ct);
                if (computedAnswer != null) { computedAnswer.Previous = previous; return computedAnswer; }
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
                // look at the data before writing: a few real values of every column, and the stored spelling of values the
                // question mentions (no model calls; database queries, cached where they don't depend on the question)
                var scope = new EngineScope { Catalog = scoped, Connection = connection, Dialect = dialect, PreviousSql = previousSql };
                await Task.WhenAll(AddExamplesAsync(scoped, connection, dialect), FindQuestionValuesAsync(scope, answer.Question));
                answer.Tables = picked.Select(e => e.TableName).ToList();
                answer.Timings["link"] = phase.ElapsedMilliseconds; phase.Restart();

                // 2-3. two different candidates in parallel (literal, grain), each written, run, checked and (once) repaired
                // on its own. When they return the same result the answer is known; only when they disagree is a third,
                // deciding query written (by the tie-break model, which sees both attempts).
                var schema = RenderEngineSchema(scoped, dialect);
                var runs = (await Task.WhenAll(CandidateStyles.Select(style => Task.Run(() =>
                    WriteRunRepairAsync(answer.Question, previous, schema, definitions, dialect, style, null, SqlEngineLlm, scope, ct), ct)))).ToList();
                // same result (an empty one too: both already rechecked an empty result once) = agreed
                var good = runs.Where(r => r != null && r.Error == null).ToList();
                var agreed = good.Count == 2 && good[0].Fingerprint == good[1].Fingerprint;
                if (!agreed)
                {
                    var attempts = new StringBuilder();
                    foreach (var r in runs.Where(r => r?.Draft?.Sql != null))
                        attempts.AppendLine($"- {r.Draft.Sql}\n  -> {(r.Error != null ? "error: " + Trim(r.Error, 200) : $"{r.Rows.Count} rows, columns: {string.Join(", ", r.Columns)}{(r.Rows.Count > 0 ? "; first row: " + string.Join(" | ", r.Rows[0].Select(v => Trim(Convert.ToString(v, CultureInfo.InvariantCulture), 40))) : "")}")}");
                    var style = "DECIDE: two analysts wrote the queries below for this question and got different results. Work out which " +
                                "reading of the question is right (or whether both are wrong) and write the correct query. Return the same " +
                                "SQL as one of them if it is right; don't add columns or filters the question doesn't ask for.\n" + attempts;
                    const string decompose = "DECOMPOSE: split the question into its parts (which rows, which measure, which grouping, " +
                        "which ordering). Write each part as a CTE or subquery that you could check on its own, then combine them.";
                    runs.AddRange(await Task.WhenAll(
                        Task.Run(() => WriteRunRepairAsync(answer.Question, previous, schema, definitions, dialect, style, null, SqlTieBreakLlm, scope, ct), ct),
                        Task.Run(() => WriteRunRepairAsync(answer.Question, previous, schema, definitions, dialect, decompose, null, SqlEngineLlm, scope, ct), ct)));
                    answer.Timings["tiebreak"] = 1;
                }
                answer.Candidates = runs.Count(r => r?.Draft?.Sql != null);
                answer.Timings["candidates"] = phase.ElapsedMilliseconds; phase.Restart();

                // 4. keep the result most candidates agree on (ties: one with rows, then fewer check warnings, then the tie-break
                // query, then the literal one)
                var ok = runs.Where(r => r != null && r.Error == null).ToList();
                answer.Ran = ok.Count;
                if (ok.Count == 0)
                    return Fail(runs.FirstOrDefault(r => r?.Error != null)?.Error is string e ? $"None of the queries ran: {Trim(e, 300)}" : "No query could be written for this question.");
                var best = ok.GroupBy(r => r.Fingerprint)
                    .OrderByDescending(g => g.Count())
                    .ThenByDescending(g => g.First().Rows.Count > 0)
                    .ThenBy(g => g.Min(r => r.Warnings))
                    .ThenByDescending(g => g.Any(r => r.TieBreak))
                    .ThenBy(g => g.Min(r => r.Order))
                    .First();
                // still split (no result has a majority): a judge compares the distinct results side by side
                var groups = ok.GroupBy(r => r.Fingerprint).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(r => r.Order)).ToList();
                if (!agreed && groups.Count > 1 && groups[0].Count() == groups[1].Count())
                {
                    var pick = await JudgeAsync(answer.Question, previous, EnginePrefix(dialect, definitions, schema), MentionsText(scope),
                        groups.Take(4).Select(g => g.OrderBy(r => r.Order).First()).ToList(), ct);
                    if (pick != null) { best = groups.First(g => g.Contains(pick)); answer.Timings["judge"] = 1; }
                }
                var chosen = best.OrderBy(r => r.Order).First();
                answer.Agreeing = best.Count();
                // a short follow-up ("and by month") that lost the previous query's filters is asked once more, with the
                // filters named. An answer that still lacks the filters is never returned as a success: another candidate that
                // kept them is used, else the retry, else the question fails with a plain message.
                if (FollowUpContext.KeepFiltersProblem(answer.Question, previousSql, chosen.Draft.Sql) is { } keepFilters)
                {
                    var keeper = ok.Where(r => r.Draft?.Sql != null && FollowUpContext.DroppedPredicates(previousSql, r.Draft.Sql).Count == 0)
                        .OrderBy(r => r.Order).FirstOrDefault();
                    if (keeper == null)
                    {
                        var redo = await WriteRunRepairAsync(answer.Question, previous, schema, definitions, dialect, CandidateStyles[0], (chosen.Draft.Sql, keepFilters), SqlEngineLlm, scope, ct);
                        if (redo?.Draft?.Sql != null && redo.Error == null && FollowUpContext.DroppedPredicates(previousSql, redo.Draft.Sql).Count == 0)
                            keeper = redo;
                    }
                    if (keeper == null)
                        return Fail(FollowUpContext.FiltersNotKept);
                    chosen = keeper;
                    answer.Agreeing = 1;
                    answer.Timings["keep_filters"] = 1;
                }
                answer.Sql = chosen.Draft.Sql;
                answer.Reading = chosen.Draft.Reading;
                // no earlier turn to carry from (a reconnect): never read "and by month" as all records without saying so
                if (string.IsNullOrWhiteSpace(previous) && FollowUpContext.IsElliptical(answer.Question)
                    && !Regex.IsMatch(answer.Reading ?? "", @"earlier question|no previous|not available", RegexOptions.IgnoreCase))
                    answer.Reading = FollowUpContext.NoEarlierQuestion + answer.Reading;
                answer.Columns = chosen.Columns;
                answer.Rows = chosen.Rows;
                answer.Query = chosen.Query;
                if (answer.Query != null) { answer.Query.Input = chosen.Draft.Sql; answer.Query.ExecutedSql ??= chosen.Draft.Sql; }
                try { answer.Preview = EnginePreview(catalog, scoped, chosen.Draft.Sql, chosen.Draft.Reading); }
                catch (Exception ex) { _logger.LogDebug(ex, "SQL engine: no ontology preview"); }

                // for people (chat, research): "which hero has the most powers" also shows how many. The query is written
                // literally (it returns what was asked), so a ranking by a measure it doesn't select gets that measure
                // added for display; same rows, one more column. Benchmark/API callers keep the literal query.
                if (showMeasure && WithRankingMeasure(answer.Sql, answer.Columns) is string shown)
                {
                    var display = await RunCandidateAsync(connection, new EngineDraft { Sql = shown, Reading = chosen.Draft.Reading }, dialect, 0);
                    static bool Numeric(object v) => v is JsonElement { ValueKind: JsonValueKind.Number } || v is IConvertible and not string and not bool and not DateTime
                        || double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
                    if (display.Error == null && display.Query?.Success != false && display.Rows.Count == answer.Rows.Count
                        && display.Columns.Count == answer.Columns.Count + 1
                        && display.Rows.Select(r => r.LastOrDefault()).Where(v => v != null && !(v is JsonElement { ValueKind: JsonValueKind.Null })).DefaultIfEmpty("x").All(Numeric))
                    {
                        answer.Sql = shown;
                        answer.Columns = display.Columns;
                        answer.Rows = display.Rows;
                        answer.Query = display.Query;
                        if (answer.Query != null) { answer.Query.Input = shown; answer.Query.ExecutedSql ??= shown; }
                        answer.Timings["shown_measure"] = 1;
                    }
                }

                // 5. say the answer in words (callers that show the table first write it alongside the chart instead)
                if (summarize)
                {
                    answer.Summary = await SummarizeAsync(answer, ct);
                    answer.Timings["summary"] = phase.ElapsedMilliseconds;
                }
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
                var cols = string.Join(", ", e.Columns.Where(c => !e.Hidden.Contains(c.Name) && !IsAuditColumn(c.Name))
                    .OrderBy(c => c.OrdinalPosition ?? int.MaxValue).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(EngineMaxColumns).Select(c => c.Name));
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

        private static string RenderEngineSchema(Catalog scoped, string dialect, IReadOnlyDictionary<(CatalogEntity, string), List<string>> matches = null)
        {
            var sb = new StringBuilder();
            foreach (var e in scoped.Entities)
            {
                sb.AppendLine($"TABLE {QuoteIdentifier(e.TableName, dialect)}  -- {e.Entity.Name}: {Trim(e.Entity.Description, 200)}");
                if (!string.IsNullOrWhiteSpace(e.Pk)) sb.AppendLine($"  primary key: {e.Pk}");
                // every column, in the table's own order (the catalog's order is arbitrary; a cut-off once hid half of a wide table)
                foreach (var c in e.Columns.Where(c => !e.Hidden.Contains(c.Name)).OrderBy(c => c.OrdinalPosition ?? int.MaxValue).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(EngineMaxColumns))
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
                    if (!e.ValueLists.ContainsKey(c.Name))
                    {
                        if (ProfileText(c) is { } profile) line.Append($" -- {profile}");
                        if (e.Examples.TryGetValue(c.Name, out var ex) && ex.Count > 0)
                            line.Append($" -- e.g. {string.Join(", ", ex.Select(v => $"'{v}'"))}");
                    }
                    if (c.Facts?.Rule is { Length: > 0 } rule)
                        line.Append(string.Equals(c.Facts.By, "ai", StringComparison.OrdinalIgnoreCase) ? $" -- observed (not a rule): {Trim(rule, 160)}" : $" -- CERTIFIED RULE: {Trim(rule, 200)}");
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
            public bool TieBreak { get; set; }
            /// <summary>Soft check warnings (filters or reshaping the question didn't ask for); fewer wins a tie.</summary>
            public int Warnings { get; set; }
            public string Error { get; set; }
            public List<string> Columns { get; set; } = new();
            public List<List<object>> Rows { get; set; } = new();
            public string Fingerprint { get; set; }
            public ValuePulse.Backend.Models.API.Explorer.QueryModel Query { get; set; }
        }

        /// <summary>Writes one candidate, runs it, checks it, and repairs it once if it failed, returned nothing, or broke a hard check.</summary>
        private async Task<EngineRun> WriteRunRepairAsync(string question, string previous, string schema, string definitions, string dialect,
            string style, (string Sql, string Problem)? repair, AiModelRequestContext llm, EngineScope scope, CancellationToken ct)
        {
            var connection = scope.Connection;
            var order = style.StartsWith("LITERAL") ? 1 : style.StartsWith("GRAIN") ? 2 : style.StartsWith("DECOMPOSE") ? 4 : 3;
            var mentions = MentionsText(scope);
            var d = await WriteCandidateAsync(question, previous, schema, definitions, dialect, style, repair, llm, ct, mentions, scope.PreviousSql);
            if (d?.Sql == null) return null;
            var run = await RunCandidateAsync(connection, d, dialect, order);
            var (problem, warnings) = CheckCandidate(question, run, scope.Catalog, scope.Dialect);
            run.Warnings = warnings; run.TieBreak = order == 3;
            if (problem == null) return run;
            if (run.Error == null && (run.Rows.Count == 0 || problem.StartsWith("It returned only 0")))
                problem += await LiteralHintsAsync(scope, run.Draft.Sql); // the real spellings of text values that may not match
            var fixedDraft = await WriteCandidateAsync(question, previous, schema, definitions, dialect, style, (d.Sql, problem), llm, ct, mentions, scope.PreviousSql);
            if (fixedDraft?.Sql == null || fixedDraft.Sql == d.Sql) return run;
            var second = await RunCandidateAsync(connection, fixedDraft, dialect, order);
            if (second.Error != null || run.Error == null && run.Rows.Count > 0 && second.Rows.Count == 0) return run;
            (_, second.Warnings) = CheckCandidate(question, second, scope.Catalog, scope.Dialect); second.TieBreak = run.TieBreak;
            return second;
        }

        /// <summary>Picks the candidate whose result answers the question, from distinct results (SQL + first rows of each).</summary>
        private async Task<EngineRun> JudgeAsync(string question, string previous, string prefix, string mentions, List<EngineRun> options, CancellationToken ct)
        {
            var letters = "ABCD";
            var text = new StringBuilder();
            for (var i = 0; i < options.Count; i++)
            {
                var o = options[i];
                text.AppendLine($"CANDIDATE {letters[i]} ({o.Rows.Count}{(o.Rows.Count >= EngineRowCap ? "+" : "")} rows)\nSQL: {o.Draft.Sql}\nCOLUMNS: {string.Join(" | ", o.Columns)}");
                foreach (var row in o.Rows.Take(5)) text.AppendLine("  " + string.Join(" | ", row.Select(v => Trim(Convert.ToString(v is JsonElement je ? je.ToString() : v, CultureInfo.InvariantCulture), 40))));
                text.AppendLine();
            }
            var prompt = $@"QUESTION: ""{question}""{(string.IsNullOrWhiteSpace(previous) ? "" : $"\n(Follow-up. Previous question: \"{previous}\".)")}
{(string.IsNullOrWhiteSpace(mentions) ? "" : $"\nVALUES THE QUESTION MENTIONS (table.column: stored values)\n{mentions}\n")}
Instead of writing a query, JUDGE: the candidates below return different results. Using the schema, the rules and the
question's exact wording, pick the one whose result answers it: right rows and filters, right grain, exactly the columns
asked for, nothing extra.

{text}Return ONLY JSON: {{""choice"": ""A"", ""why"": ""one sentence""}}";
            try
            {
                var raw = await _openAi.GetCachedChatCompletionAsync(prefix, prompt, SqlTieBreakLlm, ct);
                using var doc = JsonDocument.Parse(ExtractJsonObject(raw) ?? "{}");
                var c = doc.RootElement.TryGetProperty("choice", out var ch) ? ch.GetString()?.Trim().ToUpperInvariant() : null;
                var idx = string.IsNullOrEmpty(c) ? -1 : letters.IndexOf(c[0]);
                return idx >= 0 && idx < options.Count ? options[idx] : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "SQL engine: judge skipped");
                return null;
            }
        }

        private static readonly Regex Superlative = new(
            @"\b(most|least|highest|lowest|largest|smallest|biggest|greatest|fewest|maximum|minimum|max|min|top|earliest|latest|oldest|youngest|newest|first|last|best|worst)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex OneRowPick = new(@"\b(LIMIT\s+\d|FETCH\s+FIRST|TOP\s*\(?\d|MAX\s*\(|MIN\s*\(|ROW_NUMBER|RANK\s*\(|DENSE_RANK)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // filters people add to "clean" data: they change the answer unless the question asks for them
        private static readonly Regex CleaningFilter = new(@"\bIS\s+NOT\s+NULL\b|(?:<>|!=)\s*'(?:-|\s*|n/?a|none|unknown)'|>\s*0(?:\.0+)?\b(?!\s*[.\d])|\bNULLIF\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Concatenation = new(@"\|\||\bCONCAT\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Code checks on a candidate and its result. Returns a problem worth one repair (failed, empty, all-zero/NULL result
        /// from a text filter, a "the most / top N" question without a one-row pick) and a count of soft warnings (filters
        /// or reshaping the question didn't ask for) used to break ties.
        /// </summary>
        private static (string Problem, int Warnings) CheckCandidate(string question, EngineRun run, Catalog scoped = null, string dialect = null)
        {
            if (run.Error != null) return ($"The database rejected it: {Trim(run.Error, 400)}", 0);
            var sql = run.Draft.Sql; var q = question ?? "";
            var warnings = 0;
            foreach (Match m in CleaningFilter.Matches(sql))
            {
                var word = m.Value.Trim().ToLowerInvariant();
                var asked = word.StartsWith("is not null") ? OneRowPick.IsMatch(sql) || Regex.IsMatch(q, @"\b(not null|known|available|has an?|with an?|have an?|missing|empty)\b", RegexOptions.IgnoreCase)
                    : word.StartsWith(">") ? Regex.IsMatch(q, @"(more than|greater than|over|above|positive|at least|>)\s*(0|zero)?", RegexOptions.IgnoreCase)
                    : Regex.IsMatch(q, @"\b(valid|unknown|missing|blank)\b", RegexOptions.IgnoreCase);
                if (!asked) warnings++;
            }
            if (Concatenation.IsMatch(sql) && !Regex.IsMatch(q, @"\b(concatenat|combined|joined together|as one)\b", RegexOptions.IgnoreCase)) warnings++;
            if (run.Rows.Count == 0)
                return ("It returned no rows. Check the filter values against the value lists (spelling and case) and date ranges, and the join keys. If the question really has no matching data, return the same query.", warnings);
            var top = Regex.Match(q, @"\btop\s+(\d+)\b", RegexOptions.IgnoreCase);
            if (top.Success && !Regex.IsMatch(sql, $@"\bLIMIT\s+{top.Groups[1].Value}\b|FETCH\s+FIRST\s+{top.Groups[1].Value}\b|TOP\s*\(?\s*{top.Groups[1].Value}\b", RegexOptions.IgnoreCase))
                return ($"The question asks for the top {top.Groups[1].Value}, but the query doesn't return exactly that many (ORDER BY ... LIMIT {top.Groups[1].Value}).", warnings);
            if (Superlative.IsMatch(q) && !OneRowPick.IsMatch(sql) && run.Rows.Count > 1 && !Regex.IsMatch(q, @"\b(each|per|every|by)\b|\blist\b", RegexOptions.IgnoreCase))
                return ("The question asks for the most / least / first ... one, but the query returns every row. Pick it with ORDER BY ... LIMIT 1 (or MAX/MIN), unless it really asks for all of them.", warnings);
            if (scoped != null && SortKeyNullProblem(sql, scoped, dialect) is { } nullProblem) return (nullProblem, warnings);
            if (scoped != null && TextFormatProblem(sql, scoped) is { } formatProblem) return (formatProblem, warnings);
            if (run.Rows.Count == 1 && run.Rows[0].Count > 0 && run.Rows[0].All(IsZeroOrNull) && Regex.IsMatch(sql, @"=\s*'", RegexOptions.IgnoreCase))
                return ("It returned only 0 / NULL. A text filter value may not match the data: check its spelling and case against the value lists (compare case-insensitively when the value isn't listed). If 0 is really the answer, return the same query.", warnings);
            return (null, warnings);
        }

        private static bool IsZeroOrNull(object v)
        {
            if (v == null) return true;
            if (v is JsonElement je) return je.ValueKind == JsonValueKind.Null || je.ValueKind == JsonValueKind.Number && je.GetDouble() == 0;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d == 0;
        }

        private static string EnginePrefix(string dialect, string definitions, string schema) => $@"You write ONE {DialectName(dialect)} SQL query that answers a business question exactly.
{(string.IsNullOrWhiteSpace(definitions) ? "" : $"\nBUSINESS DEFINITIONS (certified by the data owners; when the question uses one of these terms, use exactly this meaning)\n{definitions}\n")}
SCHEMA
{schema}
RULES
- Answer exactly what is asked, nothing more. Output only the columns the question asks for, in the order it asks:
  ""which / who / what X"" -> X's name (add its id only if names can repeat); a count or total -> one clearly named column.
  ""list X with Y and Z"" -> exactly those columns. When the hints map a term to several columns (""full name refers to
  first_name, last_name""), return each of those columns as it is stored: don't concatenate, reformat, round or relabel values.
- Filter only on what the question, its hints or the business definitions state. Don't add data-cleaning filters of your own
  (IS NOT NULL, > 0, <> '-', excluding placeholders or zero values): they change the answer.
- When a hint gives a formula or a value (""average = AVG(x)"", ""refers to status = 'Banned'""), use it as given.
- Grain: ""per / by / for each X"" -> one row per X. ""the most / highest / earliest X"" -> ORDER BY ... LIMIT 1.
  ""top N"" -> LIMIT N. Otherwise NO LIMIT: return every row that answers the question.
  When ties must be broken to pick one row (""pick 1 if several share it""), break them by the primary key ascending.
- VALUES THE QUESTION MENTIONS (below the question) are stored values that the question or its hints name: filter on
  that column with the value exactly as stored. Profiles (format, range), e.g. values and ""observed"" notes are measured on the data: use them to read the
  column right (a text date stored as 'YYYY-MM-DD' is compared in that format), and trust them over a description.
  They are not rules: don't add filters, exclusions or outlier caps because of them. Only CERTIFIED RULEs and the
  business definitions may add a condition the question doesn't state.
- Use the exact values shown in the value lists (spelling and case); for a text value that isn't listed, compare
  case-insensitively. Dates as ISO literals. Periods are half-open
  (>= start AND < day after end) on date-and-time columns.
- Counting things reached through a join: COUNT(DISTINCT key). Totals over child rows (order lines, invoice lines): compute
  per parent first when the question is about the parent (order value = sum of its lines' quantity * unit price).
- Use only the tables and columns in SCHEMA, and only the listed JOINS. Never join on row-lineage columns.
- Prefer current tables over *_archive / history tables unless the question asks about history. Tables that have an
  *_archive / history twin already hold only current rows: don't filter them on validity columns (valid from / valid to).
  Only for a question about a point in time filter validity ranges, and then with < / >= comparisons, never equality
  (an open end like 9999-12-31 is often stored with a time part).
- Read-only: a single SELECT or WITH statement. No comments.
";

        private async Task<EngineDraft> WriteCandidateAsync(string question, string previous, string schema, string definitions, string dialect,
            string style, (string Sql, string Problem)? repair, AiModelRequestContext llm, CancellationToken ct, string mentions = null, string previousSql = null)
        {
            // Cached prefix: identical for every question on the same tables (instructions, definitions, schema, rules), so
            // after the first question it is read from the provider's prompt cache at a fraction of the price.
            var prefix = EnginePrefix(dialect, definitions, schema);
            var prompt = $@"QUESTION: ""{question}""{FollowUpContext.PreviousLine(question, previous, previousSql, "Follow-up in a chat.", " Carry over its subject, period and filters unless this question replaces them.")}
Today is {DateTime.UtcNow:yyyy-MM-dd}.
{(string.IsNullOrWhiteSpace(mentions) ? "" : $"\nVALUES THE QUESTION MENTIONS (table.column: stored values)\n{mentions}\n")}
APPROACH: {style}
{(repair is { } r ? $"\nYOUR PREVIOUS QUERY:\n{r.Sql}\nPROBLEM: {r.Problem}\nFix it.\n" : "")}
Return ONLY JSON:
{{""reading"": ""one sentence: what you compute, at what grain, with which filters"",
  ""grain"": ""one row per ..."", ""columns"": [""output column names""], ""sql"": ""...""}}";
            try
            {
                var raw = await _openAi.GetCachedChatCompletionAsync(prefix, prompt, llm, ct);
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

        private static readonly Regex AggregateCall = new(@"\b(count|sum|avg|min|max)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// The query with its ranking measure also selected ("SELECT name ... ORDER BY COUNT(x) DESC LIMIT 1" ->
        /// "SELECT name, COUNT(x) AS count_x ..."), or null when the query isn't a plain top-level ranking by an aggregate
        /// it doesn't already return (CTEs, DISTINCT, set operations and anything unusual are left alone).
        /// </summary>
        internal static string WithRankingMeasure(string sql, List<string> columns)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            var q = sql.Trim().TrimEnd(';').Trim();
            if (!Regex.IsMatch(q, @"^(select|with)\s", RegexOptions.IgnoreCase)) return null;
            // top-level keyword positions (outside brackets, quotes and strings); after a WITH list, the main SELECT is
            // the first one outside brackets
            int depth = 0, main = -1, from = -1, order = -1, limit = -1; char quote = '\0';
            bool Word(int i, string w) => string.Compare(q, i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0
                                          && (i == 0 || !char.IsLetterOrDigit(q[i - 1]) && q[i - 1] != '_')
                                          && (i + w.Length >= q.Length || !char.IsLetterOrDigit(q[i + w.Length]) && q[i + w.Length] != '_');
            for (var i = 0; i < q.Length; i++)
            {
                var c = q[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c is '\'' or '"' or '`') { quote = c; continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth--; continue; }
                if (depth != 0) continue;
                if (Word(i, "union") || Word(i, "intersect") || Word(i, "except")) return null;
                if (main < 0 && Word(i, "select")) main = i;
                else if (main >= 0 && from < 0 && Word(i, "from")) from = i;
                else if (Word(i, "order") && Regex.IsMatch(q.Substring(i), @"^order\s+by\b", RegexOptions.IgnoreCase)) order = i;
                else if (order > 0 && (Word(i, "limit") || Word(i, "fetch") || Word(i, "offset"))) { if (limit < 0) limit = i; }
            }
            if (main < 0 || from < 0 || order < from || limit < 0) return null;
            if (Regex.IsMatch(q.Substring(main), @"^select\s+distinct\b", RegexOptions.IgnoreCase)) return null;
            var by = Regex.Replace(q.Substring(order, limit - order), @"^order\s+by\s+", "", RegexOptions.IgnoreCase);
            // the first ordering term
            int d = 0, end = by.Length; quote = '\0';
            for (var i = 0; i < by.Length; i++)
            {
                var c = by[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c is '\'' or '"' or '`') quote = c;
                else if (c == '(') d++;
                else if (c == ')') d--;
                else if (c == ',' && d == 0) { end = i; break; }
            }
            var expr = Regex.Replace(by.Substring(0, end).Trim(), @"\s+(asc|desc)?(\s+nulls\s+(first|last))?\s*$", "", RegexOptions.IgnoreCase).Trim();
            // an aggregate, or a plain (qualified) column such as a CTE's pc.power_count; the caller keeps the result only
            // when the added column is numeric
            var plain = Regex.Match(expr, @"^(?:[\w""`]+\.)?[""`]?(\w+)[""`]?$");
            if (!AggregateCall.IsMatch(expr) && !plain.Success) return null;
            var select = q.Substring(main, from - main);
            string Norm(string x) => Regex.Replace(x, @"\s+", "").ToLowerInvariant();
            if (Norm(select).Contains(Norm(expr))) return null;
            var m = Regex.Match(expr, @"^(count|sum|avg|min|max)\s*\(\s*(distinct\s+)?([\w.""`]+|\*)\s*\)$", RegexOptions.IgnoreCase);
            // a readable name: COUNT(DISTINCT hp.power_id) -> power_count, SUM(f.revenue) -> total_revenue
            string alias = "measure";
            if (plain.Success) alias = plain.Groups[1].Value.ToLowerInvariant();
            else if (m.Success)
            {
                var fn = m.Groups[1].Value.ToLowerInvariant();
                var col = Regex.Replace(m.Groups[3].Value.Split('.').Last().Trim('"', '`').ToLowerInvariant(), @"(^id_|_id$|^id$)", "");
                alias = m.Groups[3].Value == "*" || col.Length == 0 ? "count"
                    : fn switch { "count" => $"{col}_count", "sum" => $"total_{col}", "avg" => $"average_{col}", _ => $"{fn}_{col}" };
            }
            alias = Regex.Replace(alias, @"[^a-z0-9_]", "_");
            if (columns?.Any(c => string.Equals(c, alias, StringComparison.OrdinalIgnoreCase)) == true)
            {
                if (plain.Success) return null; // already returned under that name
                alias += "_value";
            }
            return q.Substring(0, from).TrimEnd() + $", {expr} AS {alias} " + q.Substring(from);
        }

        private async Task<EngineRun> RunCandidateAsync(ConnectionDB connection, EngineDraft draft, string dialect, int order)
        {
            var run = new EngineRun { Draft = draft, Order = order };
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

        public Task<string> SummarizeSqlAnswerAsync(SqlEngineAnswer answer, CancellationToken ct = default) => SummarizeAsync(answer, ct);

        private async Task<string> SummarizeAsync(SqlEngineAnswer a, CancellationToken ct)
        {
            var sample = new StringBuilder();
            sample.AppendLine(string.Join(" | ", a.Columns));
            foreach (var r in a.Rows.Take(15)) sample.AppendLine(string.Join(" | ", r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))));
            var prompt = $@"Answer the question in one or two plain sentences from the query result. Use only numbers in the result,
with thousands separators; round money to 2 decimals. If the result is empty, say no matching data was found and, if the
reading explains why (e.g. the period is outside the data), say so. No preamble.

QUESTION: ""{a.Question}""{(string.IsNullOrWhiteSpace(a.Previous) ? "" : $"\n(Follow-up to: \"{a.Previous}\". The reading says which of its filters still apply: name them in your answer, e.g. \"cancelled flights by month\". Never say the question gives no metric.)")}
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

        /// <summary>The ontology picture of an engine answer: the entities whose tables the query reads (in the order the query
        /// names them), the checked joins between them, and up to six neighbouring entities.</summary>
        private static ValuePulse.Backend.Models.API.Semantic.OntologyTracePreview EnginePreview(Catalog catalog, Catalog scoped, string sql, string reading)
        {
            var preview = new ValuePulse.Backend.Models.API.Semantic.OntologyTracePreview { Reading = reading };
            int Position(CatalogEntity e)
            {
                var bare = e.TableName?.Split('.').Last().Trim('"', '`', '[', ']');
                if (string.IsNullOrWhiteSpace(bare)) return -1;
                var m = Regex.Match(sql, $@"(?<![\w]){Regex.Escape(bare)}(?![\w])", RegexOptions.IgnoreCase);
                return m.Success ? m.Index : -1;
            }
            var used = scoped.Entities.Select(e => (e, pos: Position(e))).Where(x => x.pos >= 0).OrderBy(x => x.pos).Select(x => x.e).ToList();
            if (used.Count == 0) return preview;
            // the panel draws numbered steps left to right: number the longest chain of joined entities (a branch such as
            // Colour - Superhero - Publisher becomes that chain), the other entities the query reads sit around it
            var adj = used.ToDictionary(e => e, _ => new HashSet<CatalogEntity>());
            foreach (var l in catalog.Links.Where(l => adj.ContainsKey(l.From) && adj.ContainsKey(l.To) && l.From != l.To)) { adj[l.From].Add(l.To); adj[l.To].Add(l.From); }
            List<CatalogEntity> best = new() { used[0] };
            void Walk(List<CatalogEntity> path)
            {
                if (path.Count > best.Count) best = path.ToList();
                foreach (var n in adj[path[^1]].Where(n => !path.Contains(n))) { path.Add(n); Walk(path); path.RemoveAt(path.Count - 1); }
            }
            if (used.Count <= 12) foreach (var start in used) Walk(new List<CatalogEntity> { start });
            var step = 0;
            foreach (var e in best)
                preview.Nodes.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyTraceNode
                    { Id = e.Entity.Id, Name = e.Entity.Name, Table = e.TableName, Step = ++step, Symbol = e.Entity.Symbol, Color = e.Entity.Color });
            foreach (var e in used.Where(e => !best.Contains(e)))
                preview.Nodes.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyTraceNode
                    { Id = e.Entity.Id, Name = e.Entity.Name, Table = e.TableName, Symbol = e.Entity.Symbol, Color = e.Entity.Color });
            var onPath = used.ToHashSet();
            foreach (var l in catalog.Links.Where(l => onPath.Contains(l.From) && onPath.Contains(l.To)))
                preview.Edges.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyTraceEdge
                {
                    From = l.From.Entity.Id, To = l.To.Entity.Id, Label = Humanize(l.Verb), OnPath = true,
                    Keys = string.Join(", ", LinkPairs(l.To, l.From, l.Rel).Select(p => $"{l.From.TableName}.{p.RightCol} = {l.To.TableName}.{p.LeftCol}")),
                });
            var neighbours = new HashSet<CatalogEntity>();
            foreach (var l in catalog.Links)
            {
                var inFrom = onPath.Contains(l.From); var inTo = onPath.Contains(l.To);
                if (inFrom == inTo) continue;
                var other = inFrom ? l.To : l.From;
                if (!neighbours.Contains(other) && neighbours.Count >= 6) continue;
                if (neighbours.Add(other))
                    preview.Nodes.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyTraceNode { Id = other.Entity.Id, Name = other.Entity.Name, Table = other.TableName, Symbol = other.Entity.Symbol, Color = other.Entity.Color });
                preview.Edges.Add(new ValuePulse.Backend.Models.API.Semantic.OntologyTraceEdge { From = l.From.Entity.Id, To = l.To.Entity.Id, Label = Humanize(l.Verb) });
            }
            return preview;
        }

        // ------------------------------------------------------------------ looking at the data

        private sealed class EngineScope
        {
            public Catalog Catalog { get; set; }
            public ConnectionDB Connection { get; set; }
            public string Dialect { get; set; }
            /// <summary>The query that answered the previous turn (follow-ups), so its filters can be kept.</summary>
            public string PreviousSql { get; set; }
            /// <summary>(entity, column) -> stored values the question mentions. Per question, so never kept on the cached catalog.</summary>
            public System.Collections.Concurrent.ConcurrentDictionary<(CatalogEntity, string), List<string>> Matches { get; } = new();
        }

        private const long EngineScanRowLimit = 5_000_000; // don't scan bigger tables for question values (warehouse cost)
        private static readonly HashSet<string> GramStopwords = new(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "with", "what", "which", "who", "whom", "how", "many", "much", "are", "was", "were", "is", "of", "in",
            "on", "to", "from", "by", "list", "name", "names", "give", "show", "find", "all", "each", "per", "that", "this", "those",
            "these", "their", "there", "than", "has", "have", "had", "does", "did", "its", "it", "an", "a", "or", "not", "as", "at",
            "be", "please", "number", "total", "average", "percentage", "count", "refers", "evidence", "among", "between", "more",
            "less", "most", "least", "highest", "lowest", "top", "id", "year", "date", "value", "values",
        };

        private static string Limit(string sql, string dialect, int n) => dialect is "sqlserver" or "tsql"
            ? Regex.Replace(sql, @"^SELECT\s+(DISTINCT\s+)?", m => $"SELECT {m.Groups[1].Value}TOP {n} ", RegexOptions.IgnoreCase)
            : sql + $" LIMIT {n}";

        private static string Lit(string v) => "'" + v.Replace("'", "''") + "'";

        private static bool Scannable(CatalogEntity e, ColumnVertex c) =>
            IsTextType(c.DataType) && !e.Hidden.Contains(c.Name) && !IsAuditColumn(c.Name)
            && (c.DataProfile?.Rows is not long rows || rows <= EngineScanRowLimit);

        /// <summary>Up to 3 distinct real values of every column, from one small row sample per table (cached 6 h), so the
        /// model sees each column's shape: number formats, codes, dates stored as text, casing.</summary>
        private async Task AddExamplesAsync(Catalog scoped, ConnectionDB connection, string dialect)
        {
            using var gate = new SemaphoreSlim(4);
            await Task.WhenAll(scoped.Entities.Where(e => e.Examples.IsEmpty).Select(async e =>
            {
                var key = $"engine-examples:{e.TableId}";
                if (!_cache.TryGetValue(key, out Dictionary<string, List<string>> ex))
                {
                    await gate.WaitAsync();
                    try
                    {
                        var res = await ExecuteRawSqlAsync(connection, Limit($"SELECT * FROM {QuoteIdentifier(e.TableName, dialect)}", dialect, 200), dialect, 200, 0);
                        var cols = res?.Output?.Columns?.Data?.Select(c => c.Name).ToList();
                        var rows = res?.Output?.Rows?.Data;
                        ex = new(StringComparer.OrdinalIgnoreCase);
                        if (cols != null && rows != null)
                            for (var i = 0; i < cols.Count; i++)
                            {
                                var vals = rows.Select(r => i < r.Count ? Convert.ToString(r[i] is JsonElement je ? je.ToString() : r[i], CultureInfo.InvariantCulture) : null)
                                    .Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().Take(3).Select(v => Trim(v.Replace("\n", " "), 32)).ToList();
                                if (vals.Count > 0) ex[cols[i]] = vals;
                            }
                        _cache.Set(key, ex, TimeSpan.FromHours(6));
                    }
                    catch (Exception x) { _logger.LogInformation(x, "SQL engine: examples for {Table} skipped", e.TableName); ex = null; }
                    finally { gate.Release(); }
                }
                if (ex != null) foreach (var kv in ex) e.Examples.TryAdd(kv.Key, kv.Value);
            }));
        }

        /// <summary>The question's phrases (1-4 words, and quoted values from its hints) looked up case-insensitively in every
        /// text column of the scoped tables: the stored spelling of each match goes next to its column. No model call.</summary>
        private async Task FindQuestionValuesAsync(EngineScope scope, string question)
        {
            if (string.IsNullOrWhiteSpace(question)) return;
            var tokens = Regex.Matches(question, @"[\p{L}\p{N}][\p{L}\p{N}'&\.\-/]*").Select(m => m.Value.TrimEnd('.', '\'', '-')).ToList();
            var grams = new HashSet<string>(StringComparer.Ordinal);
            for (var n = 1; n <= 4; n++)
                for (var i = 0; i + n <= tokens.Count; i++)
                {
                    var words = tokens.Skip(i).Take(n).ToList();
                    if (words.All(GramStopwords.Contains) || GramStopwords.Contains(words[0]) && n > 1 || GramStopwords.Contains(words[^1]) && n > 1) continue;
                    var g = string.Join(" ", words).ToLowerInvariant();
                    if (g.Length >= 3 && !Regex.IsMatch(g, @"^[\d\.\-/ ]+$")) grams.Add(g);
                }
            foreach (Match m in Regex.Matches(question, @"'([^']{2,60})'|""([^""]{2,60})"""))
                grams.Add((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToLowerInvariant());
            if (grams.Count == 0) return;
            var inList = string.Join(", ", grams.Take(200).Select(Lit));
            using var gate = new SemaphoreSlim(6);
            var work = scope.Catalog.Entities.SelectMany(e => e.Columns.Where(c => Scannable(e, c) && !e.ValueLists.ContainsKey(c.Name)).Select(c => (e, c)))
                .Select(async p =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        var col = QuoteIdentifier(p.c.Name, scope.Dialect);
                        var sql = Limit($"SELECT DISTINCT {col} AS v FROM {QuoteIdentifier(p.e.TableName, scope.Dialect)} WHERE LOWER({col}) IN ({inList})", scope.Dialect, 4);
                        var res = await ExecuteRawSqlAsync(scope.Connection, sql, scope.Dialect, 4, 0);
                        var vals = res?.Output?.Rows?.Data?.Select(r => Convert.ToString(r.FirstOrDefault(), CultureInfo.InvariantCulture)).Where(v => !string.IsNullOrEmpty(v)).ToList();
                        if (vals is { Count: > 0 }) scope.Matches[(p.e, p.c.Name)] = vals;
                    }
                    catch (Exception x) { _logger.LogDebug(x, "SQL engine: value lookup on {Column} skipped", p.c.Name); }
                    finally { gate.Release(); }
                }).ToList();
            await Task.WhenAny(Task.WhenAll(work), Task.Delay(TimeSpan.FromSeconds(6))); // a slow table never holds the answer up
        }

        /// <summary>For a candidate that found nothing: where the text values it filters on are really stored, and how.</summary>
        private async Task<string> LiteralHintsAsync(EngineScope scope, string sql)
        {
            var literals = Regex.Matches(sql, @"'((?:[^']|'')+)'").Select(m => m.Groups[1].Value.Replace("''", "'").Trim('%'))
                .Where(v => v.Length >= 2 && !Regex.IsMatch(v, @"^[\d\.\-/:% ]+$")).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
            if (literals.Count == 0) return "";
            var cols = scope.Catalog.Entities.SelectMany(e => e.Columns.Where(c => Scannable(e, c)).Select(c => (e, c)))
                // the columns the query filters on first
                .OrderByDescending(p => Regex.IsMatch(sql, $@"\b{Regex.Escape(p.c.Name)}\b", RegexOptions.IgnoreCase)).Take(24).ToList();
            var found = new System.Collections.Concurrent.ConcurrentBag<string>();
            using var gate = new SemaphoreSlim(6);
            var work = literals.SelectMany(lit => cols.Select(async p =>
            {
                await gate.WaitAsync();
                try
                {
                    var col = QuoteIdentifier(p.c.Name, scope.Dialect);
                    var q = Limit($"SELECT DISTINCT {col} AS v FROM {QuoteIdentifier(p.e.TableName, scope.Dialect)} WHERE LOWER({col}) LIKE {Lit("%" + lit.ToLowerInvariant() + "%")}", scope.Dialect, 3);
                    var res = await ExecuteRawSqlAsync(scope.Connection, q, scope.Dialect, 3, 0);
                    var vals = res?.Output?.Rows?.Data?.Select(r => Convert.ToString(r.FirstOrDefault(), CultureInfo.InvariantCulture)).Where(v => !string.IsNullOrEmpty(v)).ToList();
                    if (vals is { Count: > 0 }) found.Add($"'{lit}' -> {p.e.TableName.Split('.').Last().Trim('"', '`', '[', ']')}.{p.c.Name}: {string.Join(", ", vals.Select(v => $"'{Trim(v, 40)}'"))}");
                }
                catch { /* best effort */ }
                finally { gate.Release(); }
            })).ToList();
            await Task.WhenAny(Task.WhenAll(work), Task.Delay(TimeSpan.FromSeconds(6)));
            return found.IsEmpty ? "" : "\nStored values that contain the text values you filtered on (use these spellings and columns):\n" + string.Join("\n", found.Take(10));
        }

        private static string MentionsText(EngineScope scope) => string.Join("\n", scope.Matches
            .OrderBy(kv => kv.Key.Item1.TableName).ThenBy(kv => kv.Key.Item2)
            .Select(kv => $"- {kv.Key.Item1.TableName.Split('.').Last().Trim('\"', '`', '[', ']')}.{kv.Key.Item2}: {string.Join(", ", kv.Value.Select(v => $"'{v}'"))}"));

        /// <summary>Profile of a column in a few words: distinct count, empties, range, format.</summary>
        private static string ProfileText(ColumnVertex c)
        {
            var p = c.DataProfile;
            if (p == null) return null;
            var parts = new List<string>();
            if (p.Distinct is long d) parts.Add($"{d:N0} distinct");
            if (p.EmptyPct is double empty) parts.Add(empty > 0 ? $"{empty:0.#}% empty" : "never empty");
            if (!string.IsNullOrEmpty(p.Min) && !string.IsNullOrEmpty(p.Max) && p.Min != p.Max) parts.Add($"'{Trim(p.Min, 24)}'..'{Trim(p.Max, 24)}'");
            if (!string.IsNullOrEmpty(p.Format)) parts.Add($"format {p.Format}");
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        private static IEnumerable<ColumnVertex> ScopedColumns(Catalog scoped, string name) =>
            scoped.Entities.SelectMany(e => e.Columns).Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        // NULLs sort as the largest value in PostgreSQL / Oracle / Snowflake, as the smallest in MySQL / SQLite / SQL Server / BigQuery
        private static bool NullsSortHigh(string dialect) => dialect is "postgres" or "postgresql" or "oracle" or "snowflake";

        /// <summary>"The most / least X" picked with ORDER BY X ... LIMIT on a column that has empty values, in the direction
        /// where NULLs come first: the answer would be a NULL row.</summary>
        private static string SortKeyNullProblem(string sql, Catalog scoped, string dialect)
        {
            var m = Regex.Match(sql, @"ORDER\s+BY\s+(?:[\w""`\[\]]+\.)?[""`\[]?(\w+)[""`\]]?\s*(ASC|DESC)?\s*(NULLS\s+(?:FIRST|LAST))?[^;]*?\bLIMIT\b", RegexOptions.IgnoreCase);
            if (!m.Success || m.Groups[3].Success) return null;
            var col = m.Groups[1].Value;
            var desc = string.Equals(m.Groups[2].Value, "DESC", StringComparison.OrdinalIgnoreCase);
            if (desc != NullsSortHigh(dialect)) return null; // NULLs land at the end in this direction
            if (Regex.IsMatch(sql, $@"\b{Regex.Escape(col)}[""`\]]?\s+IS\s+NOT\s+NULL", RegexOptions.IgnoreCase)) return null;
            var c = ScopedColumns(scoped, col).FirstOrDefault(x => x.DataProfile is { Rows: > 0 } p && p.NonNull < p.Rows);
            return c == null ? null
                : $"It picks rows with ORDER BY {col} {(desc ? "DESC" : "ASC")} ... LIMIT, but {col} is empty in {c.DataProfile.EmptyPct:0.#}% of rows and NULLs sort first in that direction here: add {col} IS NOT NULL.";
        }

        private static string Shape(string v) => new(v.Select(ch => char.IsDigit(ch) ? '9' : char.IsLetter(ch) ? 'a' : ch).ToArray());

        /// <summary>A text column with a profiled format (dates or codes stored as text) compared with a literal of another shape.</summary>
        private static string TextFormatProblem(string sql, Catalog scoped)
        {
            foreach (var c in scoped.Entities.SelectMany(e => e.Columns).Where(c => IsTextType(c.DataType) && c.DataProfile is { Format.Length: > 0, Min.Length: > 0 }))
            {
                var name = Regex.Escape(c.Name);
                if (Regex.IsMatch(sql, $@"(CAST\s*\(\s*[\w\.""`]*{name}|{name}[""`]?\s*::|TO_DATE\s*\(\s*[\w\.""`]*{name}|STR_TO_DATE\s*\(\s*[\w\.""`]*{name}|SUBSTR(ING)?\s*\(\s*[\w\.""`]*{name})", RegexOptions.IgnoreCase)) continue;
                foreach (Match m in Regex.Matches(sql, $@"\b{name}[""`]?\s*(=|<>|!=|<=|>=|<|>|LIKE|BETWEEN)\s*'([^']*)'", RegexOptions.IgnoreCase))
                {
                    var lit = m.Groups[2].Value.Trim('%');
                    if (lit.Length == 0 || !lit.Any(char.IsDigit)) continue;
                    var (ls, ms) = (Shape(lit), Shape(c.DataProfile.Min));
                    if (ms.StartsWith(ls) || ls.StartsWith(ms)) continue;
                    return $"{c.Name} is stored as text like '{c.DataProfile.Min}' (format {c.DataProfile.Format}), but the query compares it with '{m.Groups[2].Value}'. Compare in the stored format.";
                }
            }
            return null;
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
