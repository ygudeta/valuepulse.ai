using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Investigations: answer a business question as a PATH through the ontology
    /// (e.g. Disruption at SLC → Flights it hit → Bookings on them → Passengers), with a real
    /// count, measures, breakdowns and worst-first examples at every step.
    /// <para>
    /// Guardrail design: the LLM never writes SQL here. It only picks entities, declared
    /// relationships, real columns and whitelisted operators from a catalog; every choice is
    /// validated (and the plan re-asked with the errors if needed). SQL is then compiled from
    /// verified join columns (<see cref="ResolveAllLinkColumns"/>) and metadata columns, so a
    /// hallucinated table, column, join or filter can't reach the database.
    /// </para>
    /// </summary>
    public partial class OntologyGraphExplorerService
    {
        private readonly OpenAIService _openAi;
        private readonly IMemoryCache _cache;

        private const int MaxInvestigationSteps = 5;
        private const int MaxPlanAttempts = 2;
        private const int InvestigationExamples = 5;
        private const int InvestigationBreakdownValues = 8;
        private static readonly TimeSpan InvestigationTtl = TimeSpan.FromHours(2);
        /// <summary>The same question on the same data within this window is answered from memory.</summary>
        private static readonly TimeSpan AnswerTtl = TimeSpan.FromMinutes(5);
        /// <summary>Bumped when an action writes to a product's data, so remembered answers about it are dropped.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> DataEpoch = new();
        public static void DataChanged(string productId) => DataEpoch.AddOrUpdate(productId, 1, (_, v) => v + 1);

        private static readonly AiModelRequestContext InvestigationLlm = new()
        {
            ComponentId = "ontology-investigation",
            ComponentName = "Ontology Investigation",
            TierKey = "tier1",
        };

        private static readonly HashSet<string> FilterOps = new(StringComparer.OrdinalIgnoreCase)
            { "=", "!=", "in", "not_in", ">", ">=", "<", "<=", "between", "contains", "is_null", "is_not_null" };
        private static readonly HashSet<string> MeasureAggs = new(StringComparer.OrdinalIgnoreCase)
            { "sum", "avg", "min", "max", "count_distinct" };

        // ------------------------------------------------------------------ public API

        public sealed class JoinSuggestion
        {
            public string Source { get; set; }
            public string Target { get; set; }
            /// <summary>Distinct source values sampled, and how many of them exist in the target column.</summary>
            public long Sampled { get; set; }
            public long Matched { get; set; }
            public double Overlap => Sampled == 0 ? 0 : Math.Round((double)Matched / Sampled, 3);
            /// <summary>Safe to use as the join: almost every value matches, and for numbers the names agree too
            /// (small numeric ids overlap by chance: flight_id 1..129 vs assignment_id 1..129).</summary>
            public bool Strong { get; set; }
        }

        private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
            { "id", "code", "number", "no", "num", "key", "name", "type", "status" };

        /// <summary>The names point at each other: same name, a shared meaningful word (assigned_tail / tail_number),
        /// or one names the other's table (aircraft_id in flight, airport_code in airport).</summary>
        private static bool NamesRelated(string a, string b, string tableA, string tableB)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            static string[] Tokens(string x) => (x ?? "").ToLowerInvariant().Split('_', ' ', '.').Where(t => t.Length > 1).ToArray();
            var ta = Tokens(a).Where(t => !GenericTokens.Contains(t)).ToHashSet();
            var tb = Tokens(b).Where(t => !GenericTokens.Contains(t)).ToHashSet();
            if (ta.Overlaps(tb)) return true;
            string Base(string table) => (table ?? "").Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant();
            return ta.Contains(Base(tableB)) || tb.Contains(Base(tableA));
        }

        /// <summary>
        /// Which columns join two entities, judged by the data: identifier-like column pairs of compatible types, each
        /// tested on up to 200 distinct source values (how many exist in the target column). Best overlap first.
        /// </summary>
        public async Task<List<JoinSuggestion>> SuggestJoinsAsync(string productId, string sourceKey, string targetKey, CancellationToken ct = default)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            var connection = await GetProductConnectionAsync(productId);
            if (ontology?.Content?.Entities == null || connection == null) return new();
            BusinessEntity Find(string k) => ontology.Content.Entities.FirstOrDefault(e => e.ShortId == k || e.Id == k || e.Id == $"products.ontology.data.{k}.json");
            var se = Find(sourceKey); var te = Find(targetKey);
            if (se?.MappedTableIds?.Any() != true || te?.MappedTableIds?.Any() != true) return new();
            var dialect = GetDialect(connection);
            async Task<(string Table, IReadOnlyList<ColumnVertex> Cols)> Load(BusinessEntity e)
            {
                var id = e.MappedTableIds.First();
                var view = await _semanticViewRepo.GetLatestViewForTableAsync(id);
                return (await ResolveTableNameAsync(id, view), await SafeGetColumnsForTableAsync(id) ?? new List<ColumnVertex>());
            }
            var (st, sc) = await Load(se);
            var (tt, tc) = await Load(te);
            static string Family(string t) => IsNumericType(t) ? "num" : IsTextType(t) ? "text" : null;
            // pairs of compatible type where at least one side looks like an identifier (flight.origin = airport.iata_code);
            // both sides identifier-like first, then same-named, then the rest
            var candidates = (from a in sc
                              from b in tc
                              let fa = Family(a.DataType)
                              where fa != null && fa == Family(b.DataType)
                              let ia = IdentifierLike(a.Name)
                              let ib = IdentifierLike(b.Name)
                              where ia || ib
                              orderby (ia && ib ? 0 : 1), (string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                              select (a.Name, b.Name)).Distinct().Take(40).ToList();
            using var gate = new SemaphoreSlim(4);
            var results = await Task.WhenAll(candidates.Select(async c =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    string q(string x) => QuoteIdentifier(x, dialect);
                    // values of `fromCol` (up to 200 distinct) that exist in `toCol`
                    async Task<(long N, long M)> Check(string fromTable, string fromCol, string toTable, string toCol)
                    {
                        var sample = dialect == "sqlserver"
                            ? $"SELECT DISTINCT TOP 200 {q(fromCol)} AS v FROM {q(fromTable)} WHERE {q(fromCol)} IS NOT NULL"
                            : $"SELECT DISTINCT {q(fromCol)} AS v FROM {q(fromTable)} WHERE {q(fromCol)} IS NOT NULL LIMIT 200";
                        var res = await ExecuteRawSqlAsync(connection, $"SELECT COUNT(*) AS n, COUNT(t.k) AS m FROM ({sample}) s LEFT JOIN (SELECT DISTINCT {q(toCol)} AS k FROM {q(toTable)}) t ON s.v = t.k", dialect, 1, 0);
                        var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                        return row == null || row.Count < 2 ? (0, 0)
                            : (long.TryParse(row[0]?.ToString(), out var n) ? n : 0, long.TryParse(row[1]?.ToString(), out var m) ? m : 0);
                    }
                    // checked both ways: the referencing side's values are all on the other side, not the reverse
                    // (only a few of 2.7M flights appear in flight_event, but every flight_event.flight_id is a flight)
                    var fwd = await Check(st, c.Item1, tt, c.Item2);
                    var back = fwd.N > 0 && (double)fwd.M / fwd.N >= 0.9 ? (0, 0) : await Check(tt, c.Item2, st, c.Item1);
                    var best = back.Item1 > 0 && (double)back.Item2 / back.Item1 > (fwd.N == 0 ? 0 : (double)fwd.M / fwd.N) ? back : fwd;
                    var sug = new JoinSuggestion { Source = c.Item1, Target = c.Item2, Sampled = best.Item1, Matched = best.Item2 };
                    var numeric = IsNumericType(sc.First(x => x.Name == c.Item1).DataType);
                    sug.Strong = sug.Overlap >= 0.9 && sug.Sampled >= 3 && (!numeric || NamesRelated(c.Item1, c.Item2, st, tt));
                    return sug;
                }
                catch (Exception ex)
                {
                    _logger.LogInformation(ex, "Join check {A} = {B} failed", c.Item1, c.Item2);
                    return null;
                }
                finally { gate.Release(); }
            }));
            return results.Where(r => r != null && r.Matched > 0)
                .OrderByDescending(r => r.Strong).ThenByDescending(r => r.Overlap).ThenByDescending(r => r.Matched).Take(6).ToList();
        }

        public async Task<InvestigationResult> InvestigateAsync(string productId, InvestigationRequest request, CancellationToken ct = default)
        {
            var result = new InvestigationResult { Question = request?.Question?.Trim() };
            await UseViewerAsync(productId);
            if (string.IsNullOrWhiteSpace(result.Question))
                return Fail(result, "Ask a question to investigate.");

            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            if (ontology?.Content?.Entities == null)
                return Fail(result, "This product has no ontology yet.");
            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
                return Fail(result, "This product has no data connection, so there is nothing to query.");
            var dialect = GetDialect(connection);
            var total = System.Diagnostics.Stopwatch.StartNew();
            var answerKey = $"investigation-answer:{productId}:{(_viewerIsOwner ? "o" : "r")}:{EngineKey}:{request.Entity}:{request.Rows}:{request.Previous}:{ontology.Version}:"
                            + $"{DataEpoch.GetValueOrDefault(productId)}:{Regex.Replace(result.Question.ToLowerInvariant(), @"\s+", " ").Trim()}";
            if (_cache.TryGetValue(answerKey, out InvestigationResult remembered) && remembered != null)
            {
                if (request.OnPlanned != null && remembered.Steps.Count > 0)
                {
                    try { await request.OnPlanned(TracePreview(remembered)); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Ontology trace preview skipped"); }
                }
                remembered.Cached = true;
                remembered.Timings = new() { ["total"] = total.ElapsedMilliseconds };
                return remembered;
            }

            var catalog = await BuildCatalogAsync(ontology.Content);
            if (catalog.Entities.Count == 0)
                return Fail(result, "None of this ontology's entities are mapped to data yet.");
            await AddValueListsAsync(catalog, connection, dialect);

            // Plan -> validate -> (re-plan with the errors) -> compile.
            CompiledInvestigation compiled = null;
            InvestigationPlan plan = null;
            var feedback = new List<string>();
            string definitions = null;
            var planKey = $"investigation-plan:{productId}:{(_viewerIsOwner ? "o" : "r")}:{request.Entity}:{request.Previous}:{Regex.Replace(result.Question.ToLowerInvariant(), @"\s+", " ").Trim()}:{ontology.Version}";
            if (_cache.TryGetValue(planKey, out InvestigationPlan cachedPlan) && cachedPlan != null)
            {
                var errors = new List<string>();
                compiled = Compile(cachedPlan, catalog, dialect, errors);
                if (compiled != null) plan = cachedPlan;
            }
            result.Timings["catalog"] = total.ElapsedMilliseconds;
            var phase = System.Diagnostics.Stopwatch.StartNew();
            for (var attempt = 0; attempt < MaxPlanAttempts && compiled == null; attempt++)
            {
                plan = await PlanAsync(result.Question, request.Entity, catalog, feedback, ct, definitions ??= await DefinitionsAsync(productId), request.Previous);
                if (plan == null) { feedback = new() { "Your previous answer was not valid JSON in the required shape." }; continue; }
                plan.Question = result.Question;
                if (plan.Fits == false || plan.Steps == null || plan.Steps.Count == 0) break; // the planner says a path can't answer it
                var errors = new List<string>();
                compiled = Compile(plan, catalog, dialect, errors);
                if (compiled == null) feedback = errors;
                else _cache.Set(planKey, plan, TimeSpan.FromHours(1));
            }

            result.Timings["plan"] = phase.ElapsedMilliseconds;
            phase.Restart();
            if (compiled != null && request.OnPlanned != null)
            {
                try { await request.OnPlanned(TracePreview(catalog, compiled, plan?.Reading)); }
                catch (Exception ex) { _logger.LogDebug(ex, "Ontology trace preview skipped"); }
            }
            result.Reading = plan?.Reading;
            result.NotInData = plan?.NotInData?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new();
            if (plan?.Fits == false)
            {
                // not a path question: the caller's SQL answer handles it (chat falls back when Error is set)
                result.Error = "unfit";
                if (!string.IsNullOrWhiteSpace(plan.Misfit)) result.NotInData.Add(plan.Misfit);
                return result;
            }
            // chat: a single-table plan is left to the chat's own SQL answer (no queries, no summary call)
            var minSteps = request.MinSteps ?? 0;
            if (minSteps > 0 && (compiled == null || compiled.Steps.Count < minSteps && compiled.Ranking == null))
            {
                result.Error = compiled == null ? "no-path" : "single-step";
                return result;
            }
            if (compiled == null)
            {
                var why = plan?.Steps?.Count == 0
                    ? "The available data doesn't cover this question."
                    : "I couldn't build a reliable path through the data for this question" +
                      (feedback.Count > 0 ? $" ({feedback.First()})." : ".");
                _logger.LogWarning("Investigation failed for product {Product}: {Question} -> {Errors}", productId, LogSafe.Clean(result.Question), string.Join(" | ", feedback));
                result.Error = why;
                result.Summary = await SummarizeInvestigationAsync(result, ct) ?? why;
                result.Headline ??= why;
                return result;
            }

            compiled.ProductId = productId;
            compiled.Dialect = dialect;
            result.Id = Guid.NewGuid().ToString("N");
            _cache.Set(CacheKey(productId, result.Id), compiled, InvestigationTtl);
            await SavePlanAsync(productId, result.Id, plan);

            // Run every step (count + measures, breakdowns, examples), bounded concurrency.
            using var gate = new SemaphoreSlim(6);
            async Task<T> Gate<T>(Func<Task<T>> f) { await gate.WaitAsync(ct); try { return await f(); } finally { gate.Release(); } }

            // the ranking needs only the plan: run it alongside the steps instead of after them
            var rows = Math.Clamp(request.Rows ?? EvidenceRows, 1, 30);
            if (compiled.Ranking != null) compiled.Ranking.Top = Math.Max(compiled.Ranking.Top, rows);
            var rankingTask = compiled.Ranking != null ? Gate(() => RunRankingAsync(connection, dialect, compiled.Ranking)) : null;

            var stepTasks = compiled.Steps.Select(async step =>
            {
                var integrityTask = Gate(() => CheckIntegrityAsync(connection, dialect, step));
                var dto = new InvestigationStep
                {
                    Index = step.Index,
                    Entity = step.Entity.Id,
                    EntityName = step.Entity.Name,
                    Via = step.Via,
                    MatchedOn = step.MatchedOn,
                    Purpose = step.Purpose,
                    Filters = step.FilterTexts,
                    Columns = step.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(),
                    RankedBy = step.RankLabel,
                };
                var statsTask = Gate(() => RunStatsAsync(connection, dialect, step));
                var breakdownTasks = step.Breakdowns.Select(b => Gate(() => RunBreakdownAsync(connection, dialect, step, b))).ToList();
                var examplesTask = Gate(() => RunRowsAsync(connection, dialect, step, InvestigationExamples, 0));
                var datesTask = Gate(() => RunDateSpanAsync(connection, dialect, step));

                var (count, measures) = await statsTask;
                dto.Count = count;
                dto.Measures = measures;
                dto.Breakdowns = (await Task.WhenAll(breakdownTasks)).Where(b => b != null).ToList();
                dto.Examples = await examplesTask;
                dto.Dates = await datesTask;
                var (tableTotal, caveat) = await integrityTask;
                dto.TableTotal = tableTotal;
                dto.Caveat = caveat;
                if (step.Previous != null)
                {
                    var (prevTotal, prevMatched, ownTotal) = await Gate(() => CheckCoverageAsync(connection, dialect, step));
                    dto.Coverage = CoverageNote(step.Entity.Name, step.Previous.Entity.Name, string.Join("; ", step.FilterTexts), prevTotal, prevMatched, ownTotal, count);
                }
                return dto;
            }).ToList();

            result.Steps = (await Task.WhenAll(stepTasks)).OrderBy(s => s.Index).ToList();
            result.Timings["queries"] = phase.ElapsedMilliseconds;
            // A caveat on one hop makes every later count an upper bound too.
            var firstCaveat = result.Steps.FirstOrDefault(s => s.Caveat != null && s.Caveat.StartsWith("Shared ids"));
            if (firstCaveat != null)
                foreach (var later in result.Steps.Where(s => s.Index > firstCaveat.Index && s.Caveat == null))
                    later.Caveat = $"Upper bound: inherits the shared-id issue from step {firstCaveat.Index + 1}.";
            // "too broad" only makes sense when the question narrowed something: a whole-table count or total is exact
            var narrowed = compiled.Steps.Any(c => c.FilterTexts.Count > 0);
            foreach (var s in result.Steps.Where(s => narrowed && s.Count is long c && s.TableTotal is long t && t > 50 && c >= 0.8 * t
                                                      && compiled.Ranking?.Step.Index != s.Index))
                result.Warnings.Add($"Step {s.Index + 1} reaches {s.Count:N0} of all {s.TableTotal:N0} {s.EntityName} rows ({100.0 * s.Count / s.TableTotal:F0}%), so the trail is too broad to single anything out.");
            result.Warnings.AddRange(compiled.Warnings);
            foreach (var s in result.Steps)
                s.Sql = RowsSql(dialect, compiled.Steps.First(c => c.Index == s.Index), 50, 0, null);
            var system = SystemName(connection.Type, dialect);
            result.Source = string.IsNullOrWhiteSpace(connection.Name) ? system
                : string.IsNullOrWhiteSpace(system) || connection.Name.StartsWith(system, StringComparison.OrdinalIgnoreCase) ? connection.Name
                : $"{system} · {connection.Name}";
            if (rankingTask != null) result.Ranking = await rankingTask;
            result.Timings["ranking"] = phase.ElapsedMilliseconds;
            phase.Restart();
            var graphTask = result.Ranking?.Rows.Count > 0
                ? BuildRankedGraphAsync(connection, dialect, compiled, result.Ranking, rows)
                : BuildEvidenceGraphAsync(connection, dialect, compiled, rows);
            result.Summary = await SummarizeInvestigationAsync(result, ct) ?? BuildInvestigationFallback(result);
            result.Timings["summary"] = phase.ElapsedMilliseconds;
            result.Graph = await graphTask;
            result.Timings["graph"] = phase.ElapsedMilliseconds;
            if (EngineLabel != null) result.Source = $"{EngineLabel} on the Iceberg tables of {result.Source}";
            result.Headline ??= result.Summary;
            result.Timings["total"] = total.ElapsedMilliseconds;
            _logger.LogInformation("Investigation for product {Product} answered in {Total} ms (plan {Plan}, queries {Queries}, summary+graph {Graph})",
                productId, result.Timings["total"], result.Timings["plan"], result.Timings["queries"], result.Timings["graph"]);
            if (result.Error == null) _cache.Set(answerKey, result, AnswerTtl);
            return result;
        }

        public async Task<ConceptDataResult> GetInvestigationStepRowsAsync(string productId, string investigationId, int step, int skip = 0, int limit = 50)
        {
            await UseViewerAsync(productId);
            if (!_cache.TryGetValue(CacheKey(productId, investigationId), out CompiledInvestigation compiled) || compiled == null)
                compiled = await RecompileAsync(productId, investigationId);
            if (compiled == null)
                return new ConceptDataResult(null, 0, new OntologyDataNotice
                {
                    Code = "investigation-expired",
                    Message = "This investigation has expired. Ask the question again to refresh it.",
                });
            var s = compiled.Steps.FirstOrDefault(x => x.Index == step);
            if (s == null) return new ConceptDataResult(null, 0, null);

            var connection = await GetProductConnectionAsync(productId);
            if (connection == null) return new ConceptDataResult(new List<OntologyItemRow>(), 0, null);
            limit = Math.Clamp(limit, 1, 200);
            var rows = await RunRowsAsync(connection, compiled.Dialect, s, limit, Math.Max(0, skip));
            var (count, _) = await RunStatsAsync(connection, compiled.Dialect, s, includeMeasures: false);
            return new ConceptDataResult(rows, count ?? rows.Count, null);
        }

        private static string CacheKey(string productId, string id) => $"investigation:{productId}:{id}";

        // ------------------------------------------------------------------ saved plans (answers in saved chats keep working)

        private const string PlanCollection = "OntologyInvestigationPlan";
        private static bool _planCollectionReady;

        private sealed class SavedPlanDoc : ValuePulse.Backend.Models.Graph.Base.ArangoVertex
        {
            [System.Text.Json.Serialization.JsonPropertyName("productId")] public string ProductId { get; set; } = "";
            [System.Text.Json.Serialization.JsonPropertyName("plan")] public string Plan { get; set; } = "";
            [System.Text.Json.Serialization.JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
        }

        /// <summary>Keeps the plan behind an answer (never SQL: it is compiled again, validated, for whoever opens it).</summary>
        private async Task SavePlanAsync(string productId, string id, InvestigationPlan plan)
        {
            try
            {
                if (!_planCollectionReady)
                {
                    try { await _arango.CreateCollectionAsync(PlanCollection); }
                    catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
                    _planCollectionReady = true;
                }
                await _arango.UpsertVertexAsync(PlanCollection, id, new SavedPlanDoc { Key = id, ProductId = productId, Plan = JsonSerializer.Serialize(plan) });
            }
            catch (Exception ex) { _logger.LogInformation(ex, "Investigation plan {Id} not saved", id); }
        }

        /// <summary>The in-memory copy is gone (restart, 2 h): rebuild it from the saved plan against today's ontology and data.</summary>
        private async Task<CompiledInvestigation> RecompileAsync(string productId, string id)
        {
            try
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(id ?? "", "^[a-f0-9]{32}$")) return null;
                var doc = await _arango.GetVertexByKeyAsync<SavedPlanDoc>(PlanCollection, id);
                if (doc == null || doc.ProductId != productId || string.IsNullOrEmpty(doc.Plan)) return null;
                var plan = JsonSerializer.Deserialize<InvestigationPlan>(doc.Plan);
                var ontology = await _arango.GetOntologyByProductIdAsync(productId);
                var connection = await GetProductConnectionAsync(productId);
                if (plan == null || ontology?.Content?.Entities == null || connection == null) return null;
                var dialect = GetDialect(connection);
                var catalog = await BuildCatalogAsync(ontology.Content); // this viewer's catalog: hidden entities stay hidden
                await AddValueListsAsync(catalog, connection, dialect);
                var errors = new List<string>();
                var compiled = Compile(plan, catalog, dialect, errors);
                if (compiled == null) return null;
                compiled.ProductId = productId;
                compiled.Dialect = dialect;
                _cache.Set(CacheKey(productId, id), compiled, InvestigationTtl);
                return compiled;
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Investigation {Id} could not be rebuilt", LogSafe.Clean(id));
                return null;
            }
        }

        private static InvestigationResult Fail(InvestigationResult r, string message)
        {
            r.Error = message;
            r.Summary = message;
            return r;
        }

        // ------------------------------------------------------------------ catalog

        private sealed class CatalogEntity
        {
            public BusinessEntity Entity { get; set; }
            public string TableId { get; set; }
            public string TableName { get; set; }
            public SemanticViewVertex View { get; set; }
            public IReadOnlyList<ColumnVertex> Columns { get; set; }
            public string Pk { get; set; }
            /// <summary>Every value of short-list text columns (impact: Origin, Destination), so filters use real values.</summary>
            public Dictionary<string, List<string>> ValueLists { get; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>First and last date of each date column, so "September" or "last month" resolve to a year the data has.</summary>
            public Dictionary<string, string[]> DateRanges { get; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>Columns this viewer may not see: not offered to the planner, not usable in filters/measures/rankings.</summary>
            public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>SQL engine: a few real values of every column (from a small row sample), so the model sees each column's shape.</summary>
            public System.Collections.Concurrent.ConcurrentDictionary<string, List<string>> Examples { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private const int MaxValueList = 12;

        /// <summary>
        /// The complete value list of each text column that has few values (profiled values when the catalog has them,
        /// else one grouped query per column, cached for 6 hours). The planner sees them and a filter on a value
        /// that doesn't exist is sent back to it, instead of silently counting nothing.
        /// </summary>
        private async Task AddValueListsAsync(Catalog catalog, ConnectionDB connection, string dialect)
        {
            using var gate = new SemaphoreSlim(6);
            var tasks = new List<Task>();
            foreach (var ce in catalog.Entities)
                foreach (var col in ce.Columns.Where(c => IsTextType(c.DataType) && !IdentifierLike(c.Name) && !ce.Hidden.Contains(c.Name)).Take(15))
                {
                    if (col.Values != null && col.DistinctValues is > 0 and <= MaxValueList && col.Values.Count >= col.DistinctValues)
                    {
                        ce.ValueLists[col.Name] = col.Values.Where(v => v.Value != null).Select(v => v.Value).ToList();
                        continue;
                    }
                    var key = $"value-list:{ce.TableId}:{col.Name}";
                    if (_cache.TryGetValue(key, out List<string> cached))
                    {
                        if (cached != null) ce.ValueLists[col.Name] = cached;
                        continue;
                    }
                    var (e, c) = (ce, col);
                    tasks.Add(Task.Run(async () =>
                    {
                        await gate.WaitAsync();
                        try
                        {
                            var q = QuoteIdentifier(c.Name, dialect);
                            var sql = dialect == "sqlserver"
                                ? $"SELECT TOP {MaxValueList + 1} {q} AS v FROM {QuoteIdentifier(e.TableName, dialect)} WHERE {q} IS NOT NULL GROUP BY {q}"
                                : $"SELECT {q} AS v FROM {QuoteIdentifier(e.TableName, dialect)} WHERE {q} IS NOT NULL GROUP BY {q} LIMIT {MaxValueList + 1}";
                            var res = await ExecuteRawSqlAsync(connection, sql, dialect, MaxValueList + 1, 0);
                            var vals = res?.Output?.Rows?.Data?.Select(r => r.FirstOrDefault()?.ToString()).Where(v => !string.IsNullOrEmpty(v)).ToList();
                            var list = vals != null && vals.Count <= MaxValueList ? vals : null;
                            _cache.Set(key, list, TimeSpan.FromHours(6));
                            if (list != null) lock (e.ValueLists) e.ValueLists[c.Name] = list;
                        }
                        catch (Exception ex) { _logger.LogInformation(ex, "Value list for {Column} skipped", c.Name); }
                        finally { gate.Release(); }
                    }));
                }
            foreach (var ce in catalog.Entities)
                foreach (var col in ce.Columns.Where(c => TemporalKind(c.DataType) != null && !ce.Hidden.Contains(c.Name)).Take(4))
                {
                    var key = $"date-range:{ce.TableId}:{col.Name}";
                    if (_cache.TryGetValue(key, out string[] range))
                    {
                        if (range != null) ce.DateRanges[col.Name] = range;
                        continue;
                    }
                    var (e, c) = (ce, col);
                    tasks.Add(Task.Run(async () =>
                    {
                        await gate.WaitAsync();
                        try
                        {
                            var q = QuoteIdentifier(c.Name, dialect);
                            var res = await ExecuteRawSqlAsync(connection, $"SELECT MIN({q}) AS lo, MAX({q}) AS hi FROM {QuoteIdentifier(e.TableName, dialect)}", dialect, 1, 0);
                            var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                            string Day(object v) => v switch
                            {
                                null or DBNull => null,
                                DateTime d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                                DateTimeOffset o => o.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                                _ => v.ToString()?.Length >= 10 ? v.ToString()[..10] : v.ToString(),
                            };
                            var r = row?.Count >= 2 && Day(row[0]) is { } lo && Day(row[1]) is { } hi ? new[] { lo, hi } : null;
                            _cache.Set(key, r, TimeSpan.FromHours(6));
                            if (r != null) lock (e.DateRanges) e.DateRanges[c.Name] = r;
                        }
                        catch (Exception ex) { _logger.LogInformation(ex, "Date range for {Column} skipped", c.Name); }
                        finally { gate.Release(); }
                    }));
                }
            await Task.WhenAll(tasks);
        }

        private sealed class CatalogLink
        {
            public CatalogEntity From { get; set; }
            public CatalogEntity To { get; set; }
            public string Verb { get; set; }
            public string Description { get; set; }
            public SemanticEdge Rel { get; set; }
        }

        private sealed class Catalog
        {
            public List<CatalogEntity> Entities { get; } = new();
            public List<CatalogLink> Links { get; } = new();

            public CatalogEntity Find(string idOrName) => string.IsNullOrWhiteSpace(idOrName) ? null : Entities.FirstOrDefault(e =>
                string.Equals(e.Entity.ShortId, idOrName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Entity.Id, idOrName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Entity.Name, idOrName, StringComparison.OrdinalIgnoreCase));
        }

        private async Task<Catalog> BuildCatalogAsync(BusinessOntology content)
        {
            var catalog = new Catalog();
            foreach (var e in content.Entities)
            {
                var tableId = e.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                if (tableId == null) continue;
                var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
                var tableName = await ResolveTableNameAsync(tableId, view);
                var columns = await SafeGetColumnsForTableAsync(tableId);
                if (columns == null || columns.Count == 0) continue; // can't validate anything against it
                if (EntityHidden(e)) continue; // owners only: the planner never sees it
                catalog.Entities.Add(new CatalogEntity
                {
                    Entity = e, TableId = tableId, TableName = tableName, View = view, Columns = columns,
                    Pk = ResolvePkColumnName(columns, view, tableName), Hidden = HiddenColumns(e, columns),
                });
            }
            foreach (var r in content.Relationships ?? new())
            {
                var from = catalog.Entities.FirstOrDefault(x => x.Entity.Id == r.SourceEntityId);
                var to = catalog.Entities.FirstOrDefault(x => x.Entity.Id == r.TargetEntityId);
                if (from == null || to == null) continue;
                // Only relationships the data can actually traverse are offered to the planner.
                if (LinkPairs(from, to, r).Count == 0) continue;
                catalog.Links.Add(new CatalogLink { From = from, To = to, Verb = r.RelationshipVerb, Description = r.Description, Rel = r });
            }
            return catalog;
        }

        /// <summary>Join pairs (column in <paramref name="next"/>, column in <paramref name="prev"/>).</summary>
        private static List<(string LeftCol, string RightCol)> LinkPairs(CatalogEntity next, CatalogEntity prev, SemanticEdge rel = null) =>
            BusinessPairs(DeclaredJoin(rel, next.Entity.Id, next.Columns, prev.Columns) ??
                          OnRealColumns(ResolveAllLinkColumns(next.Columns, next.TableName, next.TableId, next.View,
                                                prev.Columns, prev.TableName, prev.TableId, prev.View), next.Columns, prev.Columns), rel);

        /// <summary>A saved view join written with table aliases can come out the wrong way round (colour.eye_colour_id =
        /// superhero.id). Turns such a pair the way both tables have it, and drops one that fits neither way.</summary>
        private static List<(string LeftCol, string RightCol)> OnRealColumns(List<(string LeftCol, string RightCol)> pairs,
            IReadOnlyList<ColumnVertex> left, IReadOnlyList<ColumnVertex> right)
        {
            static string Real(IReadOnlyList<ColumnVertex> cols, string name) =>
                cols.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
            return pairs.Select(p => Real(left, p.LeftCol) is { } l && Real(right, p.RightCol) is { } r ? (LeftCol: l, RightCol: r)
                                    : (LeftCol: Real(left, p.RightCol), RightCol: Real(right, p.LeftCol)))
                .Where(p => p.LeftCol != null && p.RightCol != null).Distinct().ToList();
        }

        /// <summary>Row-lineage columns (who last edited / created a row, its validity period): a key two tables share through
        /// them links rows edited by the same person, not related business records (WWI: every table has LastEditedBy -> People).</summary>
        private static readonly System.Text.RegularExpressions.Regex AuditColumn = new(
            @"^(last_?)?(edited|created|modified|updated|changed|inserted|deleted)_?(by|by_?id|user(_?id)?)$|^valid_?(from|to)$|^(sys)?(start|end)_?time$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        internal static bool IsAuditColumn(string column) => !string.IsNullOrWhiteSpace(column) && AuditColumn.IsMatch(column.Trim('"', '`', '[', ']'));

        /// <summary>Drops audit-column join pairs. Kept only when they are the relationship's sole pairs and the relationship is
        /// about editing itself (e.g. "Person EDITED Order").</summary>
        private static List<(string LeftCol, string RightCol)> BusinessPairs(List<(string LeftCol, string RightCol)> pairs, SemanticEdge rel)
        {
            if (pairs == null || pairs.Count == 0) return pairs ?? new();
            var business = pairs.Where(p => !IsAuditColumn(p.LeftCol) && !IsAuditColumn(p.RightCol)).ToList();
            if (business.Count > 0) return business;
            var about = $"{rel?.RelationshipVerb} {rel?.Description}";
            return System.Text.RegularExpressions.Regex.IsMatch(about, @"\b(edit|creat|modif|updat|chang|author|maintain)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                ? pairs : new();
        }

        // ------------------------------------------------------------------ planning (LLM picks, never writes SQL)

        private sealed class InvestigationPlan
        {
            public string Reading { get; set; }
            public List<string> NotInData { get; set; } = new();
            public List<PlanStep> Steps { get; set; } = new();
            public PlanRanking Ranking { get; set; }
            /// <summary>False when the question needs a shape a path can't express (a split by date period, a metric for each
            /// row of an entity, a list of chosen columns, two condition groups compared): the SQL answer handles it.</summary>
            public bool? Fits { get; set; }
            public string Misfit { get; set; }
            /// <summary>The question asked, for naming a linking column the planner left out. Never saved with the plan:
            /// the column chosen from it is written into the step's Via.</summary>
            [System.Text.Json.Serialization.JsonIgnore]
            public string Question { get; set; }
        }

        /// <summary>Rank the rows of step `Step` by a count / total over the rows of a later step `By` (1-based).</summary>
        private sealed class PlanRanking
        {
            public int Step { get; set; }
            public int By { get; set; }
            public string Agg { get; set; }
            public string Column { get; set; }
            public string Label { get; set; }
            public string Dir { get; set; }
            public int? Top { get; set; }
        }

        private sealed class PlanStep
        {
            public string Entity { get; set; }
            /// <summary>The relationship verb or linking column(s) meant. A list is read as "a, b".</summary>
            [System.Text.Json.Serialization.JsonConverter(typeof(LooseViaConverter))]
            public string Via { get; set; }
            public string Purpose { get; set; }
            public List<PlanFilter> Filters { get; set; } = new();
            public List<PlanMeasure> Measures { get; set; } = new();
            /// <summary>Columns to group by. The planner sometimes writes {"column": …} objects instead of names: both are read.</summary>
            [System.Text.Json.Serialization.JsonConverter(typeof(LooseColumnListConverter))]
            public List<string> Breakdown { get; set; } = new();
            public PlanRank RankBy { get; set; }
            /// <summary>The planner deliberately walks through a shared entity (every flight at the airport, not only those affected).</summary>
            public bool Shared { get; set; }
            /// <summary>The planner deliberately matches through any of several columns that link the same two tables (departing OR arriving).</summary>
            public bool Any { get; set; }
        }

        /// <summary>
        /// Role-playing foreign keys (superhero.skin_colour_id, hair_colour_id, eye_colour_id all -> colour.id): joining through every
        /// pair ORs the roles together. Keeps the one pair whose column names the relationship (HAS_EYE_COLOUR -> eye_colour_id).
        /// Several candidates and no match is an error naming them. With <paramref name="any"/> the OR is meant: across the
        /// columns listed in <paramref name="roleText"/>, or all of them when it lists none.
        /// </summary>
        public static (List<(string LeftCol, string RightCol)> Pairs, string Error) NarrowRolePairs(
            List<(string LeftCol, string RightCol)> pairs, string roleText, bool any)
        {
            var columns = RoleColumns(pairs);
            if (columns == null) return (pairs, null);
            if (any)
            {
                var listed = ListedPairs(pairs, columns, roleText);
                return (listed.Count > 0 ? listed : pairs, null);
            }
            var text = NormName(roleText);
            var all = Enumerable.Range(0, pairs.Count).ToList();
            // The exact column (or its role) wins. Otherwise the longest role in the words: HAS_BILLING_ADDRESS also
            // contains "address", which must not make billing_address_id unreachable beside address_id.
            var hits = all.Where(i => NormName(columns[i]) == text || RoleName(columns[i]) == text).ToList();
            if (hits.Count != 1)
            {
                var contained = all.Where(i => RoleName(columns[i]) is { Length: > 0 } r && text.Contains(r)).ToList();
                hits = contained.Where(i => !contained.Any(o => RoleName(columns[o]) is var longer && RoleName(columns[i]) is var r && longer != r && longer.Contains(r))).ToList();
            }
            if (hits.Count == 1) return (new() { pairs[hits[0]] }, null);
            return (pairs, string.Join(", ", columns));
        }

        /// <summary>The column of each pair that tells the roles apart. Null for a single pair or a composite key (both sides differ).</summary>
        private static List<string> RoleColumns(List<(string LeftCol, string RightCol)> pairs)
        {
            if (pairs.Count < 2) return null;
            var sameLeft = pairs.All(p => string.Equals(p.LeftCol, pairs[0].LeftCol, StringComparison.OrdinalIgnoreCase));
            var sameRight = pairs.All(p => string.Equals(p.RightCol, pairs[0].RightCol, StringComparison.OrdinalIgnoreCase));
            return sameLeft == sameRight ? null : pairs.Select(p => sameLeft ? p.RightCol : p.LeftCol).ToList();
        }

        /// <summary>The pairs whose column (or role) is one of the names written in <paramref name="text"/> ("eye_colour_id, hair_colour_id").</summary>
        private static List<(string LeftCol, string RightCol)> ListedPairs(List<(string LeftCol, string RightCol)> pairs, List<string> columns, string text)
        {
            var names = System.Text.RegularExpressions.Regex.Split(text ?? "", @"[^\p{L}\p{Nd}_]+").Select(NormName).Where(n => n.Length > 0).ToHashSet();
            return pairs.Where((_, i) => names.Contains(NormName(columns[i])) || names.Contains(RoleName(columns[i]))).ToList();
        }

        private static string NormName(string s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

        private static string RoleName(string column) =>
            NormName(System.Text.RegularExpressions.Regex.Replace(column ?? "", "_?id$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        /// <summary>
        /// The role-playing column the words name, when via and the verb don't (a draft ontology's generic HAS_COLOUR edge):
        /// "blue eyes" or "blue-eyed" -> eye_colour_id. A column is named when the words that set it apart from the other
        /// candidates are all in <paramref name="text"/>. A word that also appears in another column of the two tables proves
        /// nothing ("departure delay" is not the departure airport). Null unless exactly one column is named.
        /// </summary>
        public static string RoleColumnFromText(IReadOnlyList<string> candidates, IEnumerable<string> otherColumns, string text) =>
            RoleColumnsFromText(candidates, otherColumns, text) is { Count: 1 } one ? one[0] : null;

        /// <summary>Every candidate column the words name ("blue eyes or blue hair" -> both).</summary>
        private static List<string> RoleColumnsFromText(IReadOnlyList<string> candidates, IEnumerable<string> otherColumns, string text)
        {
            static HashSet<string> Words(string s) => System.Text.RegularExpressions.Regex
                .Split(System.Text.RegularExpressions.Regex.Replace(s ?? "", @"(?<=\p{Ll})(?=\p{Lu})", " "), @"[^\p{L}\p{Nd}]+")
                .Where(w => w.Length > 0).Select(w => w.ToLowerInvariant()).ToHashSet();
            var tokens = candidates.Select(Words).ToList();
            if (tokens.Count < 2) return new();
            var shared = tokens.Skip(1).Aggregate(new HashSet<string>(tokens[0]), (all, t) => { all.IntersectWith(t); return all; });
            var elsewhere = otherColumns.Where(c => !candidates.Contains(c, StringComparer.OrdinalIgnoreCase)).SelectMany(Words).ToHashSet();
            var said = Words(text);
            bool Said(string t) => said.Any(w => w == t || w == t + "s" || w == t + "es" || w == t + "d" || w == t + "ed" || w == t + t[^1] + "ed");
            return candidates.Where((_, i) =>
            {
                var own = tokens[i].Where(t => !shared.Contains(t) && t.Length > 2 && t is not ("from" or "the" or "for" or "and")).ToList();
                return own.Count > 0 && own.All(t => !elsewhere.Contains(t) && Said(t));
            }).ToList();
        }

        /// <summary>A list of column names written as strings, or as objects naming the column ({"column": "x"}, {"name": "x"}).</summary>
        private sealed class LooseColumnListConverter : System.Text.Json.Serialization.JsonConverter<List<string>>
        {
            public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var list = new List<string>();
                using var doc = JsonDocument.ParseValue(ref reader);
                var root = doc.RootElement;
                IEnumerable<JsonElement> items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : new[] { root };
                foreach (var e in items)
                {
                    string? name = e.ValueKind switch
                    {
                        JsonValueKind.String => e.GetString(),
                        JsonValueKind.Object => new[] { "column", "name", "col", "field", "Column", "Name" }
                            .Select(k => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null)
                            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                            ?? e.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).Select(p => p.Value.GetString()).FirstOrDefault(),
                        JsonValueKind.Number => e.GetRawText(),
                        _ => null,
                    };
                    if (!string.IsNullOrWhiteSpace(name)) list.Add(name!);
                }
                return list;
            }

            public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options) =>
                JsonSerializer.Serialize(writer, value, options);
        }

        private sealed class LooseViaConverter : System.Text.Json.Serialization.JsonConverter<string>
        {
            public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                string.Join(", ", new LooseColumnListConverter().Read(ref reader, typeof(List<string>), options));

            public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
        }

        private sealed class PlanFilter
        {
            public string Column { get; set; }
            /// <summary>Match on ANY of these columns (e.g. departure_airport OR arrival_airport).</summary>
            public List<string> Columns { get; set; }
            public string Op { get; set; }
            public JsonElement Value { get; set; }
        }

        private sealed class PlanMeasure
        {
            public string Column { get; set; }
            public string Agg { get; set; }
            public string Label { get; set; }
        }

        private sealed class PlanRank
        {
            public string Column { get; set; }
            public string Dir { get; set; }
        }

        /// <summary>
        /// The product's own business definitions (glossary KPIs and rules), so a word like "delayed" means the same thing
        /// on every run instead of whatever the planner picks that time.
        /// </summary>
        private async Task<string> DefinitionsAsync(string productId)
        {
            if (!long.TryParse(productId, out var pid)) return "";
            try
            {
                var glossary = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(_dbContext.Products).Where(p => p.Id == pid).Select(p => p.Glossary));
                var d = ValuePulse.Backend.API.Hubs.Dashboard.GlossaryParser.Parse(glossary);
                if (d.IsEmpty) return "";
                var lines = new List<string>();
                foreach (var k in d.Kpis.Take(25))
                    lines.Add($"- {k.Name}: {k.Meaning}{(string.IsNullOrWhiteSpace(k.Formula) ? "" : $" (formula: {k.Formula})")}");
                foreach (var r in d.Rules.Take(15)) lines.Add($"- Rule: {r}");
                return string.Join("\n", lines);
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Glossary for product {Product} not read", productId);
                return "";
            }
        }

        private async Task<InvestigationPlan> PlanAsync(string question, string startHint, Catalog catalog, List<string> feedback, CancellationToken ct, string definitions = "", string previous = null)
        {
            var entities = catalog.Entities.Select(e => new
            {
                id = e.Entity.ShortId ?? e.Entity.Id,
                name = e.Entity.Name,
                description = Truncate(e.Entity.Description, 160),
                columns = e.Columns
                    .Where(c => !string.IsNullOrEmpty(c.Name) && !e.Hidden.Contains(c.Name))
                    .OrderBy(c => c.OrdinalPosition ?? int.MaxValue)
                    .Take(60)
                    .Select(c => new
                    {
                        name = c.Name, type = c.DataType, label = c.SemanticProfile?.DisplayName,
                        // the complete list for short-list columns: filter on these exact values only
                        values = e.ValueLists.TryGetValue(c.Name, out var vl) ? vl : null,
                        // first and last date in the data
                        range = e.DateRanges.TryGetValue(c.Name, out var dr) ? dr : null,
                    }),
                // columns that exist but this person may not see (owners only)
                restricted = e.Hidden.Count > 0 ? e.Hidden.ToList() : null,
            });
            var links = catalog.Links.Select(l => new
            {
                from = l.From.Entity.ShortId ?? l.From.Entity.Id,
                verb = l.Verb,
                to = l.To.Entity.ShortId ?? l.To.Entity.Id,
                // several columns join the same two tables (skin/hair/eye colour): the planner names the one meant in "via"
                linkedBy = LinkPairs(l.From, l.To, l.Rel) is { Count: > 1 } lp ? lp.Select(p => $"{p.LeftCol} = {p.RightCol}").ToList() : null,
            });
            var hint = catalog.Find(startHint);
            var json = JsonSerializer.Serialize(new { entities, relationships = links });

            var prompt = $@"You plan data investigations over a business ontology. You do NOT write SQL.
Turn the question into a PATH of 1-{MaxInvestigationSteps} steps. Each step is one entity; each later step is reached from the
previous step through one of the listed relationships (either direction). Step 1 is where the question's
conditions start (e.g. the disruption at an airport), and the path walks toward what the question asks about
(e.g. the passengers affected). Rows at each step are only those linked to the previous step's rows.

QUESTION: ""{question}""{(string.IsNullOrWhiteSpace(previous) ? "" : $"\n(This is a follow-up in a chat. The previous question was: \"\"{previous}\"\". Carry over its subject, period and filters unless this question replaces them.)")}
{(hint != null ? $"The user is looking at: {hint.Entity.Name} (id {hint.Entity.ShortId ?? hint.Entity.Id}). Use it only if it fits the question." : "")}

{(string.IsNullOrWhiteSpace(definitions) ? "" : $"BUSINESS DEFINITIONS (certified by the product's owners: when the question uses one of these words, apply exactly this meaning and say so in reading)\n{definitions}\n")}
RULES
- Use ONLY entity ids, relationship verbs and column names from the CATALOG, spelled exactly.
- Filters: {{""column"", ""op"", ""value""}} (or {{""columns"": [...]}} to match ANY of several columns, e.g. origin OR destination) with op one of = != in not_in > >= < <= between contains is_null is_not_null.
  Values are literal data values (codes like ""SLC"", dates as ""YYYY-MM-DD"", lists for in/between). Text comparison is case-insensitive.
- Measures (numbers that make the bottom line): {{""column"", ""agg"": sum|avg|min|max|count_distinct, ""label""}} on numeric
  columns that matter for the question (revenue, delay minutes, cost, quantity, severity score...). Row counts are automatic.
- breakdown: up to 2 low-cardinality text columns per step worth splitting by (status, type, severity, tier...).
- rankBy: {{""column"", ""dir"": ""desc""|""asc""}} so examples show the worst/most important first (e.g. severity, delay, revenue).
- ranking: when the question asks WHICH / WHO / TOP items by a count or total of OTHER items tied to them (e.g. ""which ground
  stops caused the most cancellations"", ""which customers placed the most orders"", ""top routes by revenue""), put the items to
  rank in an earlier step, the counted items in a later step (with their filters, e.g. cancelled = 1), and add
  ""ranking"": {{""step"": <1-based step of the items>, ""by"": <later step>, ""agg"": ""count""|""sum""|""avg""|""max"", ""column"": null
  or a numeric column of the ""by"" step for sum/avg/max, ""label"": ""what the number is, e.g. Cancelled flights"", ""top"": 10}}.
  Use rankBy instead when the value is a column of the item itself.
  ""X by Y"" where Y is an entity (""delayed departures by airport"", ""orders by customer"", ""revenue by route"") is a ranking too:
  Y's step ranked by the count or total of X (the steps as above), not a breakdown of Y by one of its columns.
- map: when the question asks for a map (""on a map"", ""map them"", ""where are"") rank the places (the entity with latitude /
  longitude columns) with ""ranking"" — only ranked places are drawn on the map.
- Dates: today is {DateTime.UtcNow:yyyy-MM-dd}. Date columns show their ""range"" (first and last date in the data). A month, season or
  event named without a year (""September"", ""the hurricane"", ""last winter"") means the one inside that range — never a year outside it.
  ""Today"", ""yesterday"", ""last 7 days"" are relative to today.
- Prefer the path that records the link itself (an event, an assignment, a booking: ""Ground Event CAUSES Flight Event
  IMPACTED_BY Flight"") over a shared place or date (""Ground Event OCCURS_AT Airport, Flight ... Airport""): going through the
  shared entity reaches every row there, not the ones affected. If the question really means everything at that place, set
  ""shared"": true on that step and say so in reading.
- When two entities are linked in several ways (a relationship with ""linkedBy"" columns: superhero skin_colour_id / hair_colour_id /
  eye_colour_id = colour.id; flight DEPARTS_FROM / ARRIVES_AT airport), set ""via"" to the verb or the linking column the question
  means (""blue eyes"" -> ""eye_colour_id"", ""blue hair"" -> ""hair_colour_id""). When the verb is the same for all of
  them (HAS_COLOUR), use the column. Keep the step for the things being counted; never drop it. Only when the
  question means any of them (""flights at Denver"", departing or arriving), set ""any"": true on that step. When it
  means any of only some of them (""blue eyes or blue hair""), also list just those columns in ""via"":
  ""eye_colour_id, hair_colour_id"".
- If a link between the start and the target goes through an intermediate entity, include that step.
- Keep the path precise: when a condition from the question also applies to a later step (e.g. the airport also
  appears on flights as departure/arrival), repeat it there as a filter. Shared ids in source data can otherwise
  pull in unrelated rows.
- If part of the question is NOT recorded in any column (e.g. no column records rebooking), list it in notInData
  and, if a close proxy exists, use it and name it as a proxy in reading. Never pretend a proxy is the real thing.
- A standard metric that is computed FROM columns is in the data, not a proxy and not notInData: on-time rate = share of
  operated (not cancelled) flights whose arrival delay is 15 minutes or less; cancellation rate = cancelled / all flights;
  load factor = passengers / seats. The company's glossary or KPI definition wins when it has one. Never list such a
  metric as missing because no flag column exists.
- If nothing in the catalog can answer the question, return ""steps"": [] and explain in notInData.
- FIT: a path answers counts, totals and rankings along relationships. Set ""fits"": false (with ""misfit"": why, and ""steps"": [])
  when the question needs a shape a path can't express, and a SQL query will answer it instead:
  * a split or peak by a DATE PERIOD (per day/week/month/quarter/year, ""which day/month had the most"", trends over time);
  * a value for EACH row of an entity or group that isn't a single count/total ranking (average per customer, average order
    value by category, average of per-order totals);
  * a LIST of rows with chosen columns (""list the invoices with their ids and dates"", ""order details with customer names"");
  * two groups defined by conditions compared side by side (with vs without promotion), ratios between two computed totals;
  * the single earliest / latest / first row by a date or value (""the earliest opened account"").
  Otherwise ""fits"": true.
- ""restricted"" columns exist but this person may not see them: never use them; if the question needs one, say in notInData
  that it is restricted to the product's owners (not that it isn't recorded).

Return ONLY JSON:
{{""reading"": ""one plain-English sentence of how you read the question, including any proxy"",
  ""notInData"": [""...""],
  ""steps"": [{{""entity"": ""<id>"", ""via"": null | ""<VERB>"" | ""<linking column>"", ""purpose"": ""short why"",
              ""filters"": [], ""measures"": [], ""breakdown"": [], ""rankBy"": null, ""shared"": false, ""any"": false}}],
  ""ranking"": null, ""fits"": true, ""misfit"": null}}
{(feedback.Count > 0 ? "\nYOUR PREVIOUS PLAN WAS REJECTED. Fix exactly these problems:\n- " + string.Join("\n- ", feedback) : "")}

CATALOG
{json}";

            try
            {
                var raw = await _openAi.GetChatCompletionAsync(prompt, InvestigationLlm, ct);
                var block = ExtractJsonObject(raw);
                if (block == null) return null;
                return JsonSerializer.Deserialize<InvestigationPlan>(block, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation planning failed for question {Question}", LogSafe.Clean(question));
                return null;
            }
        }

        private static string ExtractJsonObject(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            // the first balanced object: replies sometimes add a second object or prose after it
            var start = raw.IndexOf('{');
            if (start < 0) return null;
            int depth = 0; bool inString = false, escaped = false;
            for (var i = start; i < raw.Length; i++)
            {
                var ch = raw[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (ch == '\\') escaped = true;
                    else if (ch == '"') inString = false;
                    continue;
                }
                if (ch == '"') inString = true;
                else if (ch == '{') depth++;
                else if (ch == '}' && --depth == 0) return raw.Substring(start, i - start + 1);
            }
            var end = raw.LastIndexOf('}');
            return end > start ? raw.Substring(start, end - start + 1) : null;
        }

        private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";

        // ------------------------------------------------------------------ validation + compilation

        private sealed class CompiledInvestigation
        {
            public string ProductId { get; set; }
            public string Dialect { get; set; }
            public List<CompiledStep> Steps { get; } = new();
            public List<string> Warnings { get; } = new();
            public CompiledRanking Ranking { get; set; }
        }

        private sealed class CompiledRanking
        {
            public CompiledStep Step { get; set; }
            public CompiledStep By { get; set; }
            public string Agg { get; set; }
            public string Label { get; set; }
            public string Sql { get; set; }
            public int Top { get; set; }
        }

        private sealed class CompiledStep
        {
            public int Index { get; set; }
            public CatalogEntity Source { get; set; }
            public BusinessEntity Entity => Source.Entity;
            public string Via { get; set; }
            public string Purpose { get; set; }
            /// <summary>"WITH s0 AS (...), ..., sN AS (...)" ending at this step.</summary>
            public string With { get; set; }
            public string Cte { get; set; }
            public List<string> FilterTexts { get; } = new();
            public List<(string Sql, string Label)> Measures { get; } = new();
            public List<(string Column, string Label)> Breakdowns { get; } = new();
            public string OrderBy { get; set; }
            public string RankLabel { get; set; }
            /// <summary>Columns of the previous step this step was matched on (to check they identify one row).</summary>
            public List<string> MatchedOnPrevious { get; } = new();
            /// <summary>The join columns the SQL used, as text ("superhero.eye_colour_id = colour.id").</summary>
            public string MatchedOn { get; set; }
            public CompiledStep Previous { get; set; }
            /// <summary>Join pairs to the previous step: (column here, column in the previous step).</summary>
            public List<(string LeftCol, string RightCol)> Pairs { get; } = new();
            /// <summary>Relationship verb and whether the previous step is its source (edge direction).</summary>
            public string Verb { get; set; }
            public bool PreviousIsSource { get; set; }
            /// <summary>The numeric column the step is ranked by (for sizing nodes).</summary>
            public string RankColumn { get; set; }
            /// <summary>This step's own filters as SQL, without the link to the previous step (to see what the link left out).</summary>
            public string OwnWhere { get; set; }
        }

        /// <summary>
        /// How many leading steps to drop: a start step with no condition of its own (no filter, measure, breakdown or rank, and
        /// not used by the ranking) adds nothing but the join, and the join silently shrinks the next step to the rows that
        /// happen to link back. "Split that by thrombosis grade" planned as Patient (all 1,238) -> Special Examination
        /// (thrombosis >= 1) counted 7 examinations instead of the 80 that exist, because most examinations have no
        /// patient record; started on the examinations it counts all 80.
        /// </summary>
        public static int LeadStepsToDrop(IReadOnlyList<bool> hasOwnCondition, int? rankingStep, int? rankingBy)
        {
            var drop = 0;
            while (drop < hasOwnCondition.Count - 1 && !hasOwnCondition[drop] && rankingStep != drop + 1 && rankingBy != drop + 1)
                drop++;
            return drop;
        }

        private static void DropUnconstrainedLead(InvestigationPlan plan)
        {
            if (plan?.Steps == null || plan.Steps.Count < 2) return;
            var drop = LeadStepsToDrop(plan.Steps.Select(st =>
                    st != null && ((st.Filters?.Count ?? 0) > 0 || (st.Measures?.Count ?? 0) > 0 || (st.Breakdown?.Count ?? 0) > 0 || st.RankBy?.Column != null)).ToList(),
                plan.Ranking?.Step, plan.Ranking?.By);
            if (drop == 0) return;
            plan.Steps.RemoveRange(0, drop);
            plan.Steps[0].Via = null;
            if (plan.Ranking != null) { plan.Ranking.Step -= drop; plan.Ranking.By -= drop; }
        }

        /// <summary>
        /// Plain words for a count that is only the linked part of the data, or null when nothing was left out.
        /// <paramref name="prevTotal"/>/<paramref name="prevMatched"/>: rows of the previous step, and those with any match here.
        /// <paramref name="ownTotal"/>/<paramref name="count"/>: rows here meeting this step's own filters, and those reached.
        /// </summary>
        public static string CoverageNote(string entity, string previous, string filters, long? prevTotal, long? prevMatched, long? ownTotal, long? count)
        {
            var parts = new List<string>();
            if (prevTotal is long pt && prevMatched is long pm && pm < pt)
                parts.Add($"{pt - pm:N0} of the {pt:N0} {previous} rows have no matching {entity} in the data, so they are not counted here.");
            if (ownTotal is long ot && count is long c && c < ot)
                parts.Add($"{ot:N0} {entity} rows{(string.IsNullOrWhiteSpace(filters) ? "" : $" with {filters}")} exist, but only {c:N0} are reached from {previous}.");
            return parts.Count == 0 ? null
                : $"Partial: {string.Join(" ", parts)} Read this count as the linked part, not a total.";
        }

        /// <summary>
        /// A path A -> Hub -> B through a shared entity (an airport, a store, a date) reaches every B row at that hub, not the
        /// ones A actually touched: "flights at the airports that had a ground stop" instead of "flights the ground stop hit".
        /// When the ontology also links A and B directly or through another entity, that path is the precise one: the plan is
        /// sent back unless the planner marked the step as deliberately shared (and says so in its reading).
        /// </summary>
        private static void CheckSharedHops(List<PlanStep> steps, Catalog catalog, List<string> errors)
        {
            var ents = steps.Select(st => catalog.Find(st.Entity)).ToList();
            CatalogLink Link(CatalogEntity x, CatalogEntity y) => catalog.Links.FirstOrDefault(l => l.From == x && l.To == y || l.From == y && l.To == x);
            // the columns of `mid` that the link to `other` joins on
            HashSet<string> MidCols(CatalogEntity mid, CatalogEntity other) =>
                Link(mid, other) is { } l
                    ? LinkPairs(mid, other, l.Rel).Select(p => p.LeftCol).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // a shared hub: both neighbours point at the same column(s) of it (its key), so it links everything at that hub
            bool IsHub(CatalogEntity a, CatalogEntity mid, CatalogEntity b)
            {
                var ca = MidCols(mid, a);
                return ca.Count > 0 && ca.Overlaps(MidCols(mid, b));
            }
            for (var i = 1; i + 1 < steps.Count; i++)
            {
                var (a, hub, b) = (ents[i - 1], ents[i], ents[i + 1]);
                if (a == null || hub == null || b == null || a == b || steps[i].Shared) continue;
                if (Link(a, hub) == null || Link(hub, b) == null || !IsHub(a, hub, b)) continue;
                string direct = null;
                if (Link(a, b) != null) direct = $"{a.Entity.Name} -> {b.Entity.Name}";
                else
                {
                    var via = catalog.Links.Where(l => l.From == a || l.To == a).Select(l => l.From == a ? l.To : l.From)
                        .FirstOrDefault(x => x != hub && x != a && x != b && Link(x, b) != null && !IsHub(a, x, b));
                    if (via != null) direct = $"{a.Entity.Name} -> {via.Entity.Name} -> {b.Entity.Name}";
                }
                if (direct == null) continue;
                errors.Add($"Steps {i}-{i + 2} go {a.Entity.Name} -> {hub.Entity.Name} -> {b.Entity.Name}, which reaches every {b.Entity.Name} " +
                           $"at the same {hub.Entity.Name}, not the ones linked to the {a.Entity.Name} rows. Use the direct path {direct}. " +
                           $"Only if the question really means all {b.Entity.Name} rows at that {hub.Entity.Name}, keep it and set \"shared\": true on step {i + 1} and say so in reading.");
            }
        }

        private CompiledInvestigation Compile(InvestigationPlan plan, Catalog catalog, string dialect, List<string> errors)
        {
            var steps = plan.Steps.Take(MaxInvestigationSteps).ToList();
            if (plan.Steps.Count > MaxInvestigationSteps)
                errors.Add($"Use at most {MaxInvestigationSteps} steps.");

            DropUnconstrainedLead(plan);
            steps = plan.Steps.Take(MaxInvestigationSteps).ToList();
            var compiled = new CompiledInvestigation();
            var ctes = new List<string>();
            CatalogEntity prev = null;
            CheckSharedHops(steps, catalog, errors);

            for (var i = 0; i < steps.Count; i++)
            {
                var ps = steps[i];
                var ce = catalog.Find(ps.Entity);
                if (ce == null) { errors.Add($"Step {i + 1}: entity \"{ps.Entity}\" is not in the catalog."); continue; }

                var cs = new CompiledStep { Index = i, Source = ce, Purpose = ps.Purpose, Cte = $"s{i}" };
                var conditions = new List<string>();

                if (prev != null)
                {
                    var between = catalog.Links.Where(l => l.From == prev && l.To == ce || l.From == ce && l.To == prev).ToList();
                    // The plan's via wins; with no via, several links between the same two entities are a choice the planner must make.
                    var link = between.FirstOrDefault(l => !string.IsNullOrEmpty(ps.Via) && string.Equals(l.Verb, ps.Via, StringComparison.OrdinalIgnoreCase));
                    // via may also name the linking column (eye_colour_id) while the catalog edge is generic (HAS_COLOUR).
                    if (link == null && !string.IsNullOrWhiteSpace(ps.Via))
                    {
                        var named = ps.Via.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        link = between.FirstOrDefault(l => LinkPairs(ce, prev, l.Rel).Any(p => named.Contains(p.LeftCol) || named.Contains(p.RightCol)));
                    }
                    if (link == null && between.Count > 1 && !ps.Any)
                    {
                        var verbs = between.Select(l => l.Verb).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        if (verbs.Count > 1)
                        {
                            errors.Add($"Step {i + 1}: {prev.Entity.Name} and {ce.Entity.Name} are linked in several ways ({string.Join(", ", verbs)}); " +
                                       "set via to the one meant, or set \"any\": true on the step if matching through any of them is meant.");
                            prev = ce;
                            continue;
                        }
                    }
                    link ??= between.FirstOrDefault();
                    if (link == null)
                    {
                        errors.Add($"Step {i + 1}: there is no relationship between {prev.Entity.Name} and {ce.Entity.Name}. Go through an entity that links them.");
                        prev = ce;
                        continue;
                    }
                    cs.Via = $"{link.From.Entity.Name} {Humanize(link.Verb)} {link.To.Entity.Name}";
                    var pairs = LinkPairs(ce, prev, link.Rel);
                    // The plan's via (a verb or the linking column) decides first; the verb alone is the fallback. Descriptions are not used:
                    // a generic HAS_COLOUR edge described for one role would silently pick that role for every question.
                    var (narrowed, narrowError) = NarrowRolePairs(pairs, ps.Via, ps.Any);
                    if (narrowError != null && !string.IsNullOrWhiteSpace(link.Verb))
                        (narrowed, narrowError) = NarrowRolePairs(pairs, link.Verb, ps.Any);
                    // neither names a column: the question itself may ("blue eyes"; with "any", "blue eyes or blue hair")
                    if (RoleColumns(pairs) is { } candidates && (narrowError != null || ps.Any && ListedPairs(pairs, candidates, ps.Via).Count == 0))
                    {
                        var others = ce.Columns.Concat(prev.Columns).Select(c => c.Name).ToList();
                        var named = RoleColumnsFromText(candidates, others, plan.Question);
                        if (ps.Any ? named.Count > 0 : named.Count == 1)
                        {
                            ps.Via = string.Join(", ", named); // the saved plan compiles the same way without the question
                            (narrowed, narrowError) = NarrowRolePairs(pairs, ps.Via, ps.Any);
                        }
                    }
                    if (narrowError != null)
                    {
                        errors.Add($"Step {i + 1}: {prev.Entity.Name} links to {ce.Entity.Name} through several columns ({narrowError}); " +
                                   "keep this step and set its via to the column meant, or set \"any\": true on it if matching through any of them is meant " +
                                   "(with via listing just the columns meant, if not all of them).");
                        prev = ce;
                        continue;
                    }
                    pairs = narrowed;
                    cs.MatchedOn = string.Join(", ", pairs.Select(p => $"{ce.TableName}.{p.LeftCol} = {prev.TableName}.{p.RightCol}"));
                    cs.MatchedOnPrevious.AddRange(pairs.Select(p => p.RightCol));
                    cs.Pairs.AddRange(pairs);
                    cs.Verb = link.Verb;
                    cs.PreviousIsSource = link.From == prev;
                    cs.Previous = compiled.Steps.LastOrDefault();
                    conditions.Add("(" + string.Join(" OR ", pairs.Select(p =>
                        $"{QuoteIdentifier(p.LeftCol, dialect)} IN (SELECT {QuoteIdentifier(p.RightCol, dialect)} FROM s{i - 1} WHERE {QuoteIdentifier(p.RightCol, dialect)} IS NOT NULL)")) + ")");
                }

                var own = new List<string>();
                foreach (var f in ps.Filters ?? new())
                {
                    var (sql, text, error) = CompileFilter(f, ce, dialect);
                    if (error != null) errors.Add($"Step {i + 1} ({ce.Entity.Name}): {error}");
                    else { conditions.Add(sql); own.Add(sql); cs.FilterTexts.Add(text); }
                }
                cs.OwnWhere = own.Count > 0 ? string.Join(" AND ", own) : null;

                foreach (var m in ps.Measures ?? new())
                {
                    var col = FindColumn(ce, m.Column);
                    if (col == null) { errors.Add($"Step {i + 1} ({ce.Entity.Name}): measure column \"{m.Column}\" doesn't exist."); continue; }
                    if (!MeasureAggs.Contains(m.Agg ?? "")) { errors.Add($"Step {i + 1}: measure agg \"{m.Agg}\" isn't allowed."); continue; }
                    var agg = m.Agg.ToLowerInvariant();
                    if (agg != "count_distinct" && !IsNumericType(col.DataType))
                    { errors.Add($"Step {i + 1} ({ce.Entity.Name}): \"{col.Name}\" is not numeric, so it can't be {agg}-ed."); continue; }
                    var q = QuoteIdentifier(col.Name, dialect);
                    var expr = agg == "count_distinct" ? $"COUNT(DISTINCT {q})" : $"{agg.ToUpperInvariant()}({q})";
                    cs.Measures.Add((expr, string.IsNullOrWhiteSpace(m.Label) ? $"{agg} of {Label(col)}" : m.Label.Trim()));
                }

                foreach (var b in (ps.Breakdown ?? new()).Take(2))
                {
                    var col = FindColumn(ce, b);
                    if (col == null) { errors.Add($"Step {i + 1} ({ce.Entity.Name}): breakdown column \"{b}\" doesn't exist."); continue; }
                    cs.Breakdowns.Add((col.Name, Label(col)));
                }

                if (ps.RankBy?.Column != null)
                {
                    var col = FindColumn(ce, ps.RankBy.Column);
                    if (col == null) errors.Add($"Step {i + 1} ({ce.Entity.Name}): rank column \"{ps.RankBy.Column}\" doesn't exist.");
                    else
                    {
                        var dir = string.Equals(ps.RankBy.Dir, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
                        cs.OrderBy = $"{QuoteIdentifier(col.Name, dialect)} {dir}";
                        if (IsNumericType(col.DataType)) cs.RankColumn = col.Name;
                        cs.RankLabel = $"{Label(col)} ({(dir == "DESC" ? "highest first" : "lowest first")})";
                    }
                }
                cs.OrderBy ??= ce.Pk != null ? QuoteIdentifier(ce.Pk, dialect) : null;

                var where = conditions.Count > 0 ? " WHERE " + string.Join(" AND ", conditions) : "";
                ctes.Add($"s{i} AS (SELECT * FROM {QuoteIdentifier(ce.TableName, dialect)}{where})");
                cs.With = "WITH " + string.Join(", ", ctes);
                compiled.Steps.Add(cs);
                prev = ce;
            }

            if (compiled.Steps.Count == 0 && errors.Count == 0) errors.Add("The plan has no usable steps.");
            if (errors.Count == 0 && plan.Ranking != null)
                compiled.Ranking = CompileRanking(plan.Ranking, compiled, dialect, errors);
            return errors.Count > 0 ? null : compiled;
        }

        private static (string Sql, string Text, string Error) CompileFilter(PlanFilter f, CatalogEntity ce, string dialect)
        {
            if (f.Columns?.Count > 1)
            {
                var parts = f.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Take(4)
                    .Select(c => CompileFilter(new PlanFilter { Column = c, Op = f.Op, Value = f.Value }, ce, dialect)).ToList();
                var bad = parts.FirstOrDefault(x => x.Error != null);
                if (bad.Error != null) return (null, null, bad.Error);
                return ("(" + string.Join(" OR ", parts.Select(x => x.Sql)) + ")", string.Join(" or ", parts.Select(x => x.Text)), null);
            }
            if (f.Columns?.Count == 1 && string.IsNullOrWhiteSpace(f.Column)) f.Column = f.Columns[0];
            var col = FindColumn(ce, f.Column);
            if (col == null) return (null, null, $"filter column \"{f.Column}\" doesn't exist in {ce.TableName}.");
            var op = (f.Op ?? "").Trim().ToLowerInvariant();
            if (!FilterOps.Contains(op)) return (null, null, $"filter operator \"{f.Op}\" isn't allowed.");

            var q = QuoteIdentifier(col.Name, dialect);
            var text = IsTextType(col.DataType);
            var label = Label(col);
            var values = JsonValues(f.Value);
            // a short-list column only has these values: a filter that matches none of them would count nothing
            if (text && ce.ValueLists.TryGetValue(col.Name, out var known) && known.Count > 0 && op is "=" or "in" or "contains")
            {
                var wanted = JsonValues(f.Value).Select(v => v?.ToString()?.Trim().ToLowerInvariant()).Where(v => !string.IsNullOrEmpty(v)).ToList();
                bool Hit(string w) => op == "contains" ? known.Any(k => k.ToLowerInvariant().Contains(w)) : known.Any(k => k.ToLowerInvariant() == w);
                if (wanted.Count > 0 && !wanted.Any(Hit))
                    return (null, null, $"{Label(col)} ({col.Name}) has only these values: {string.Join(", ", known)}. Use one of them, or drop the filter.");
            }
            var temporal = TemporalKind(col.DataType);
            string Lit(object v) => text ? ToSqlLiteral(v?.ToString()?.ToLowerInvariant())
                : temporal != null && v is string sv && TryDay(sv, out _) ? TemporalLiteral(sv, temporal, dialect) : ToSqlLiteral(v);
            var lhs = text ? $"LOWER({q})" : q;
            // a date-only bound on a date-and-time column means the whole day: "until July 31" includes July 31
            bool DayOnTime(object v, out DateTime day) { day = default; return temporal is "datetime" or "timestamp" && v is string sv && sv.Trim().Length == 10 && TryDay(sv, out day); }
            string NextDay(DateTime d) => TemporalLiteral(d.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), temporal, dialect);
            // 9999-12-31 (the open end of system-versioned "valid to" columns) has no next day: the upper bound is everything
            bool LastDay(DateTime d) => d.Date >= DateTime.MaxValue.Date;
            string Before(DateTime d) => LastDay(d) ? "1=1" : $"{lhs} < {NextDay(d)}";

            switch (op)
            {
                case "is_null": return ($"{q} IS NULL", $"{label} is empty", null);
                case "is_not_null": return ($"{q} IS NOT NULL", $"{label} is set", null);
                case "contains":
                    if (values.Count != 1) return (null, null, $"\"contains\" on {col.Name} needs one value.");
                    var pattern = "%" + values[0]?.ToString()?.ToLowerInvariant().Replace("%", "").Replace("_", "") + "%";
                    return ($"LOWER({q}) LIKE {ToSqlLiteral(pattern)}", $"{label} contains \"{values[0]}\"", null);
                case "in":
                case "not_in":
                    if (values.Count == 0) return (null, null, $"\"{op}\" on {col.Name} needs a list of values.");
                    var list = string.Join(", ", values.Select(Lit));
                    return ($"{lhs} {(op == "in" ? "IN" : "NOT IN")} ({list})",
                        $"{label} {(op == "in" ? "is one of" : "is not")} {string.Join(", ", values)}", null);
                case "between":
                    if (values.Count != 2) return (null, null, $"\"between\" on {col.Name} needs two values.");
                    if (DayOnTime(values[1], out var lastDay))
                        return ($"{lhs} >= {Lit(values[0])} AND {Before(lastDay)}", $"{label} between {values[0]} and {values[1]}", null);
                    return ($"{lhs} BETWEEN {Lit(values[0])} AND {Lit(values[1])}", $"{label} between {values[0]} and {values[1]}", null);
                default:
                    if (values.Count != 1 || values[0] == null) return (null, null, $"\"{op}\" on {col.Name} needs one value.");
                    var sqlOp = op == "!=" ? "<>" : op;
                    var word = op switch { "=" => "is", "!=" => "is not", ">" => "above", ">=" => "at least", "<" => "below", "<=" => "at most", _ => op };
                    if (DayOnTime(values[0], out var d))
                        switch (op)
                        {
                            // whole days on a date-and-time column
                            case "=": return ($"{lhs} >= {Lit(values[0])} AND {Before(d)}", $"{label} is {values[0]}", null);
                            case "<=": return (Before(d), $"{label} at most {values[0]}", null);
                            case ">": return (LastDay(d) ? "1=0" : $"{lhs} >= {NextDay(d)}", $"{label} after {values[0]}", null);
                        }
                    return ($"{lhs} {sqlOp} {Lit(values[0])}", $"{label} {word} {values[0]}", null);
            }
        }

        /// <summary>"date", "datetime" (no time zone) or "timestamp" for a date/time column type, else null.</summary>
        private static string TemporalKind(string type)
        {
            var t = (type ?? "").ToLowerInvariant();
            if (t.Contains("datetime") || t.Contains("timestamp_ntz") || t.Contains("without time zone") || t == "timestamp(6)") return "datetime";
            if (t.Contains("timestamp")) return "timestamp";
            if (t.Contains("date") && !t.Contains("update")) return "date";
            return null;
        }

        private static bool TryDay(string s, out DateTime d) =>
            DateTime.TryParse(s?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out d);

        /// <summary>
        /// A typed date/time literal the source understands, so strict engines don't reject a string compared with a date
        /// (Trino: flight_date BETWEEN '2026-09-24' ... fails). Transpiled per engine afterwards.
        /// </summary>
        private static string TemporalLiteral(string value, string kind, string dialect)
        {
            TryDay(value, out var d);
            var date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var stamp = d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (kind == "date") return dialect == "sqlserver" ? $"CAST('{date}' AS DATE)" : $"DATE '{date}'";
            if (dialect == "sqlserver") return $"CAST('{stamp}' AS DATETIME2)";
            return kind == "datetime" && dialect == "bigquery" ? $"DATETIME '{stamp}'" : $"TIMESTAMP '{stamp}'";
        }

        private static List<object> JsonValues(JsonElement v)
        {
            object One(JsonElement e) => e.ValueKind switch
            {
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            };
            return v.ValueKind switch
            {
                JsonValueKind.Array => v.EnumerateArray().Select(One).Where(x => x != null).ToList(),
                JsonValueKind.Undefined or JsonValueKind.Null => new List<object>(),
                _ => new List<object> { One(v) },
            };
        }

        private static ColumnVertex FindColumn(CatalogEntity ce, string name) =>
            string.IsNullOrWhiteSpace(name) || ce.Hidden.Contains(name.Trim()) ? null
                : ce.Columns.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        private static string Label(ColumnVertex c) =>
            !string.IsNullOrWhiteSpace(c.SemanticProfile?.DisplayName) ? c.SemanticProfile.DisplayName : c.Name;

        /// <summary>The planned path for the thinking panel: path entities in order, the joins between them, and up to six
        /// neighbouring entities (with their relationships) so the path is seen inside the wider ontology.</summary>
        private static OntologyTracePreview TracePreview(Catalog catalog, CompiledInvestigation compiled, string reading)
        {
            var preview = new OntologyTracePreview { Reading = reading, Ranking = compiled.Ranking?.Label };
            var onPath = new Dictionary<CatalogEntity, int>();
            foreach (var step in compiled.Steps.OrderBy(x => x.Index))
            {
                if (!onPath.ContainsKey(step.Source))
                {
                    onPath[step.Source] = step.Index;
                    preview.Nodes.Add(new OntologyTraceNode
                    {
                        Id = step.Entity.Id, Name = step.Entity.Name, Table = step.Source.TableName, Step = step.Index,
                        Filters = step.FilterTexts.Take(3).ToList(), Symbol = step.Entity.Symbol, Color = step.Entity.Color,
                    });
                }
                if (step.Previous == null) continue;
                var prev = step.Previous.Source;
                var keys = string.Join(", ", step.Pairs.Select(p => $"{step.Source.TableName}.{p.LeftCol} = {prev.TableName}.{p.RightCol}"));
                preview.Edges.Add(new OntologyTraceEdge
                {
                    From = (step.PreviousIsSource ? prev : step.Source).Entity.Id,
                    To = (step.PreviousIsSource ? step.Source : prev).Entity.Id,
                    Label = !string.IsNullOrWhiteSpace(step.Verb) ? Humanize(step.Verb) : VerbOf(step.Via, prev.Entity.Name, step.Entity.Name),
                    Keys = keys, OnPath = true,
                });
            }
            var neighbours = new HashSet<CatalogEntity>();
            foreach (var link in catalog.Links)
            {
                var inFrom = onPath.ContainsKey(link.From); var inTo = onPath.ContainsKey(link.To);
                if (inFrom == inTo) continue;
                var other = inFrom ? link.To : link.From;
                if (!neighbours.Contains(other) && neighbours.Count >= 6) continue;
                if (neighbours.Add(other))
                    preview.Nodes.Add(new OntologyTraceNode { Id = other.Entity.Id, Name = other.Entity.Name, Table = other.TableName, Symbol = other.Entity.Symbol, Color = other.Entity.Color });
                preview.Edges.Add(new OntologyTraceEdge { From = link.From.Entity.Id, To = link.To.Entity.Id, Label = Humanize(link.Verb) });
            }
            return preview;
        }

        /// <summary>The same picture from a remembered answer (no catalog at hand): its steps in order.</summary>
        private static OntologyTracePreview TracePreview(InvestigationResult r)
        {
            var preview = new OntologyTracePreview { Reading = r.Reading, Ranking = r.Ranking?.Label };
            string prevId = null;
            foreach (var st in r.Steps.OrderBy(x => x.Index))
            {
                if (preview.Nodes.All(n => n.Id != st.Entity))
                    preview.Nodes.Add(new OntologyTraceNode { Id = st.Entity, Name = st.EntityName, Step = st.Index, Filters = st.Filters?.Take(3).ToList() ?? new() });
                if (prevId != null && prevId != st.Entity)
                    preview.Edges.Add(new OntologyTraceEdge { From = prevId, To = st.Entity, Label = VerbOf(st.Via, preview.Nodes.First(n => n.Id == prevId).Name, st.EntityName), OnPath = true });
                prevId = st.Entity;
            }
            return preview;
        }

        /// <summary>"Aircraft operates Flight" → "operates" (the relationship without the entity names).</summary>
        private static string VerbOf(string via, string a, string b)
        {
            if (string.IsNullOrWhiteSpace(via)) return null;
            var v = via;
            foreach (var name in new[] { a, b }.Where(n => !string.IsNullOrWhiteSpace(n)).OrderByDescending(n => n.Length))
                v = Regex.Replace(v, $@"(^|\s){Regex.Escape(name)}(\s|$)", " ", RegexOptions.IgnoreCase);
            v = v.Trim();
            return v.Length == 0 ? null : v;
        }

        private static string Humanize(string verb) => (verb ?? "").Replace('_', ' ').ToLowerInvariant();

        private static bool IsTextType(string t)
        {
            t = (t ?? "").ToLowerInvariant();
            return t.Contains("char") || t.Contains("text") || t.Contains("string");
        }

        private static bool IsNumericType(string t)
        {
            t = (t ?? "").ToLowerInvariant();
            return t.Contains("int") || t.Contains("long") || t.Contains("dec") || t.Contains("num") ||
                   t.Contains("double") || t.Contains("float") || t.Contains("real") || t.Contains("short") || t.Contains("money");
        }

        // ------------------------------------------------------------------ execution

        private async Task<(long? Count, List<InvestigationMeasure> Measures)> RunStatsAsync(ConnectionDB connection, string dialect, CompiledStep step, bool includeMeasures = true)
        {
            var measures = includeMeasures ? step.Measures : new List<(string Sql, string Label)>();
            var select = new List<string> { "COUNT(*) AS cnt" };
            select.AddRange(measures.Select((m, i) => $"{m.Sql} AS m{i}"));
            // rows behind each sum/avg/min/max (empty values are skipped by the aggregate)
            string Inner(string sqlExpr) => Regex.Match(sqlExpr, @"^(SUM|AVG|MIN|MAX)\((.*)\)$", RegexOptions.IgnoreCase) is { Success: true } mm ? mm.Groups[2].Value : null;
            select.AddRange(measures.Select((m, i) => Inner(m.Sql) is { } inner ? $"COUNT({inner}) AS r{i}" : $"NULL AS r{i}"));
            var sql = $"{step.With} SELECT {string.Join(", ", select)} FROM {step.Cte}";
            try
            {
                var res = await ExecuteRawSqlAsync(connection, sql, dialect, 1, 0);
                var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                if (row == null)
                {
                    _logger.LogWarning("Investigation stats returned nothing ({Error}). SQL: {Sql}", res?.ErrorMessage, sql);
                    return (null, measures.Select(m => new InvestigationMeasure { Label = m.Label }).ToList());
                }
                long? count = long.TryParse(row[0]?.ToString(), out var c) ? c : null;
                var values = measures.Select((m, i) => new InvestigationMeasure
                {
                    Label = m.Label,
                    Value = row.Count > i + 1 && double.TryParse(row[i + 1]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? Math.Round(d, 2) : null,
                    Recorded = row.Count > 1 + measures.Count + i && long.TryParse(row[1 + measures.Count + i]?.ToString(), out var rc) ? rc : null,
                }).ToList();
                return (count, values);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation stats failed. SQL: {Sql}", sql);
                return (null, measures.Select(m => new InvestigationMeasure { Label = m.Label }).ToList());
            }
        }

        /// <summary>
        /// The first and last date of the step's rows on its entity's main date column, so a reader (and research steps
        /// built on this answer) know WHEN it happened: "start_local 2026-09-24 to 2026-09-26", not "in September".
        /// </summary>
        private async Task<string> RunDateSpanAsync(ConnectionDB connection, string dialect, CompiledStep step)
        {
            var cols = step.Source.Columns.Where(c => !string.IsNullOrEmpty(c.Name) && TemporalKind(c.DataType) != null && !step.Source.Hidden.Contains(c.Name)).ToList();
            var col = cols.OrderBy(c => Regex.IsMatch(c.Name, "(^|_)(start|date|day)", RegexOptions.IgnoreCase) ? 0 : Regex.IsMatch(c.Name, "(created|updated|loaded|ingest)", RegexOptions.IgnoreCase) ? 2 : 1)
                .FirstOrDefault();
            if (col == null) return null;
            var q = QuoteIdentifier(col.Name, dialect);
            var sql = $"{step.With} SELECT MIN({q}) AS lo, MAX({q}) AS hi FROM {step.Cte}";
            try
            {
                var res = await ExecuteRawSqlAsync(connection, sql, dialect, 1, 0);
                var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                string Day(object v) => v switch
                {
                    null or DBNull => null,
                    DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DateTimeOffset o => o.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    _ => v.ToString() is { Length: >= 10 } t ? t[..10] : v.ToString(),
                };
                if (row == null || row.Count < 2 || Day(row[0]) is not { } lo || Day(row[1]) is not { } hi) return null;
                return lo == hi ? $"{col.Name} {lo}" : $"{col.Name} {lo} to {hi}";
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Date span skipped. SQL: {Sql}", sql);
                return null;
            }
        }

        private async Task<OntologyScopeBreakdown> RunBreakdownAsync(ConnectionDB connection, string dialect, CompiledStep step, (string Column, string Label) b)
        {
            var col = QuoteIdentifier(b.Column, dialect);
            var sql = $"{step.With} SELECT {col} AS v, COUNT(*) AS n FROM {step.Cte} GROUP BY {col} ORDER BY n DESC";
            try
            {
                var res = await ExecuteRawSqlAsync(connection, sql, dialect, InvestigationBreakdownValues, 0);
                var rows = res?.Output?.Rows?.Data;
                if (rows == null || rows.Count == 0) return null;
                return new OntologyScopeBreakdown
                {
                    Attribute = b.Label,
                    Values = rows.Select(r => new OntologyScopeBucket
                    {
                        Value = r.Count > 0 && r[0] != null ? r[0].ToString() : "(blank)",
                        Count = r.Count > 1 && long.TryParse(r[1]?.ToString(), out var n) ? n : 0,
                    }).ToList(),
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation breakdown failed. SQL: {Sql}", sql);
                return null;
            }
        }

        /// <summary>
        /// "Which ground stops cancelled the most flights": one grouped query that walks the verified joins from the ranked
        /// step to the counted step (both already narrowed by the path), groups by the ranked rows' columns and orders
        /// by the count / total. The LLM only chose the steps and the aggregate; the SQL is built here.
        /// </summary>
        /// <summary>A latitude / longitude column ("latitude", "lat", "airport_lng", "longitude"…).</summary>
        private static bool IsCoordinateColumn(string name) =>
            !string.IsNullOrEmpty(name) && name.ToLowerInvariant().Split(new[] { '_', ' ', '.', '-' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(t => t is "lat" or "latitude" or "lon" or "lng" or "long" or "longitude");

        private static CompiledRanking CompileRanking(PlanRanking r, CompiledInvestigation c, string dialect, List<string> errors)
        {
            var step = c.Steps.FirstOrDefault(s => s.Index == r.Step - 1);
            var by = c.Steps.FirstOrDefault(s => s.Index == r.By - 1);
            if (step == null || by == null || by.Index == step.Index)
            {
                errors.Add("ranking: \"step\" and \"by\" must be two different steps of the path (1-based step numbers).");
                return null;
            }
            // the items may come before or after the counted rows in the path: join the whole stretch between them
            var lo = Math.Min(step.Index, by.Index);
            var hi = Math.Max(step.Index, by.Index);
            var last = c.Steps.First(s => s.Index == hi);
            var agg = (r.Agg ?? "count").Trim().ToLowerInvariant();
            if (agg is not ("count" or "sum" or "avg" or "max")) { errors.Add($"ranking: agg \"{r.Agg}\" isn't allowed."); return null; }
            string Q(string x) => QuoteIdentifier(x, dialect);
            string measure;
            if (agg == "count")
            {
                // a key-less link table (flight_event) counts what it points at onward (flight_id), not its links
                var joinCols = c.Steps.Where(s => s.Index == by.Index || s.Index == by.Index + 1).SelectMany(s => s.Index == by.Index
                    ? s.Pairs.Select(p => p.LeftCol) : s.Pairs.Select(p => p.RightCol)).ToList();
                var towardStep = step.Index < by.Index
                    ? by.Pairs.Select(p => p.LeftCol)
                    : c.Steps.FirstOrDefault(s => s.Index == by.Index + 1)?.Pairs.Select(p => p.RightCol) ?? Enumerable.Empty<string>();
                var countCol = by.Source.Pk
                               ?? by.Source.Columns.Select(x => x.Name).FirstOrDefault(n => IdentifierLike(n) && !towardStep.Contains(n, StringComparer.OrdinalIgnoreCase));
                measure = countCol != null ? $"COUNT(DISTINCT t{by.Index}.{Q(countCol)})" : "COUNT(*)";
            }
            else
            {
                var col = FindColumn(by.Source, r.Column);
                if (col == null || !IsNumericType(col.DataType)) { errors.Add($"ranking: {agg} needs a numeric column of {by.Entity.Name}."); return null; }
                measure = $"{agg.ToUpperInvariant()}(t{by.Index}.{Q(col.Name)})";
            }
            // walk the joins step by step: t{k} joins t{k-1} on the same pairs the path used
            var from = new StringBuilder($"{c.Steps.First(s => s.Index == lo).Cte} t{lo}");
            for (var k = lo + 1; k <= hi; k++)
            {
                var ks = c.Steps.First(s => s.Index == k);
                if (ks.Pairs.Count == 0) { errors.Add($"ranking: step {k + 1} has no join to the step before it."); return null; }
                var on = string.Join(" OR ", ks.Pairs.Select(p => $"t{k}.{Q(p.LeftCol)} = t{k - 1}.{Q(p.RightCol)}"));
                from.Append($" JOIN {ks.Cte} t{k} ON ({on})");
            }
            // group by the ranked rows' own columns (all of them for normal tables, else key + attributes)
            var cols = step.Source.Columns.Select(x => x.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (cols.Count > 30)
                cols = new[] { step.Source.Pk }.Concat(step.Entity.KeyAttributes?.Select(a => a.Column ?? a.Name) ?? Enumerable.Empty<string>())
                    // coordinates too, so ranked places can be shown on a map
                    .Concat(cols.Where(IsCoordinateColumn))
                    .Where(n => !string.IsNullOrEmpty(n) && step.Source.Columns.Any(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var group = string.Join(", ", cols.Select(n => $"t{step.Index}.{Q(n)}"));
            var top = Math.Clamp(r.Top ?? 10, 1, 50);
            var dir = string.Equals(r.Dir, "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
            var body = $"SELECT {group}, {measure} AS rank_value FROM {from} GROUP BY {group} ORDER BY rank_value {dir}";
            var sql = dialect == "sqlserver" ? $"{last.With} SELECT TOP {top} * FROM ({body.Replace($" ORDER BY rank_value {dir}", "")}) x ORDER BY rank_value {dir}"
                : dialect == "oracle" ? $"{last.With} {body} FETCH FIRST {top} ROWS ONLY"
                : $"{last.With} {body} LIMIT {top}";
            return new CompiledRanking
            {
                Step = step, By = by, Agg = agg, Top = top, Sql = sql,
                Label = string.IsNullOrWhiteSpace(r.Label) ? (agg == "count" ? by.Entity.Name : $"{agg} of {r.Column}") : r.Label.Trim(),
            };
        }

        private async Task<InvestigationRanking> RunRankingAsync(ConnectionDB connection, string dialect, CompiledRanking r)
        {
            var dto = new InvestigationRanking
            {
                Step = r.Step.Index, By = r.By.Index, EntityName = r.Step.Entity.Name, Label = r.Label, Agg = r.Agg, Sql = r.Sql,
                Columns = r.Step.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(),
            };
            try
            {
                var res = await ExecuteRawSqlAsync(connection, r.Sql, dialect, r.Top, 0);
                foreach (var it in BuildItemRows(res, r.Step.Entity, r.Step.Source.TableName, r.Step.Source.Pk, 0, r.Step.Source.Columns))
                {
                    double? v = it.Raw.TryGetValue("rank_value", out var rv) && rv != null &&
                                double.TryParse(Convert.ToString(rv, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? Math.Round(d, 2) : null;
                    dto.Rows.Add(new InvestigationRankRow { Key = it.Key, Name = it.Name, Value = v, Values = it.Values, Fields = SourceFields(it) });
                }
                // identical names (three Orlando hurricane stops): add the first date/time value so they read apart
                // the list is titled with the entity already: "MCO · Ground Stop · Hurricane", not "Ground Event MCO · …"
                foreach (var row in dto.Rows.Where(x => x.Name != null && x.Name.StartsWith(r.Step.Entity.Name + " ", StringComparison.OrdinalIgnoreCase)))
                    row.Name = row.Name[(r.Step.Entity.Name.Length + 1)..];
                // the item's own id in front (a tail number, not just "Aircraft WN · Boeing 737")
                var pk = r.Step.Source.Pk;
                if (pk != null)
                    foreach (var row in dto.Rows)
                        if (row.Fields != null && row.Fields.TryGetValue(pk, out var idv) && idv != null && !row.Name.Contains(idv.ToString() ?? "", StringComparison.OrdinalIgnoreCase))
                            row.Name = $"{idv} · {row.Name}";
                var temporal = r.Step.Source.Columns.Where(cv => TemporalKind(cv.DataType) != null).Select(cv => cv.Name).ToList();
                var dateCol = temporal.FirstOrDefault(n => n.Contains("start", StringComparison.OrdinalIgnoreCase) || n.Contains("date", StringComparison.OrdinalIgnoreCase))
                              ?? temporal.FirstOrDefault();
                if (dateCol != null)
                    foreach (var g in dto.Rows.GroupBy(x => x.Name).Where(g => g.Count() > 1))
                        foreach (var row in g)
                            if (row.Fields != null && row.Fields.TryGetValue(dateCol, out var dv) && dv != null)
                                row.Name = $"{row.Name} · {(dv is DateTime dt ? dt.ToString(dt.TimeOfDay == TimeSpan.Zero ? "MMM d, yyyy" : "MMM d, yyyy HH:mm", CultureInfo.InvariantCulture) : dv)}";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation ranking failed. SQL: {Sql}", r.Sql);
            }
            return dto;
        }

        /// <summary>The rows of one step (optionally narrowed by <paramref name="where"/>), ordered by its ranking.</summary>
        private static string RowsSql(string dialect, CompiledStep step, int limit, int skip, string where)
        {
            var order = step.OrderBy != null ? $" ORDER BY {step.OrderBy}" : "";
            var off = skip > 0 ? $" OFFSET {skip}" : "";
            var w = string.IsNullOrEmpty(where) ? "" : $" WHERE {where}";
            return dialect switch
            {
                "sqlserver" => $"{step.With} SELECT * FROM {step.Cte}{w}{(order.Length > 0 ? order : " ORDER BY (SELECT NULL)")} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY",
                "oracle" => $"{step.With} SELECT * FROM {step.Cte}{w}{order} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY",
                _ => $"{step.With} SELECT * FROM {step.Cte}{w}{order} LIMIT {limit}{off}",
            };
        }

        private static string SystemName(string type, string dialect)
        {
            var t = (type ?? dialect ?? "").ToLowerInvariant();
            return t.Contains("postgres") ? "PostgreSQL" : t.Contains("snowflake") ? "Snowflake" : t.Contains("databricks") ? "Databricks"
                : t.Contains("bigquery") ? "BigQuery" : t.Contains("mysql") ? "MySQL" : t.Contains("sqlserver") || t.Contains("mssql") ? "SQL Server"
                : t.Contains("oracle") ? "Oracle" : t.Contains("redshift") ? "Redshift" : type;
        }

        private const int EvidenceRows = 10;

        /// <summary>
        /// The answer as a graph. It starts from what the question is about (the last step's top rows, in its
        /// ranking) and walks back: each earlier step shows the rows those rows are linked to, joined on the same
        /// verified columns as the path. Every node is a real row the answer counted; every edge is a real join.
        /// </summary>
        private async Task<InvestigationGraph> BuildEvidenceGraphAsync(ConnectionDB connection, string dialect, CompiledInvestigation compiled, int rows = EvidenceRows)
        {
            var graph = new InvestigationGraph();
            try
            {
                var steps = compiled.Steps.OrderBy(s => s.Index).ToList();
                List<ConceptItem> children = null;
                CompiledStep childStep = null;
                for (var i = steps.Count - 1; i >= 0; i--)
                {
                    var step = steps[i];
                    List<ConceptItem> items;
                    if (children == null)
                        items = await RunItemsAsync(connection, dialect, step, rows, null);
                    else
                    {
                        // the rows of this step that the rows below link to (child.LeftCol = this.RightCol)
                        var ors = childStep.Pairs.Select(p =>
                        {
                            var numeric = IsNumericType(FindColumn(step.Source, p.RightCol)?.DataType);
                            var vals = children.Select(x => x.Raw.TryGetValue(p.LeftCol, out var v) ? v : null)
                                .Where(v => v != null && v is not DBNull && v.ToString() != "")
                                .Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)).Distinct().Take(200)
                                .Where(v => !numeric || double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                                .Select(v => numeric ? v : ToSqlLiteral(v)).ToList();
                            return vals.Count == 0 ? null : $"{QuoteIdentifier(p.RightCol, dialect)} IN ({string.Join(", ", vals)})";
                        }).Where(x => x != null).ToList();
                        if (ors.Count == 0) break;
                        items = await RunItemsAsync(connection, dialect, step, Math.Min(200, children.Count * 3), "(" + string.Join(" OR ", ors) + ")");
                    }

                    var rank = 0;
                    var kept = new List<ConceptItem>();
                    foreach (var it in items)
                    {
                        var key = $"{step.Index}:{it.Key}";
                        if (graph.Nodes.Any(n => n.Key == key)) continue;
                        var links = children == null ? new List<string>() : children
                            .Where(ch => childStep.Pairs.Any(p => Same(ch.Raw, p.LeftCol, it.Raw, p.RightCol)))
                            .Select(ch => $"{childStep.Index}:{ch.Key}").ToList();
                        if (children != null && links.Count == 0) continue;
                        double? measure = null;
                        if (step.RankColumn != null && it.Raw.TryGetValue(step.RankColumn, out var mv) && mv != null &&
                            double.TryParse(Convert.ToString(mv, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                            measure = d;
                        graph.Nodes.Add(new InvestigationNode
                        {
                            Key = key, Name = it.Name, Entity = step.Entity.Id, EntityName = step.Entity.Name, Step = step.Index,
                            Rank = step.RankLabel != null ? rank : null, Measure = measure,
                            Columns = step.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(), Values = it.Values,
                            Fields = SourceFields(it),
                        });
                        rank++;
                        // edge direction follows the relationship (e.g. Employee HAS_ROLE Staff Role)
                        foreach (var l in links)
                            graph.Edges.Add(childStep.PreviousIsSource
                                ? new InvestigationEdge { Source = key, Target = l, Label = childStep.Verb }
                                : new InvestigationEdge { Source = l, Target = key, Label = childStep.Verb });
                        kept.Add(it);
                    }
                    if (i == steps.Count - 1) AddGroups(step, kept);
                    children = kept;
                    childStep = step;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation evidence graph failed");
            }
            return graph;

            // The answer breaks its rows down (by type, status...): each value becomes a node the rows hang on,
            // sized by the full count from the breakdown query, so "by type" is visible in the graph.
            void AddGroups(CompiledStep step, List<ConceptItem> rows)
            {
                if (step.Breakdowns.Count == 0 || rows.Count == 0) return;
                var (col, label) = step.Breakdowns[0];
                var groups = rows.GroupBy(r => r.Raw.TryGetValue(col, out var v) && v != null && v is not DBNull ? Convert.ToString(v, CultureInfo.InvariantCulture) : null)
                    .Where(g => !string.IsNullOrWhiteSpace(g.Key)).ToList();
                if (groups.Count < 1 || groups.Count > 12) return;
                foreach (var g in groups)
                {
                    var gk = $"group:{step.Index}:{g.Key}";
                    graph.Nodes.Add(new InvestigationNode
                    {
                        Key = gk, Name = g.Key, Kind = "group", Entity = "", EntityName = label, Step = step.Index, Count = g.LongCount(),
                    });
                    foreach (var r in g)
                        graph.Edges.Add(new InvestigationEdge { Source = $"{step.Index}:{r.Key}", Target = gk, Label = label });
                }
            }

            static bool Same(Dictionary<string, object> a, string ac, Dictionary<string, object> b, string bc) =>
                a.TryGetValue(ac, out var x) && b.TryGetValue(bc, out var y) && x != null && y != null && x is not DBNull && y is not DBNull &&
                string.Equals(Convert.ToString(x, CultureInfo.InvariantCulture), Convert.ToString(y, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The answer graph for a ranking: the top-ranked items (sized by their value), then for each later step the rows
        /// tied to the items on screen (a few per item), joined on the path's verified columns.
        /// </summary>
        private async Task<InvestigationGraph> BuildRankedGraphAsync(ConnectionDB connection, string dialect, CompiledInvestigation compiled,
            InvestigationRanking ranking, int rows)
        {
            var graph = new InvestigationGraph();
            try
            {
                var step = compiled.Ranking.Step;
                var top = ranking.Rows.Take(rows).ToList();
                var parents = top.Select(r => (Key: $"{step.Index}:{r.Key}", Raw: r.Fields ?? new Dictionary<string, object>())).ToList();
                for (var i = 0; i < top.Count; i++)
                    graph.Nodes.Add(new InvestigationNode
                    {
                        Key = parents[i].Key, Name = top[i].Name, Entity = step.Entity.Id, EntityName = step.Entity.Name, Step = step.Index,
                        Rank = i, Measure = top[i].Value, Values = top[i].Values, Fields = top[i].Fields,
                        Columns = step.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(),
                    });
                var forward = compiled.Ranking.By.Index > step.Index;
                var walk = forward ? compiled.Steps.Where(s => s.Index > step.Index).OrderBy(s => s.Index)
                                   : compiled.Steps.Where(s => s.Index < step.Index).OrderByDescending(s => s.Index);
                var prev = step;
                foreach (var child in walk)
                {
                    // the join between `prev` (rows on screen) and `child` lives on the later of the two steps
                    var later = forward ? child : prev;
                    if (parents.Count == 0 || later.Pairs.Count == 0) break;
                    var pairs = later.Pairs.Select(p => forward ? (Child: p.LeftCol, Parent: p.RightCol) : (Child: p.RightCol, Parent: p.LeftCol)).ToList();
                    var ors = pairs.Select(p =>
                    {
                        var numeric = IsNumericType(FindColumn(child.Source, p.Child)?.DataType);
                        var vals = parents.Select(x => x.Raw.TryGetValue(p.Parent, out var v) ? v : null)
                            .Where(v => v != null && v is not DBNull && v.ToString() != "")
                            .Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)).Distinct().Take(200)
                            .Where(v => !numeric || double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                            .Select(v => numeric ? v : ToSqlLiteral(v)).ToList();
                        return vals.Count == 0 ? null : $"{QuoteIdentifier(p.Child, dialect)} IN ({string.Join(", ", vals)})";
                    }).Where(x => x != null).ToList();
                    if (ors.Count == 0) break;
                    var items = await RunItemsAsync(connection, dialect, child, Math.Min(400, parents.Count * 12), "(" + string.Join(" OR ", ors) + ")");
                    var perParent = new Dictionary<string, int>();
                    var next = new List<(string Key, Dictionary<string, object> Raw)>();
                    foreach (var it in items)
                    {
                        var key = $"{child.Index}:{it.Key}";
                        if (graph.Nodes.Any(n => n.Key == key)) continue;
                        var links = parents.Where(par => pairs.Any(p => SameValue(it.Raw, p.Child, par.Raw, p.Parent)))
                            .Select(par => par.Key).Where(l => !perParent.TryGetValue(l, out var n) || n < 3).ToList();
                        if (links.Count == 0) continue;
                        graph.Nodes.Add(new InvestigationNode
                        {
                            Key = key, Name = it.Name, Entity = child.Entity.Id, EntityName = child.Entity.Name, Step = child.Index,
                            Values = it.Values, Fields = SourceFields(it), Columns = child.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(),
                        });
                        foreach (var l in links)
                        {
                            perParent[l] = perParent.TryGetValue(l, out var n) ? n + 1 : 1;
                            // the relationship's direction: PreviousIsSource is about the later step's predecessor
                            var earlierKey = forward ? l : key;
                            var laterKey = forward ? key : l;
                            graph.Edges.Add(later.PreviousIsSource
                                ? new InvestigationEdge { Source = earlierKey, Target = laterKey, Label = later.Verb }
                                : new InvestigationEdge { Source = laterKey, Target = earlierKey, Label = later.Verb });
                        }
                        next.Add((key, it.Raw));
                    }
                    parents = next;
                    prev = child;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation ranked graph failed");
            }
            return graph;
        }

        private static bool SameValue(Dictionary<string, object> a, string ac, Dictionary<string, object> b, string bc) =>
            a.TryGetValue(ac, out var x) && b.TryGetValue(bc, out var y) && x != null && y != null && x is not DBNull && y is not DBNull &&
            string.Equals(Convert.ToString(x, CultureInfo.InvariantCulture), Convert.ToString(y, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

        private async Task<List<ConceptItem>> RunItemsAsync(ConnectionDB connection, string dialect, CompiledStep step, int limit, string where)
        {
            var sql = RowsSql(dialect, step, limit, 0, where);
            try
            {
                var res = await ExecuteRawSqlAsync(connection, sql, dialect, limit, 0);
                return BuildItemRows(res, step.Entity, step.Source.TableName, step.Source.Pk, 0, step.Source.Columns);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation evidence rows failed. SQL: {Sql}", sql);
                return new List<ConceptItem>();
            }
        }

        private async Task<List<OntologyItemRow>> RunRowsAsync(ConnectionDB connection, string dialect, CompiledStep step, int limit, int skip)
        {
            var sql = RowsSql(dialect, step, limit, skip, null);
            try
            {
                var res = await ExecuteRawSqlAsync(connection, sql, dialect, limit, skip);
                return ToItemRows(BuildItemRows(res, step.Entity, step.Source.TableName, step.Source.Pk, skip, step.Source.Columns), step.Entity.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation rows failed. SQL: {Sql}", sql);
                return new List<OntologyItemRow>();
            }
        }

        /// <summary>
        /// Data-integrity checks per step, generic across domains:
        /// - the table's total rows (so "15,660 passengers" can be read as "99.9% of all passengers");
        /// - whether the previous step's matched column is unique in its table. Following a hop on an
        ///   id that repeats (one disruption_id shared by 12 disruptions at different airports, one
        ///   flight_id reused for different flights) pulls in rows that belong to other records, so
        ///   this step's count is an upper bound.
        /// </summary>
        /// <summary>
        /// What the link to the previous step leaves out: the previous step's rows, those with any match in this table, and this
        /// table's rows meeting the step's own filters (null when it has none). A join through ids that are missing on one side
        /// shrinks the set without any error, so the answer must say the count is only the linked part.
        /// </summary>
        private async Task<(long? PrevTotal, long? PrevMatched, long? OwnTotal)> CheckCoverageAsync(ConnectionDB connection, string dialect, CompiledStep step)
        {
            try
            {
                var p = step.Previous;
                var table = QuoteIdentifier(step.Source.TableName, dialect);
                var any = "(" + string.Join(" OR ", step.Pairs.Select(x =>
                    $"{QuoteIdentifier(x.RightCol, dialect)} IN (SELECT {QuoteIdentifier(x.LeftCol, dialect)} FROM {table} WHERE {QuoteIdentifier(x.LeftCol, dialect)} IS NOT NULL)")) + ")";
                var prevTotal = await ExecuteCountAsync(connection, dialect, $"{p.With} SELECT COUNT(*) AS cnt FROM {p.Cte}", -1);
                var prevMatched = step.Pairs.Count == 0 ? prevTotal
                    : await ExecuteCountAsync(connection, dialect, $"{p.With} SELECT COUNT(*) AS cnt FROM {p.Cte} WHERE {any}", -1);
                long? own = step.OwnWhere == null ? null
                    : await ExecuteCountAsync(connection, dialect, $"SELECT COUNT(*) AS cnt FROM {table} WHERE {step.OwnWhere}", -1);
                return (prevTotal < 0 ? null : prevTotal, prevMatched < 0 ? null : prevMatched, own < 0 ? null : own);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Coverage check failed for investigation step {Step}", step.Index);
                return (null, null, null);
            }
        }

        private async Task<(long? TableTotal, string Caveat)> CheckIntegrityAsync(ConnectionDB connection, string dialect, CompiledStep step)
        {
            long? total = null;
            string caveat = null;
            try
            {
                total = await ExecuteCountAsync(connection, dialect, $"SELECT COUNT(*) AS cnt FROM {QuoteIdentifier(step.Source.TableName, dialect)}", -1);
                if (total < 0) total = null;

                if (step.Previous != null)
                {
                    var prevTable = QuoteIdentifier(step.Previous.Source.TableName, dialect);
                    foreach (var col in step.MatchedOnPrevious.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        // Only an id-like column is expected to identify one row; shared dimensions
                        // (airport_code, route_code) legitimately repeat and fan out by design.
                        // the previous table's OWN id (its key, or <table>_id). A link table's reference to another table
                        // (flight_event.flight_id) repeats by design and doesn't inflate anything: the next step counts
                        // distinct rows through IN (...).
                        var prevBase = step.Previous.Source.TableName.Split('.').Last().Trim('`', '"', '[', ']');
                        var idLike = string.Equals(col, step.Previous.Source.Pk, StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(col, prevBase + "_id", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(col, prevBase.TrimEnd('s') + "_id", StringComparison.OrdinalIgnoreCase);
                        if (!idLike) continue;
                        var q = QuoteIdentifier(col, dialect);
                        var res = await ExecuteRawSqlAsync(connection,
                            $"SELECT COUNT({q}) AS n, COUNT(DISTINCT {q}) AS d FROM {prevTable} WHERE {q} IS NOT NULL", dialect, 1, 0);
                        var row = res?.Output?.Rows?.Data?.FirstOrDefault();
                        if (row == null || row.Count < 2) continue;
                        if (long.TryParse(row[0]?.ToString(), out var n) && long.TryParse(row[1]?.ToString(), out var d) && n > d)
                        {
                            caveat = $"Shared ids: {step.Previous.Entity.Name} {col} repeats in the source data ({n:N0} rows share {d:N0} ids), " +
                                     $"so this count can include {step.Entity.Name} rows that belong to a different {step.Previous.Entity.Name}. Treat it as an upper bound.";
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Integrity check failed for investigation step {Step}", step.Index);
            }
            return (total, caveat);
        }

        // ------------------------------------------------------------------ business summary

        private async Task<string> SummarizeInvestigationAsync(InvestigationResult r, CancellationToken ct)
        {
            var facts = new
            {
                r.Question,
                r.Reading,
                r.NotInData,
                Failure = r.Error,
                DataWarnings = r.Warnings,
                Ranking = r.Ranking?.Rows.Count > 0 ? new
                {
                    Items = r.Ranking.EntityName, Value = r.Ranking.Label,
                    Top = r.Ranking.Rows.Take(10).Select(x => new { x.Name, x.Value }),
                } : null,
                Path = r.Steps.Select(s => new
                {
                    Step = s.Index + 1,
                    What = s.EntityName,
                    ReachedVia = s.Via,
                    s.Filters,
                    Count = s.Count,
                    OutOfAllInTable = s.TableTotal,
                    s.Caveat,
                    PartialOnly = s.Coverage,
                    Measures = s.Measures.Where(m => m.Value != null).Select(m => new
                    {
                        m.Label, m.Value,
                        // say it when a figure rests on only some of the rows
                        RecordedOn = m.Recorded is long rec && s.Count is long all && rec < all ? $"{rec} of {all} rows have a value" : null,
                    }),
                    Breakdowns = s.Breakdowns.Select(b => new { b.Attribute, Values = b.Values.Select(v => new { v.Value, v.Count }) }),
                    RankedBy = s.RankedBy,
                    TopExamples = s.Examples.Take(3).Select(e => e.Name),
                }),
            };
            var json = JsonSerializer.Serialize(facts, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            var prompt = $@"You are a senior analyst answering a non-technical business colleague.
They asked: ""{r.Question}""

FACTS were counted in the company's database by following an investigation path step by step
(each step = the items tied to the previous step). The path itself is shown to the user separately as cards,
so do NOT restate it step by step. Use ONLY these facts.

Return ONLY JSON:
{{
  ""headline"": ""1-2 sentences, max 45 words: the direct answer with the headline number(s). If the data can't fully
                 answer (notInData) say so plainly and give the closest proxy number, labelled as a proxy."",
  ""highlights"": [""2-3 short sentences, max 25 words each: a concrete fact from measures, breakdowns or examples
                   and why it matters to the business""],
  ""nextStep"": ""one concrete action, max 20 words"",
  ""followUps"": [""2 short questions the user could ask next that the same data can answer""]
}}

RULES
- Use only numbers in FACTS; thousands separators; round money to whole units with a currency sign.
- If a count is null, say it could not be counted. Never guess.
- DATA QUALITY FIRST: if any step has a Caveat or DataWarnings is not empty, the headline must say the figures are
  upper bounds and why in plain words (e.g. ""ids are reused in the source data, so totals overstate the impact"").
  Use ""up to"" for those figures. If a step reaches nearly all of its table (Count close to OutOfAllInTable), say the
  trail is too broad to single out who was affected. Never present an upper bound as exact.
- PARTIAL COUNTS: a step with PartialOnly counts only the part of the data that connects to the previous step. Never call that
  count a total or a share ""of all""; say what it leaves out in plain words (e.g. ""80 examinations show thrombosis, but only 7 of
  them belong to a patient on file""). Each count belongs to its own noun: examinations are not patients.
- Plain business words. NEVER use: record(s), instance, node, edge, link(s), linked, entity, entities, concept, graph,
  CTE, SQL, query, JSON, step. Never show internal ids (like FLT-0000004, DIS-00021, PAX-..., BKG-...).
- If Failure is set: headline explains what is missing; followUps suggest questions the data CAN answer.
- If Ranking is present it IS the answer: the headline names the top items with their numbers (e.g. ""Orlando's hurricane
  closure on Sep 25 cancelled 507 flights, then ...""), and a highlight says how far ahead the leader is.
- Never say the data ""can't rank"" or ""doesn't show"" something that Ranking or the Path shows.

FACTS
{json}";
            try
            {
                var raw = await _openAi.GetChatCompletionAsync(prompt, InvestigationLlm, ct);
                var block = ExtractJsonObject(raw);
                if (block != null)
                {
                    using var doc = JsonDocument.Parse(block);
                    var root = doc.RootElement;
                    string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
                    List<string> Arr(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                        ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString().Trim()).Where(x => x.Length > 0).ToList()
                        : new List<string>();
                    r.Headline = Str("headline");
                    r.Highlights = Arr("highlights").Take(3).ToList();
                    r.NextStep = Str("nextStep");
                    r.FollowUps = Arr("followUps").Take(3).ToList();
                }
                if (string.IsNullOrWhiteSpace(r.Headline))
                {
                    // Model ignored the JSON shape: keep its prose as the headline rather than lose the answer.
                    r.Headline = raw?.Replace("```json", "").Replace("```", "").Trim();
                }
                return ToMarkdown(r);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation summary failed for {Question}", LogSafe.Clean(r.Question));
                return null;
            }
        }

        /// <summary>Plain-Markdown rendering of the structured answer (exports, plain renderers).</summary>
        private static string ToMarkdown(InvestigationResult r)
        {
            if (string.IsNullOrWhiteSpace(r.Headline)) return null;
            var sb = new StringBuilder().Append("**Answer:** ").AppendLine(r.Headline);
            if (r.Steps.Count > 0)
            {
                sb.AppendLine().AppendLine("**How we traced it**");
                foreach (var s in r.Steps)
                {
                    sb.AppendLine($"{s.Index + 1}. {(s.Caveat != null ? "up to " : "")}**{(s.Count is long c ? c.ToString("N0", CultureInfo.InvariantCulture) : "?")}** {s.EntityName}{(s.Filters.Count > 0 ? $" ({string.Join("; ", s.Filters)})" : "")}");
                    if (s.Coverage != null) sb.AppendLine($"   {s.Coverage}");
                }
            }
            if (r.Highlights.Count > 0)
            {
                sb.AppendLine().AppendLine("**What stands out**");
                foreach (var h in r.Highlights) sb.AppendLine($"- {h}");
            }
            if (!string.IsNullOrWhiteSpace(r.NextStep)) sb.AppendLine().AppendLine($"**Next:** {r.NextStep}");
            return sb.ToString().Trim();
        }

        private static string BuildInvestigationFallback(InvestigationResult r)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(r.Reading)) sb.AppendLine($"*{r.Reading}*").AppendLine();
            foreach (var s in r.Steps)
            {
                sb.Append($"{s.Index + 1}. **{(s.Count is long c ? c.ToString("N0", CultureInfo.InvariantCulture) : "?")}** {s.EntityName}");
                if (s.Filters.Count > 0) sb.Append($" ({string.Join("; ", s.Filters)})");
                sb.AppendLine();
            }
            foreach (var n in r.NotInData) sb.AppendLine().Append($"Not in the data: {n}");
            return sb.ToString().Trim();
        }
    }
}
