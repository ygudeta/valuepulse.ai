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

        public async Task<InvestigationResult> InvestigateAsync(string productId, InvestigationRequest request, CancellationToken ct = default)
        {
            var result = new InvestigationResult { Question = request?.Question?.Trim() };
            if (string.IsNullOrWhiteSpace(result.Question))
                return Fail(result, "Ask a question to investigate.");

            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            if (ontology?.Content?.Entities == null)
                return Fail(result, "This product has no ontology yet.");
            var connection = await GetProductConnectionAsync(productId);
            if (connection == null)
                return Fail(result, "This product has no data connection, so there is nothing to query.");
            var dialect = GetDialect(connection);

            var catalog = await BuildCatalogAsync(ontology.Content);
            if (catalog.Entities.Count == 0)
                return Fail(result, "None of this ontology's entities are mapped to data yet.");

            // Plan -> validate -> (re-plan with the errors) -> compile.
            CompiledInvestigation compiled = null;
            InvestigationPlan plan = null;
            var feedback = new List<string>();
            for (var attempt = 0; attempt < MaxPlanAttempts && compiled == null; attempt++)
            {
                plan = await PlanAsync(result.Question, request.Entity, catalog, feedback, ct);
                if (plan == null) { feedback = new() { "Your previous answer was not valid JSON in the required shape." }; continue; }
                if (plan.Steps == null || plan.Steps.Count == 0) break; // the planner says the data can't answer it
                var errors = new List<string>();
                compiled = Compile(plan, catalog, dialect, errors);
                if (compiled == null) feedback = errors;
            }

            result.Reading = plan?.Reading;
            result.NotInData = plan?.NotInData?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new();
            if (compiled == null)
            {
                var why = plan?.Steps?.Count == 0
                    ? "The available data doesn't cover this question."
                    : "I couldn't build a reliable path through the data for this question" +
                      (feedback.Count > 0 ? $" ({feedback.First()})." : ".");
                _logger.LogWarning("Investigation failed for product {Product}: {Question} -> {Errors}", productId, result.Question, string.Join(" | ", feedback));
                result.Error = why;
                result.Summary = await SummarizeInvestigationAsync(result, ct) ?? why;
                result.Headline ??= why;
                return result;
            }

            compiled.ProductId = productId;
            compiled.Dialect = dialect;
            result.Id = Guid.NewGuid().ToString("N");
            _cache.Set(CacheKey(productId, result.Id), compiled, InvestigationTtl);

            // Run every step (count + measures, breakdowns, examples), bounded concurrency.
            using var gate = new SemaphoreSlim(6);
            async Task<T> Gate<T>(Func<Task<T>> f) { await gate.WaitAsync(ct); try { return await f(); } finally { gate.Release(); } }

            var stepTasks = compiled.Steps.Select(async step =>
            {
                var integrityTask = Gate(() => CheckIntegrityAsync(connection, dialect, step));
                var dto = new InvestigationStep
                {
                    Index = step.Index,
                    Entity = step.Entity.Id,
                    EntityName = step.Entity.Name,
                    Via = step.Via,
                    Purpose = step.Purpose,
                    Filters = step.FilterTexts,
                    Columns = step.Entity.KeyAttributes?.Select(a => a.Name).ToList() ?? new(),
                    RankedBy = step.RankLabel,
                };
                var statsTask = Gate(() => RunStatsAsync(connection, dialect, step));
                var breakdownTasks = step.Breakdowns.Select(b => Gate(() => RunBreakdownAsync(connection, dialect, step, b))).ToList();
                var examplesTask = Gate(() => RunRowsAsync(connection, dialect, step, InvestigationExamples, 0));

                var (count, measures) = await statsTask;
                dto.Count = count;
                dto.Measures = measures;
                dto.Breakdowns = (await Task.WhenAll(breakdownTasks)).Where(b => b != null).ToList();
                dto.Examples = await examplesTask;
                var (tableTotal, caveat) = await integrityTask;
                dto.TableTotal = tableTotal;
                dto.Caveat = caveat;
                return dto;
            }).ToList();

            result.Steps = (await Task.WhenAll(stepTasks)).OrderBy(s => s.Index).ToList();
            // A caveat on one hop makes every later count an upper bound too.
            var firstCaveat = result.Steps.FirstOrDefault(s => s.Caveat != null && s.Caveat.StartsWith("Shared ids"));
            if (firstCaveat != null)
                foreach (var later in result.Steps.Where(s => s.Index > firstCaveat.Index && s.Caveat == null))
                    later.Caveat = $"Upper bound: inherits the shared-id issue from step {firstCaveat.Index + 1}.";
            foreach (var s in result.Steps.Where(s => s.Count is long c && s.TableTotal is long t && t > 50 && c >= 0.8 * t))
                result.Warnings.Add($"Step {s.Index + 1} reaches {s.Count:N0} of all {s.TableTotal:N0} {s.EntityName} rows ({100.0 * s.Count / s.TableTotal:F0}%), so the trail is too broad to single anything out.");
            result.Warnings.AddRange(compiled.Warnings);
            result.Summary = await SummarizeInvestigationAsync(result, ct) ?? BuildInvestigationFallback(result);
            result.Headline ??= result.Summary;
            return result;
        }

        public async Task<ConceptDataResult> GetInvestigationStepRowsAsync(string productId, string investigationId, int step, int skip = 0, int limit = 50)
        {
            if (!_cache.TryGetValue(CacheKey(productId, investigationId), out CompiledInvestigation compiled) || compiled == null)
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
        }

        private sealed class CatalogLink
        {
            public CatalogEntity From { get; set; }
            public CatalogEntity To { get; set; }
            public string Verb { get; set; }
            public string Description { get; set; }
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
                catalog.Entities.Add(new CatalogEntity
                {
                    Entity = e, TableId = tableId, TableName = tableName, View = view, Columns = columns,
                    Pk = ResolvePkColumnName(columns, view, tableName),
                });
            }
            foreach (var r in content.Relationships ?? new())
            {
                var from = catalog.Entities.FirstOrDefault(x => x.Entity.Id == r.SourceEntityId);
                var to = catalog.Entities.FirstOrDefault(x => x.Entity.Id == r.TargetEntityId);
                if (from == null || to == null) continue;
                // Only relationships the data can actually traverse are offered to the planner.
                if (LinkPairs(from, to).Count == 0) continue;
                catalog.Links.Add(new CatalogLink { From = from, To = to, Verb = r.RelationshipVerb, Description = r.Description });
            }
            return catalog;
        }

        /// <summary>Join pairs (column in <paramref name="next"/>, column in <paramref name="prev"/>).</summary>
        private static List<(string LeftCol, string RightCol)> LinkPairs(CatalogEntity next, CatalogEntity prev) =>
            ResolveAllLinkColumns(next.Columns, next.TableName, next.TableId, next.View,
                                  prev.Columns, prev.TableName, prev.TableId, prev.View);

        // ------------------------------------------------------------------ planning (LLM picks, never writes SQL)

        private sealed class InvestigationPlan
        {
            public string Reading { get; set; }
            public List<string> NotInData { get; set; } = new();
            public List<PlanStep> Steps { get; set; } = new();
        }

        private sealed class PlanStep
        {
            public string Entity { get; set; }
            public string Via { get; set; }
            public string Purpose { get; set; }
            public List<PlanFilter> Filters { get; set; } = new();
            public List<PlanMeasure> Measures { get; set; } = new();
            public List<string> Breakdown { get; set; } = new();
            public PlanRank RankBy { get; set; }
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

        private async Task<InvestigationPlan> PlanAsync(string question, string startHint, Catalog catalog, List<string> feedback, CancellationToken ct)
        {
            var entities = catalog.Entities.Select(e => new
            {
                id = e.Entity.ShortId ?? e.Entity.Id,
                name = e.Entity.Name,
                description = Truncate(e.Entity.Description, 160),
                columns = e.Columns
                    .Where(c => !string.IsNullOrEmpty(c.Name))
                    .OrderBy(c => c.OrdinalPosition ?? int.MaxValue)
                    .Take(60)
                    .Select(c => new { name = c.Name, type = c.DataType, label = c.SemanticProfile?.DisplayName }),
            });
            var links = catalog.Links.Select(l => new
            {
                from = l.From.Entity.ShortId ?? l.From.Entity.Id,
                verb = l.Verb,
                to = l.To.Entity.ShortId ?? l.To.Entity.Id,
            });
            var hint = catalog.Find(startHint);
            var json = JsonSerializer.Serialize(new { entities, relationships = links });

            var prompt = $@"You plan data investigations over a business ontology. You do NOT write SQL.
Turn the question into a PATH of 1-{MaxInvestigationSteps} steps. Each step is one entity; each later step is reached from the
previous step through one of the listed relationships (either direction). Step 1 is where the question's
conditions start (e.g. the disruption at an airport), and the path walks toward what the question asks about
(e.g. the passengers affected). Rows at each step are only those linked to the previous step's rows.

QUESTION: ""{question}""
{(hint != null ? $"The user is looking at: {hint.Entity.Name} (id {hint.Entity.ShortId ?? hint.Entity.Id}). Use it only if it fits the question." : "")}

RULES
- Use ONLY entity ids, relationship verbs and column names from the CATALOG, spelled exactly.
- Filters: {{""column"", ""op"", ""value""}} (or {{""columns"": [...]}} to match ANY of several columns, e.g. origin OR destination) with op one of = != in not_in > >= < <= between contains is_null is_not_null.
  Values are literal data values (codes like ""SLC"", dates as ""YYYY-MM-DD"", lists for in/between). Text comparison is case-insensitive.
- Measures (numbers that make the bottom line): {{""column"", ""agg"": sum|avg|min|max|count_distinct, ""label""}} on numeric
  columns that matter for the question (revenue, delay minutes, cost, quantity, severity score...). Row counts are automatic.
- breakdown: up to 2 low-cardinality text columns per step worth splitting by (status, type, severity, tier...).
- rankBy: {{""column"", ""dir"": ""desc""|""asc""}} so examples show the worst/most important first (e.g. severity, delay, revenue).
- If a link between the start and the target goes through an intermediate entity, include that step.
- Keep the path precise: when a condition from the question also applies to a later step (e.g. the airport also
  appears on flights as departure/arrival), repeat it there as a filter. Shared ids in source data can otherwise
  pull in unrelated rows.
- If part of the question is NOT recorded in any column (e.g. no column records rebooking), list it in notInData
  and, if a close proxy exists, use it and name it as a proxy in reading. Never pretend a proxy is the real thing.
- If nothing in the catalog can answer the question, return ""steps"": [] and explain in notInData.

Return ONLY JSON:
{{""reading"": ""one plain-English sentence of how you read the question, including any proxy"",
  ""notInData"": [""...""],
  ""steps"": [{{""entity"": ""<id>"", ""via"": null | ""<VERB>"", ""purpose"": ""short why"",
              ""filters"": [], ""measures"": [], ""breakdown"": [], ""rankBy"": null}}]}}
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
                _logger.LogWarning(ex, "Investigation planning failed for question {Question}", question);
                return null;
            }
        }

        private static string ExtractJsonObject(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            return start >= 0 && end > start ? raw.Substring(start, end - start + 1) : null;
        }

        private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";

        // ------------------------------------------------------------------ validation + compilation

        private sealed class CompiledInvestigation
        {
            public string ProductId { get; set; }
            public string Dialect { get; set; }
            public List<CompiledStep> Steps { get; } = new();
            public List<string> Warnings { get; } = new();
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
            public CompiledStep Previous { get; set; }
        }

        private CompiledInvestigation Compile(InvestigationPlan plan, Catalog catalog, string dialect, List<string> errors)
        {
            var steps = plan.Steps.Take(MaxInvestigationSteps).ToList();
            if (plan.Steps.Count > MaxInvestigationSteps)
                errors.Add($"Use at most {MaxInvestigationSteps} steps.");

            var compiled = new CompiledInvestigation();
            var ctes = new List<string>();
            CatalogEntity prev = null;

            for (var i = 0; i < steps.Count; i++)
            {
                var ps = steps[i];
                var ce = catalog.Find(ps.Entity);
                if (ce == null) { errors.Add($"Step {i + 1}: entity \"{ps.Entity}\" is not in the catalog."); continue; }

                var cs = new CompiledStep { Index = i, Source = ce, Purpose = ps.Purpose, Cte = $"s{i}" };
                var conditions = new List<string>();

                if (prev != null)
                {
                    var link = catalog.Links.FirstOrDefault(l =>
                        (l.From == prev && l.To == ce || l.From == ce && l.To == prev) &&
                        (string.IsNullOrEmpty(ps.Via) || string.Equals(l.Verb, ps.Via, StringComparison.OrdinalIgnoreCase)))
                        ?? catalog.Links.FirstOrDefault(l => l.From == prev && l.To == ce || l.From == ce && l.To == prev);
                    if (link == null)
                    {
                        errors.Add($"Step {i + 1}: there is no relationship between {prev.Entity.Name} and {ce.Entity.Name}. Go through an entity that links them.");
                        prev = ce;
                        continue;
                    }
                    cs.Via = $"{link.From.Entity.Name} {Humanize(link.Verb)} {link.To.Entity.Name}";
                    var pairs = LinkPairs(ce, prev);
                    cs.MatchedOnPrevious.AddRange(pairs.Select(p => p.RightCol));
                    cs.Previous = compiled.Steps.LastOrDefault();
                    conditions.Add("(" + string.Join(" OR ", pairs.Select(p =>
                        $"{QuoteIdentifier(p.LeftCol, dialect)} IN (SELECT {QuoteIdentifier(p.RightCol, dialect)} FROM s{i - 1} WHERE {QuoteIdentifier(p.RightCol, dialect)} IS NOT NULL)")) + ")");
                }

                foreach (var f in ps.Filters ?? new())
                {
                    var (sql, text, error) = CompileFilter(f, ce, dialect);
                    if (error != null) errors.Add($"Step {i + 1} ({ce.Entity.Name}): {error}");
                    else { conditions.Add(sql); cs.FilterTexts.Add(text); }
                }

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
            string Lit(object v) => text ? ToSqlLiteral(v?.ToString()?.ToLowerInvariant()) : ToSqlLiteral(v);
            var lhs = text ? $"LOWER({q})" : q;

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
                    return ($"{lhs} BETWEEN {Lit(values[0])} AND {Lit(values[1])}", $"{label} between {values[0]} and {values[1]}", null);
                default:
                    if (values.Count != 1 || values[0] == null) return (null, null, $"\"{op}\" on {col.Name} needs one value.");
                    var sqlOp = op == "!=" ? "<>" : op;
                    var word = op switch { "=" => "is", "!=" => "is not", ">" => "above", ">=" => "at least", "<" => "below", "<=" => "at most", _ => op };
                    return ($"{lhs} {sqlOp} {Lit(values[0])}", $"{label} {word} {values[0]}", null);
            }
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
            string.IsNullOrWhiteSpace(name) ? null
                : ce.Columns.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        private static string Label(ColumnVertex c) =>
            !string.IsNullOrWhiteSpace(c.SemanticProfile?.DisplayName) ? c.SemanticProfile.DisplayName : c.Name;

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
                }).ToList();
                return (count, values);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Investigation stats failed. SQL: {Sql}", sql);
                return (null, measures.Select(m => new InvestigationMeasure { Label = m.Label }).ToList());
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

        private async Task<List<OntologyItemRow>> RunRowsAsync(ConnectionDB connection, string dialect, CompiledStep step, int limit, int skip)
        {
            var order = step.OrderBy != null ? $" ORDER BY {step.OrderBy}" : "";
            var off = skip > 0 ? $" OFFSET {skip}" : "";
            var sql = dialect switch
            {
                "sqlserver" => $"{step.With} SELECT * FROM {step.Cte}{(order.Length > 0 ? order : " ORDER BY (SELECT NULL)")} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY",
                "oracle" => $"{step.With} SELECT * FROM {step.Cte}{order} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY",
                _ => $"{step.With} SELECT * FROM {step.Cte}{order} LIMIT {limit}{off}",
            };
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
                        var idLike = string.Equals(col, step.Previous.Source.Pk, StringComparison.OrdinalIgnoreCase)
                                     || col.EndsWith("_id", StringComparison.OrdinalIgnoreCase) && step.Previous.Source.TableName.Split('.').Last().Split('_').Any(w => col.StartsWith(w + "_", StringComparison.OrdinalIgnoreCase));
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
                Path = r.Steps.Select(s => new
                {
                    Step = s.Index + 1,
                    What = s.EntityName,
                    ReachedVia = s.Via,
                    s.Filters,
                    Count = s.Count,
                    OutOfAllInTable = s.TableTotal,
                    s.Caveat,
                    Measures = s.Measures.Where(m => m.Value != null).Select(m => new { m.Label, m.Value }),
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
- Plain business words. NEVER use: record(s), instance, node, edge, link(s), linked, entity, entities, concept, graph,
  CTE, SQL, query, JSON, step. Never show internal ids (like FLT-0000004, DIS-00021, PAX-..., BKG-...).
- If Failure is set: headline explains what is missing; followUps suggest questions the data CAN answer.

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
                _logger.LogWarning(ex, "Investigation summary failed for {Question}", r.Question);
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
                    sb.AppendLine($"{s.Index + 1}. {(s.Caveat != null ? "up to " : "")}**{(s.Count is long c ? c.ToString("N0", CultureInfo.InvariantCulture) : "?")}** {s.EntityName}{(s.Filters.Count > 0 ? $" ({string.Join("; ", s.Filters)})" : "")}");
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
