using ValuePulse.Backend.Services;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Threads;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// PulseIQ deep research: instead of one query, plan a few analysis steps (the headline number, the breakdowns that
/// explain it, a cross-check of the headline from another source, a coverage check), run each, and write a report whose
/// findings cite the steps they rest on. Disagreements between steps (booking revenue vs route revenue) are reported,
/// not hidden. The reader sees the plan, every step's table and SQL, and the usual answer context.
/// </summary>
public sealed class ChatResearchService
{
    private const int MaxSteps = 5;
    private const int RowsForModel = 30;

    private readonly SqlGenerationTool _sqlGeneration;
    private readonly SqlExecutionTool _sqlExecution;
    private readonly OpenAIService _ai;
    private readonly ChatAnswerContextService _answerContext;
    private readonly ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService _business;
    private readonly ILogger<ChatResearchService> _logger;
    private readonly Valuepulse.Backend.Agents.Agents.Sql.SqlAgent _sqlAgent;
    private readonly IAgentResponseMapper _mapper;
    private readonly RepositoryService _repositories;
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;

    public ChatResearchService(
        SqlGenerationTool sqlGeneration,
        SqlExecutionTool sqlExecution,
        OpenAIService ai,
        ChatAnswerContextService answerContext,
        ValuePulse.Backend.API.Hubs.Dashboard.DashboardBusinessContextService business,
        ILogger<ChatResearchService> logger,
        Valuepulse.Backend.Agents.Agents.Sql.SqlAgent sqlAgent,
        IAgentResponseMapper mapper,
        RepositoryService repositories,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        _repositories = repositories;
        _sqlAgent = sqlAgent;
        _mapper = mapper;
        _sqlGeneration = sqlGeneration;
        _sqlExecution = sqlExecution;
        _ai = ai;
        _answerContext = answerContext;
        _business = business;
        _logger = logger;
    }

    // ---------------------------------------------------------------- model I/O

    public sealed class PlanStep
    {
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        /// <summary>headline | breakdown | trend | driver | cross_check | coverage</summary>
        [JsonPropertyName("purpose")] public string Purpose { get; set; } = "";
        [JsonPropertyName("question")] public string Question { get; set; } = "";
    }

    public sealed class Plan
    {
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("steps")] public List<PlanStep> Steps { get; set; } = new();
    }

    public sealed class Finding
    {
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        [JsonPropertyName("steps")] public List<int> Steps { get; set; } = new();
    }

    public sealed class CrossCheck
    {
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        /// <summary>agree | differ</summary>
        [JsonPropertyName("status")] public string Status { get; set; } = "";
        [JsonPropertyName("steps")] public List<int> Steps { get; set; } = new();
    }

    public sealed class Section
    {
        [JsonPropertyName("heading")] public string Heading { get; set; } = "";
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        [JsonPropertyName("bullets")] public List<Finding> Bullets { get; set; } = new();
        /// <summary>The step whose chart or map illustrates this section (0 = none).</summary>
        [JsonPropertyName("visual_step")] public int VisualStep { get; set; }
    }

    public sealed class Report
    {
        [JsonPropertyName("sections")] public List<Section> Sections { get; set; } = new();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("answer")] public string Answer { get; set; } = "";
        [JsonPropertyName("findings")] public List<Finding> Findings { get; set; } = new();
        [JsonPropertyName("cross_checks")] public List<CrossCheck> CrossChecks { get; set; } = new();
        [JsonPropertyName("caveats")] public List<string> Caveats { get; set; } = new();
        [JsonPropertyName("next")] public List<string> Next { get; set; } = new();
        [JsonPropertyName("key_figures")] public List<KeyFigure> KeyFigures { get; set; } = new();
    }

    public sealed class KeyFigure
    {
        [JsonPropertyName("label")] public string Label { get; set; } = "";
        [JsonPropertyName("value")] public string Value { get; set; } = "";
        [JsonPropertyName("note")] public string? Note { get; set; }
    }

    private sealed class StepRun
    {
        public int Number { get; init; }
        public PlanStep Step { get; init; } = new();
        public string? Sql { get; set; }
        public QueryModel? Result { get; set; }
        public AnswerBasis? Basis { get; set; }
        public string? Error { get; set; }
        /// <summary>Figures over the step's FULL result, computed in the warehouse.</summary>
        public string? Stats { get; set; }
        /// <summary>The step's chart or map (same picker as a single answer), with its table and SQL.</summary>
        public Valuepulse.Backend.Agents.Agents.Sql.DataVisualizationPayload? Visual { get; set; }
        /// <summary>This step's own ontology view and data products (only what its SQL read).</summary>
        public AnswerContext? Context { get; set; }
        /// <summary>Lineage of the step's main table.</summary>
        public ValuePulse.Backend.Models.API.Repository.RepositoryBase? Lineage { get; set; }
        public bool Ok => Result?.Success == true && Error == null;
        /// <summary>The same step traced through the product's ontology (verified counts along a path, and its graph).</summary>
        public ValuePulse.Backend.Models.API.Semantic.InvestigationResult? Trace { get; set; }
    }

    /// <summary>A traced answer that found rows.</summary>
    private static bool Usable(ValuePulse.Backend.Models.API.Semantic.InvestigationResult? t) =>
        // the path's last step must have found rows (a path ending in 0 shows nothing), or a ranking must have items
        t != null && t.Error == null && t.Steps.Count > 0 && (t.Steps[^1].Count > 0 || t.Ranking?.Rows?.Count > 0);

    /// <summary>Traces a question through the product's ontology in its own scope (null when not possible).</summary>
    private Task<ValuePulse.Backend.Models.API.Semantic.InvestigationResult?> TraceAsync(long? productId, string question, string? previous, SemaphoreSlim gate) =>
        productId == null || string.IsNullOrWhiteSpace(question)
            ? Task.FromResult<ValuePulse.Backend.Models.API.Semantic.InvestigationResult?>(null)
            : Task.Run(async () =>
            {
                await gate.WaitAsync();
                try
                {
                    using var scope = _scopes.CreateScope();
                    var data = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                        .GetRequiredService<ValuePulse.Backend.API.Service.IOntologyGraphExplorerService>(scope.ServiceProvider);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var r = await data.InvestigateAsync(productId.Value.ToString(),
                        new ValuePulse.Backend.Models.API.Semantic.InvestigationRequest { Question = question, MinSteps = 1, Previous = previous }, default);
                    _logger.LogInformation("Research trace in {Ms} ms: {Error} | {Path} | notInData {NotIn} | {Question}", sw.ElapsedMilliseconds,
                        r?.Error ?? "ok", string.Join(" > ", r?.Steps.Select(x => $"{x.EntityName}({x.Count})") ?? Enumerable.Empty<string>()), r?.NotInData.Count ?? 0, question);
                    return (ValuePulse.Backend.Models.API.Semantic.InvestigationResult?)r;
                }
                catch (Exception ex)
                {
                    _logger.LogInformation(ex, "Research trace skipped: {Question}", question);
                    return null;
                }
                finally { gate.Release(); }
            });

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // ---------------------------------------------------------------- run

    public async Task<OrchestrationResult> RunAsync(OrchestrationContext context)
    {
        var question = context.Message ?? "";

        // 1. plan
        await context.ReportProgressAsync("Planning the research...", "working", null);
        var plan = await PlanAsync(context, question);
        if (plan.Steps.Count == 0)
            return Fail("I couldn't plan an analysis for that question. Try asking it a little more specifically.");

        // 2. run the steps in parallel (up to 3 at once), each on its own copy of the turn's context: SQL generation
        // and execution, warehouse figures and the visual. Ontology and lineage follow, one at a time.
        var steps = plan.Steps.Take(MaxSteps).ToList();
        // the question and every step are also traced through the ontology (own scopes, 3 at a time), alongside the SQL
        var productId = AgentOrchestrator.ProductOf(context);
        var traceGate = new SemaphoreSlim(3);
        var mainTrace = TraceAsync(productId, question, null, traceGate);
        // the question's own trace first: its counts and date spans are the facts every step builds on (the same
        // hurricane window in every step, not one step guessing Sep 8-12 and another Sep 24-28)
        string? facts = null;
        if (productId != null)
        {
            await context.ReportProgressAsync("Establishing the facts through the ontology...", "working", null);
            await Task.WhenAny(mainTrace, Task.Delay(TimeSpan.FromSeconds(50)));
            if (mainTrace.IsCompletedSuccessfully && Usable(mainTrace.Result)) facts = TraceText(mainTrace.Result!);
        }
        var stepTraces = steps.Select(st => TraceAsync(productId, st.Question,
            facts == null ? question : $"{question}\nAlready established:\n{facts}", traceGate)).ToList();
        var gate = new SemaphoreSlim(3);
        await context.ReportProgressAsync($"Running {steps.Count} research steps in parallel...", "working", null);
        var tasks = steps.Select(async (step, i) =>
        {
            await gate.WaitAsync();
            try
            {
                var own = context.DeepCopy();
                await context.ReportProgressAsync($"Step {i + 1} of {steps.Count}: {step.Title}...", "working", null);
                return await RunStepAsync(own, question, step, i + 1, facts);
            }
            finally { gate.Release(); }
        }).ToList();
        var runs = (await Task.WhenAll(tasks)).OrderBy(r => r.Number).ToList();
        var number = runs.Count;
        // a headline that found nothing is usually the wrong path through the data: answer the question directly once
        var headline = runs.FirstOrDefault(r => r.Step.Purpose == "headline") ?? runs.FirstOrDefault();
        if (headline != null && (!headline.Ok || (headline.Result?.Output?.Rows?.Data?.Count ?? 0) == 0))
        {
            number++;
            await context.ReportProgressAsync($"Step {number}: the first approach found no data, answering directly...", "working", null);
            runs.Add(await RunStepAsync(context, question, new PlanStep
            {
                Title = "Direct answer",
                Purpose = "headline",
                Question = $"{question}. Use the table of business events (bookings, orders, transactions) and the declared joins; " +
                           $"do not use {string.Join(", ", TablesIn(headline.Sql).Select(t => t.Split('.').Last().Trim('`', '"')).Distinct())} as the source of the measure.",
            }, number, facts));
        }

        foreach (var r in runs) await AttachContextAsync(context, r);

        // the traces (bounded wait: the SQL report never waits long for them)
        ValuePulse.Backend.Models.API.Semantic.InvestigationResult? traced = null;
        if (productId != null)
        {
            await context.ReportProgressAsync("Tracing the findings through the ontology...", "working", null);
            var all = stepTraces.Prepend(mainTrace).ToList();
            await Task.WhenAny(Task.WhenAll(all), Task.Delay(TimeSpan.FromSeconds(60)));
            traced = mainTrace.IsCompletedSuccessfully && Usable(mainTrace.Result) ? mainTrace.Result : null;
            for (var i = 0; i < stepTraces.Count; i++)
            {
                var run = runs.FirstOrDefault(r => r.Number == i + 1);
                if (run != null && stepTraces[i].IsCompletedSuccessfully && Usable(stepTraces[i].Result)) run.Trace = stepTraces[i].Result;
            }
        }

        if (!runs.Any(r => r.Ok))
            return Fail("None of the research steps could run against this data. " + (runs.FirstOrDefault()?.Error ?? ""));

        // 3. report
        await context.ReportProgressAsync("Writing the report...", "working", null);
        var report = await SynthesizeAsync(context, question, plan, runs, traced);

        // 4. answer context: every table the steps read, the plan, the cross-checks
        AnswerContext? answer = null;
        try
        {
            var allSql = string.Join("\n;\n", runs.Where(r => r.Ok).Select(r => r.Sql));
            var tables = runs.Where(r => r.Ok).SelectMany(r => TablesIn(r.Sql)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            context.AnswerBasis = null;
            context.NoteResult(null, null); // nor the previous query's row count or figures
            answer = await _answerContext.BuildAsync(context, tables, allSql);
            if (answer != null) AddResearchStages(answer, plan, runs, report);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Research answer context could not be built."); }

        // the last successful step is what a follow-up question builds on
        var last = runs.LastOrDefault(r => r.Ok);
        if (last?.Sql != null && context.SqlState != null) context.SqlState.LastExecutedSql = last.Sql;

        return new OrchestrationResult
        {
            Success = true,
            ShouldTerminate = true,
            Output = new Conversation { Type = "response", Chunks = Chunks(report, runs, answer, traced, productId) },
        };
    }

    private static OrchestrationResult Fail(string message) => new()
    {
        Success = false,
        ShouldTerminate = true,
        Output = new Conversation { Type = "response", Chunks = new List<FormatCompoundBaseDto> { new FormatMarkdownDto { Data = message } } },
    };

    // ---------------------------------------------------------------- plan

    private async Task<Plan> PlanAsync(OrchestrationContext context, string question)
    {
        var catalog = LegacyCatalog ? LegacyCatalogText(context) : Catalog(context, question);
        var prompt = $@"You are a senior data analyst planning a short, rigorous analysis for a business user.

QUESTION
{question}

DATA AVAILABLE (tables, their columns, and defined measures)
{catalog}

Plan 3 to {MaxSteps} steps. Each step is ONE query a SQL engineer will write against the data above.
- Step 1 answers the question directly (purpose ""headline""). Compute it from the table whose rows are the business
  event the question is about (bookings, orders, transactions, flights), reaching the grouping through the listed
  joins (e.g. booking -> flight -> airport). Reference or summary tables (routes, directories, mappings) are only for
  a cross-check, never the headline.
- Then 1-2 steps that explain it: a breakdown, a trend over time, or the main driver (purpose ""breakdown"", ""trend"" or ""driver"").
- If the headline metric could also be computed from ANOTHER table (for example revenue on bookings and on routes),
  add a step that computes it from that other source so the two can be compared (purpose ""cross_check"").
- If the answer is per entity (per airport, per customer...), add a step that counts how many of that entity exist
  and how many have data, so the report can say what is missing (purpose ""coverage"").
- Each `question` is precise and self-contained: name the metric, the grouping, the source table when it matters,
  and any time window. No step may modify data.
- IMPACT / EFFECT questions (""impact of X on Y"", ""how does X affect Y""): include a step that COMPARES outcomes with
  and without X (e.g. average delay, cancellation rate and load factor for disrupted vs undisrupted flights). That
  comparison is the measure of impact; counting X alone is not.
- Ranking a RATE or SHARE across groups (routes, airports): only among groups with enough volume (e.g. at least 100
  flights); put the minimum in the step's question.
- If the user asks for a MAP, keep ""on a map"" in step 1's question so it returns coordinates (both ends for routes).
- Use the business vocabulary of the question; do not invent tables or columns that are not listed.
- CERTIFIED METRICS (marked [certified]) are the business's approved definitions: when one fits a step, name it in that
  step's question and use it as defined. Only invent a metric when none fits, and then say in the step what it measures.
- Codes and categories: use the listed values and their meanings (e.g. a status code that means ""in default"").

Return JSON only:
{{
  ""title"": ""Short report title, e.g. Booking revenue by airport"",
  ""steps"": [ {{ ""title"": ""3-6 words"", ""purpose"": ""headline"", ""question"": ""..."" }} ]
}}";
        try
        {
            var raw = await _ai.GetChatCompletionAsync(prompt, Ctx(context, "research-planner", "Research Planner"));
            var plan = JsonSerializer.Deserialize<Plan>(LlmJsonHelper.ExtractJsonBlock(raw), Json) ?? new Plan();
            plan.Steps = plan.Steps.Where(s => !string.IsNullOrWhiteSpace(s.Question)).Take(MaxSteps).ToList();
            return plan;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Research planning failed.");
            return new Plan();
        }
    }

    /// <summary>Experiments only (ContextLift): true = the planner catalog as before (stored column list, first 8
    /// measures, no certified-metric rule).</summary>
    public static bool LegacyCatalog { get; set; }

    private static string LegacyCatalogText(OrchestrationContext context)
    {
        var sb = new StringBuilder();
        var viewByTable = (context.SemanticViews ?? new())
            .GroupBy(v => (v.TableId ?? "").Split('/').Last(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var t in (context.ScopedMetadata ?? new()).Where(t => t.TableVertex != null).Take(40))
        {
            var columns = (t.ColumnVertices ?? new()).Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Take(30);
            viewByTable.TryGetValue(t.TableVertex.Key ?? "", out var view);
            sb.Append($"- {t.TableVertex.Name}: {string.Join(", ", columns)}");
            if (view?.Measures?.Count > 0)
                sb.Append($" | measures: {string.Join("; ", view.Measures.Where(m => m.BusinessSource == null).Take(8).Select(m => $"{m.Label ?? m.Name} = {m.Expression}"))}");
            var joins = (view?.Relationships ?? new()).Where(r => !string.IsNullOrWhiteSpace(r.JoinExpression)).Take(6).Select(r => r.JoinExpression).ToList();
            if (joins.Count > 0) sb.Append($" | joins: {string.Join("; ", joins)}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Short(string s) { var t = s.Trim(); return t.Length <= 40 ? t : t[..40] + "..."; }

    /// <summary>Tables, columns and measures in scope, compact enough for a planning prompt.</summary>
    private static string Catalog(OrchestrationContext context, string? question = null)
    {
        var terms = question == null ? null : MeasureMatcher.Terms(question);
        var sb = new StringBuilder();
        var viewByTable = (context.SemanticViews ?? new())
            .GroupBy(v => (v.TableId ?? "").Split('/').Last(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var nameByKey = (context.ScopedMetadata ?? new()).Where(t => t.TableVertex?.Key != null)
            .GroupBy(t => t.TableVertex.Key).ToDictionary(g => g.Key, g => g.First().TableVertex.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var t in (context.ScopedMetadata ?? new()).Where(t => t.TableVertex != null).Take(40))
        {
            var name = t.TableVertex.Name;
            var dataset = context.Datasets?.FirstOrDefault(d => (d.Id ?? "").Split('/').Last() == t.TableVertex.Key)?.Name;
            // columns live in ColumnVertices or ColumnsWithProfiles depending on how the product was built
            var colVertices = (t.ColumnVertices?.Count > 0 ? t.ColumnVertices : t.ColumnsWithProfiles?.Select(c => c.Column).Where(c => c != null).ToList())
                              ?? new List<ValuePulse.Backend.Models.Graph.ColumnVertex>();
            var columns = colVertices.Where(c => !string.IsNullOrWhiteSpace(c.Name)).Take(40).Select(c =>
                c.Values is { Count: > 0 and <= 12 } v
                    ? $"{c.Name} ({string.Join(", ", v.Select(x => string.IsNullOrWhiteSpace(x.Meaning) ? $"'{x.Value}'" : $"'{x.Value}'={Short(x.Meaning!)}"))})"
                    : c.Name);
            viewByTable.TryGetValue(t.TableVertex.Key ?? "", out var view);
            sb.Append($"- {name}{(dataset != null ? $" ({dataset})" : "")}");
            if (!string.IsNullOrWhiteSpace(view?.RowGranularity)) sb.Append($" [one row = {view!.RowGranularity}]");
            sb.Append($": {string.Join(", ", columns)}");
            if (view?.Measures?.Count > 0)
            {
                // certified KPIs first, then the measures this question mentions (not the first few in storage order)
                var picked = MeasureMatcher.Select(view.Measures.Where(m => m.IsValid), terms).Take(10).ToList();
                if (picked.Count > 0)
                    sb.Append($" | measures: {string.Join("; ", picked.Select(m => $"{(m.BusinessSource == "certified KPI" ? "[certified] " : "")}{m.Label ?? m.Name} = {m.Expression}"))}");
            }
            var joins = (view?.Relationships ?? new()).Where(r => !string.IsNullOrWhiteSpace(r.JoinExpression)).Take(6)
                .Select(r => $"{(nameByKey.TryGetValue((r.TargetTableId ?? "").Split('/').Last(), out var tn) ? tn : (r.TargetTableId ?? "").Split('/').Last())} ON {r.JoinExpression}")
                .ToList();
            if (joins.Count > 0) sb.Append($" | joins: {string.Join("; ", joins)}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- steps

    private async Task<StepRun> RunStepAsync(OrchestrationContext context, string question, PlanStep step, int number, string? facts = null)
    {
        var run = new StepRun { Number = number, Step = step };
        var request = $"{step.Question}\n\n(This is step {number} of a deeper analysis of: \"{question}\". Answer only this step.)"
                      + (facts == null ? "" : $"\n\nFacts already established through the product's ontology (use these dates, places and scope; " +
                                               $"do not assume a different window or period):\n{facts}");
        try
        {
            context.AnswerBasis = null;
            context.NoteResult(null, null); // nor the previous query's row count or figures
            // the step's query from the ontology-grounded SQL engine (two candidates, the data looked at first, code checks,
            // one repair) when the chat is about a data product; the classic generator otherwise, or if the engine has
            // no answer. Everything after the SQL (figures, visual, ontology, lineage, report) is the same either way.
            var productId = AgentOrchestrator.ProductOf(context);
            if (productId != null && !string.Equals(Environment.GetEnvironmentVariable("PULSEIQ_RESEARCH_ENGINE"), "off", StringComparison.OrdinalIgnoreCase)
                                  && !string.Equals(Environment.GetEnvironmentVariable("PULSEIQ_SQL_ENGINE"), "off", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var engine = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                        .GetRequiredService<ValuePulse.Backend.API.Service.IOntologyGraphExplorerService>(scope.ServiceProvider);
                    var a = await engine.AnswerWithSqlAsync(productId.Value.ToString(), request, question, default, summarize: false, showMeasure: true);
                    if (a?.Success == true && a.Query != null && !string.IsNullOrWhiteSpace(a.Sql))
                    {
                        run.Sql = a.Sql;
                        run.Result = a.Query;
                        _logger.LogInformation("Research step {Number} by the SQL engine: {Ran}/{Candidates} candidates ran, {Agree} agree, {Rows} rows",
                            number, a.Ran, a.Candidates, a.Agreeing, a.Rows.Count);
                    }
                }
                catch (Exception ex) when (!AgentOrchestrator.ProviderUnavailable(ex))
                {
                    _logger.LogInformation(ex, "Research step {Number}: SQL engine skipped, using the classic generator.", number);
                }
            }
            if (run.Result?.Success != true)
                run.Sql = await _sqlGeneration.ExecuteAsync(new Dictionary<string, object> { { "user_request", request } }, context) as string;
            run.Basis = context.AnswerBasis;
            for (var attempt = 0; attempt < 2 && !string.IsNullOrWhiteSpace(run.Sql) && run.Result?.Success != true; attempt++)
            {
                var exec = await _sqlExecution.ExecuteAsync(new Dictionary<string, object> { { "sql", run.Sql! } }, context) as RichAgentResult;
                run.Result = (exec?.MainOutput as SqlGenerationResult)?.QueryResult;
                if (run.Result?.Success == true) break;
                // one repair: give the error back to the SQL step
                var error = run.Result?.ErrorMessage ?? "The query failed.";
                if (attempt == 1) { run.Error = error; break; }
                run.Sql = await _sqlGeneration.ExecuteAsync(new Dictionary<string, object>
                {
                    { "user_request", $"{request}\n\nThe previous SQL failed.\nFAILED SQL: {run.Sql}\nERROR: {error}\nFix it.{Valuepulse.Backend.Agents.Agents.Sql.SqlAgent.RepairHint(error)}" },
                }, context) as string;
                run.Basis = context.AnswerBasis ?? run.Basis;
            }
            if (string.IsNullOrWhiteSpace(run.Sql)) run.Error ??= "No query could be written for this step.";
            // ran but empty: one retry as a ranking without the step's own cut-offs
            if (run.Result?.Success == true && run.Result.Output?.Rows?.Data is { Count: 0 })
            {
                context.AnswerBasis = run.Basis;
                if (await _sqlAgent.RelaxEmptyAsync(context, run.Sql!, request) is { } relaxed)
                {
                    (run.Sql, run.Result) = relaxed;
                    run.Basis = context.AnswerBasis ?? run.Basis;
                }
            }
            if (run.Basis != null && run.Result?.Success == true)
            {
                run.Basis.Shown = run.Result.Output?.Rows?.Data?.Count;
                run.Basis.Truncated = run.Basis.Shown >= 1000;
            }
            if (run.Result?.Success == true && run.Error == null)
            {
                var rowCount = run.Result.Output?.Rows?.Data?.Count ?? 0;
                // figures over the FULL result (the report never reasons from a row sample)
                if (rowCount > 1)
                {
                    context.AnswerBasis = run.Basis;
                    run.Stats = await _sqlAgent.WarehouseStatsAsync(context, run.Result);
                }
                // the same chart/map choice as a single answer
                if (rowCount > 0)
                {
                    try { run.Visual = await _sqlAgent.VisualizeAsync(run.Result, context, step.Question, step.Title); }
                    catch (Exception ex) { _logger.LogInformation(ex, "Research step {Number} has no visual.", number); }
                }
                if (context.SqlState != null) context.SqlState.LastExecutedSql = run.Sql;
            }
        }
        catch (Exception ex) when (!AgentOrchestrator.ProviderUnavailable(ex))
        {
            _logger.LogInformation(ex, "Research step {Number} failed.", number);
            run.Error = ex.Message;
        }
        return run;
    }

    /// <summary>
    /// The step's own ontology and lineage (the tables its SQL read). Runs after the parallel phase, one step at a
    /// time: it reads the request's database context, which is not safe to share across threads.
    /// </summary>
    private async Task AttachContextAsync(OrchestrationContext context, StepRun run)
    {
        if (!run.Ok) return;
        try
        {
            var tables = TablesIn(run.Sql).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            context.AnswerBasis = null;
            context.NoteResult(null, null); // nor the previous query's row count or figures
            run.Context = await _answerContext.BuildAsync(context, tables, run.Sql);
            var main = run.Context?.Assets.FirstOrDefault(a => a.Used && a.TableKey != null)?.TableKey;
            if (main != null) run.Lineage = await _repositories.GetRepositoryDetailsAsync("Table/" + main);
        }
        catch (Exception ex) { _logger.LogInformation(ex, "Research step {Number}: ontology/lineage not available.", run.Number); }
    }

    // ---------------------------------------------------------------- report

    private static string TraceText(ValuePulse.Backend.Models.API.Semantic.InvestigationResult t)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Ontology trace (counts verified along the ontology's links; use these for counts of the entities on the path):");
        if (!string.IsNullOrWhiteSpace(t.Reading)) sb.AppendLine($"Read as: {t.Reading}");
        foreach (var st in t.Steps)
        {
            sb.Append($"- {st.EntityName}: {st.Count:N0} rows");
            if (st.Filters.Count > 0) sb.Append($" where {string.Join("; ", st.Filters)}");
            if (!string.IsNullOrWhiteSpace(st.Dates)) sb.Append($" · dates: {st.Dates}");
            if (st.Measures.Count > 0) sb.Append(" · " + string.Join(", ", st.Measures.Where(m => m.Value != null).Select(m => $"{m.Label} = {m.Value:N2}")));
            sb.AppendLine();
        }
        if (t.Ranking?.Rows?.Count > 0)
            sb.AppendLine($"Ranking ({t.Ranking.Label}): " + string.Join(", ", t.Ranking.Rows.Take(5).Select(r => $"{r.Name} {r.Value:N0}")));
        return sb.ToString();
    }

    private async Task<Report> SynthesizeAsync(OrchestrationContext context, string question, Plan plan, List<StepRun> runs,
        ValuePulse.Backend.Models.API.Semantic.InvestigationResult? traced = null)
    {
        var evidence = new StringBuilder();
        if (traced != null)
        {
            evidence.AppendLine("## The question traced through the ontology");
            evidence.AppendLine(TraceText(traced));
        }
        foreach (var r in runs)
        {
            evidence.AppendLine($"## Step {r.Number}: {r.Step.Title} (purpose: {r.Step.Purpose})");
            evidence.AppendLine($"Question: {r.Step.Question}");
            if (r.Basis != null) evidence.AppendLine($"Basis: {r.Basis.Describe()}");
            if (!r.Ok) { evidence.AppendLine($"This step could not run: {FriendlyError(r.Error)}"); continue; }
            if (r.Stats != null) evidence.AppendLine(r.Stats);
            var money = r.Result?.Output?.Columns?.Data?.Select(c => c.Name).Where(n => MoneyColumn.IsMatch(n ?? "")).ToList();
            if (money?.Count > 0) evidence.AppendLine($"Money columns (US dollars): {string.Join(", ", money)}");
            evidence.AppendLine(Table(r.Result!, RowsForModel));
            if (r.Trace != null) evidence.AppendLine(TraceText(r.Trace));
        }

        var prompt = $@"You are a senior data analyst writing a short research report for a business reader.

QUESTION
{question}

EVIDENCE (each step's query result; numbers below are the only facts you may use)
{evidence}

Write the report as a few SECTIONS, each answering one part of the question (e.g. ""Network impact"", ""Which routes
are most exposed"", ""By disruption type""):
- `answer`: 2-3 sentences that answer the question directly with the key numbers (the headline).
- `sections`: 2-4 sections. Each has a short `heading`, 1-2 sentences of `text`, and 1-4 `bullets`; every bullet cites
  the step numbers it rests on in `steps`. Put the measured impact (with vs without) first when the question is about
  impact. Set `visual_step` to the step whose chart or map best illustrates the section (0 if none); use each step at
  most once, and use the step with a map for the first section when the question asks for a map.
- `cross_checks`: when two steps measure the same thing differently, say whether they agree (`status` ""agree"" or
  ""differ"", with how much and which one answers the question). Empty when no step overlaps.
- `caveats`: only what changes how to read the answer (coverage, minimum volumes used, failed steps, assumptions).
- `next`: 2-3 follow-up questions.
- Totals, averages and shares come from the ""Computed in the warehouse"" figures; the listed rows are only the first and
  last rows of each result. Never say a ranking covers only the listed rows; never call a result a sample.
- Never invent numbers. When one step returned no rows but another answers the question, answer from the one with data.
- An ""Ontology trace"" counts rows along the ontology's real links (e.g. the flights a ground stop actually hit). When a
  step's query and its trace count the same thing differently, prefer the trace for that count and say so in cross_checks.
- Format every number for a business reader:
  money (the ""Money columns"" and anything named revenue, cost, price, fare, sales, spend) with a $ sign, compact when
  large: $99.1M, $4.13M, $872K, and exact when small: $1,240, $94; a negative amount as -$1.5M;
  rates and shares as percentages (19.0%, not 0.19); counts with separators (18,946) or compact when very large (1.2M flights).
- `key_figures`: the 3-4 numbers a reader should remember (the total, the average, the best and the worst, or the
  measured impact), each with a short `label` (2-4 words), the formatted `value` (as above) and a short `note` (what or
  when, e.g. ""Dec 2025"", ""per month"", ""vs 85.7% without""). Only figures from the evidence.

Return JSON only:
{{ ""title"": ""{plan.Title.Replace("\"", "'")}"", ""answer"": ""..."",
  ""sections"": [{{ ""heading"": ""..."", ""text"": ""..."", ""bullets"": [{{ ""text"": ""..."", ""steps"": [1] }}], ""visual_step"": 1 }}],
  ""cross_checks"": [{{ ""text"": ""..."", ""status"": ""agree"", ""steps"": [1, 3] }}], ""caveats"": [""...""], ""next"": [""...""],
  ""key_figures"": [{{ ""label"": ""..."", ""value"": ""$99.1M"", ""note"": ""..."" }}] }}";
        try
        {
            var raw = await _ai.GetChatCompletionAsync(prompt, Ctx(context, "research-report", "Research Report"));
            var report = JsonSerializer.Deserialize<Report>(LlmJsonHelper.ExtractJsonBlock(raw), Json) ?? new Report();
            if (string.IsNullOrWhiteSpace(report.Title)) report.Title = plan.Title;
            return report;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Research report could not be written.");
            return new Report { Title = plan.Title, Answer = "The analysis ran, but the report could not be written. The evidence for each step is below." };
        }
    }

    /// <summary>A result as a compact pipe table for the model.</summary>
    private static string Table(QueryModel q, int max)
    {
        var cols = q.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new List<string>();
        var rows = q.Output?.Rows?.Data ?? new List<List<object>>();
        var sb = new StringBuilder();
        // the first and the last rows (the leaders and the laggards); totals and shares come from the warehouse figures
        var head = rows.Count > max + 10 ? rows.Take(max).ToList() : rows;
        var tail = rows.Count > max + 10 ? rows.Skip(rows.Count - 10).ToList() : new List<List<object>>();
        sb.AppendLine(tail.Count > 0
            ? $"{rows.Count} rows in the full result; listed: the first {head.Count} and the last {tail.Count} (the reader sees all {rows.Count})"
            : $"{rows.Count} row(s), all listed");
        sb.AppendLine(string.Join(" | ", cols));
        foreach (var r in head) sb.AppendLine(string.Join(" | ", r.Select(v => v?.ToString() ?? "")));
        if (tail.Count > 0)
        {
            sb.AppendLine("...");
            foreach (var r in tail) sb.AppendLine(string.Join(" | ", r.Select(v => v?.ToString() ?? "")));
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- output

    private static readonly System.Text.RegularExpressions.Regex CoordColumn =
        new(@"(^|_)(lat|latitude|lon|lng|longitude)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex RateColumn =
        new(@"(^|_)(rate|share|ratio|pct|percent|percentage)($|_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static string Cite(List<int> steps) =>
        steps.Count == 0 ? "" : " " + string.Join("", steps.Distinct().OrderBy(s => s).Select(s => $"<sup data-cite>{s}</sup>"));

    /// <summary>A step's table for readers: no coordinate columns, rates as percentages.</summary>
    private static FormatTableDto ReadableTable(StepRun r)
    {
        var cols = r.Result!.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new List<string>();
        var keep = cols.Select((c, i) => (c, i)).Where(x => !CoordColumn.IsMatch(x.c ?? "")).ToList();
        string Cell(object? v, string col)
        {
            if (v == null) return "";
            if (RateColumn.IsMatch(col) && double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && Math.Abs(d) <= 1.0001)
                return (d * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            return v.ToString() ?? "";
        }
        var rows = (r.Result.Output?.Rows?.Data ?? new List<List<object>>()).Take(200)
            .Select(row => keep.Select(k => k.i < row.Count ? Cell(row[k.i], k.c) : "").ToList()).ToList();
        return new FormatTableDto
        {
            Data = new FormatTableDto.ViewTableDto { Columns = keep.Select(k => k.c).ToList(), Rows = rows, Limit = 200, ExecutedSql = r.Sql },
        };
    }

    /// <summary>The step's chart or map with its table and SQL, as the tabs a single answer shows.</summary>
    private FormatTabsDto? VisualTabs(StepRun r)
    {
        if (r.Visual == null) return null;
        try
        {
            var tabs = _mapper.MapToResponseChunks(r.Visual).OfType<FormatTabsDto>().FirstOrDefault();
            if (tabs == null) return null;
            // the evidence table, readable: no coordinates, rates as %
            for (var i = 0; i < tabs.Data.Count; i++)
                if (tabs.Data[i] is FormatTableDto) tabs.Data[i] = ReadableTable(r);
            AddOntologyAndLineage(tabs, r);
            if (tabs.Widget != null) tabs.Widget.Title = r.Step.Title;
            return tabs;
        }
        catch { return null; }
    }

    private FormatTabsDto EvidenceTabs(StepRun r)
    {
        var tabs = new FormatTabsDto
        {
            Title = $"[{r.Number}] {r.Step.Title}",
            Names = new List<string> { "Table", "SQL" },
            Data = new List<FormatCompoundBaseDto> { ReadableTable(r), new FormatSqlDto { Data = SqlFormatterHelper.Format(r.Sql!) } },
            // no chart for this step: it can still go on a dashboard as a table
            Widget = new AnswerWidgetDto
            {
                Title = r.Step.Title,
                Sql = r.Sql!,
                ChartType = "table",
                Columns = r.Result?.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new(),
            },
        };
        AddOntologyAndLineage(tabs, r);
        return tabs;
    }

    /// <summary>Every research visual carries its own Ontology and Lineage, like a single answer.</summary>
    private static void AddOntologyAndLineage(FormatTabsDto tabs, StepRun r)
    {
        tabs.Names ??= new List<string>();
        if (r.Context != null)
        {
            // the step's stages would draw a second reasoning box: the tab needs the ontology and data products only
            r.Context.Stages = r.Context.Stages.Where(x => x.Stage is TraceModel).ToList();
            tabs.Data.Add(new FormatAnswerContextDto { Data = r.Context });
            tabs.Names.Add("Ontology");
        }
        if (r.Lineage != null)
        {
            tabs.Data.Add(new FormatLineageDto { Data = r.Lineage });
            tabs.Names.Add("Lineage");
        }
    }

    private List<FormatCompoundBaseDto> Chunks(Report report, List<StepRun> runs, AnswerContext? answer,
        ValuePulse.Backend.Models.API.Semantic.InvestigationResult? traced = null, long? productId = null)
    {
        var chunks = new List<FormatCompoundBaseDto>
        {
            new FormatMarkdownDto { Data = $"## {report.Title}\n\n{KeyFiguresHtml(report.KeyFigures)}{report.Answer}" },
        };
        var pid = productId?.ToString() ?? "";
        // the whole question as a path with a KPI card per step and its answer graph
        if (traced != null) chunks.Add(new FormatInvestigationDto { Title = "How the answer runs through the data", ProductId = pid, Data = traced });
        var shown = new HashSet<int>();

        // sections: the finding, then the chart or map that shows it
        foreach (var section in report.Sections)
        {
            var md = new StringBuilder();
            md.AppendLine($"### {section.Heading}");
            if (!string.IsNullOrWhiteSpace(section.Text)) md.AppendLine().AppendLine(section.Text);
            if (section.Bullets.Count > 0) md.AppendLine();
            foreach (var b in section.Bullets) md.AppendLine($"- {b.Text}{Cite(b.Steps)}");
            chunks.Add(new FormatMarkdownDto { Data = md.ToString() });

            var run = runs.FirstOrDefault(r => r.Number == section.VisualStep && r.Ok);
            if (run != null && shown.Add(run.Number) && VisualTabs(run) is { } tabs)
            {
                tabs.Title = $"[{run.Number}] {run.Step.Title}";
                chunks.Add(tabs);
            }
            // the section's step traced through the ontology (a path worth a graph: 2+ steps or a ranking)
            var tracedRun = runs.FirstOrDefault(r => r.Number == section.VisualStep) ?? runs.FirstOrDefault(r => section.Bullets.Any(b => b.Steps.Contains(r.Number)));
            // only a trace that answered its step fully (nothing it had to leave out): a partial one is noise under the chart
            if (tracedRun?.Trace is { } t && (t.Steps.Count > 1 || t.Ranking?.Rows?.Count > 0) && t.NotInData.Count == 0
                && !ReferenceEquals(t, traced) && t.Question != traced?.Question)
            {
                chunks.Add(new FormatInvestigationDto { Title = $"[{tracedRun.Number}] {tracedRun.Step.Title}", ProductId = pid, Data = t });
                tracedRun.Trace = null; // shown once
            }
        }
        // an older report shape (findings without sections) still reads
        if (report.Sections.Count == 0 && report.Findings.Count > 0)
            chunks.Add(new FormatMarkdownDto { Data = "### Findings\n\n" + string.Join("\n", report.Findings.Select(f => $"- {f.Text}{Cite(f.Steps)}")) });

        var tail = new StringBuilder();
        if (report.CrossChecks.Count > 0)
        {
            tail.AppendLine("### Cross-checks").AppendLine();
            foreach (var c in report.CrossChecks) tail.AppendLine($"- {(c.Status == "differ" ? "⚠️" : "✅")} {c.Text}{Cite(c.Steps)}");
        }
        if (report.Caveats.Count > 0)
        {
            tail.AppendLine().AppendLine("### Caveats").AppendLine();
            foreach (var c in report.Caveats) tail.AppendLine($"- {c}");
        }
        if (tail.Length > 0) chunks.Add(new FormatMarkdownDto { Data = tail.ToString() });

        // evidence: every step not already shown above, folded
        var evidence = new List<FormatCompoundBaseDto>();
        foreach (var r in runs.Where(r => !shown.Contains(r.Number)))
            evidence.Add(r.Ok
                ? (VisualTabs(r) is { } t ? Retitle(t, r) : EvidenceTabs(r))
                : new FormatMarkdownDto { Title = $"[{r.Number}] {r.Step.Title}", Data = $"_This step could not run: {FriendlyError(r.Error)}_" });
        if (evidence.Count > 0) chunks.Add(new FormatEvidenceDto { Title = $"Evidence: {evidence.Count} more step{(evidence.Count == 1 ? "" : "s")}", Data = evidence });

        if (answer != null) chunks.Add(new FormatAnswerContextDto { Data = answer });

        if (report.Next.Count > 0)
            chunks.Add(new FormatButtonsDto
            {
                Justify = "left",
                Data = report.Next.Take(3).Select(q => new FormatButtonsDto.ButtonItem
                {
                    Html = q,
                    Action = new ResponseActionDto { Type = "followup", Prompt = q, Reference = q },
                }).ToList(),
            });
        return chunks;
    }

    private static readonly System.Text.RegularExpressions.Regex MoneyColumn =
        new(@"(revenue|sales|amount|cost|price|fare|spend|profit|income|usd|dollar)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The report's key figures as tiles above its answer (the same tiles a single answer shows).</summary>
    private static string KeyFiguresHtml(List<KeyFigure> figures)
    {
        var shown = figures.Where(f => !string.IsNullOrWhiteSpace(f.Label) && !string.IsNullOrWhiteSpace(f.Value)).Take(4).ToList();
        if (shown.Count == 0) return "";
        var e = (string? x) => System.Net.WebUtility.HtmlEncode(x ?? "");
        return "<ul data-key-figures>" + string.Concat(shown.Select((f, i) =>
                   $"<li{(i == 0 ? " data-accent=\"true\"" : "")}><small>{e(f.Label)}</small><b>{e(f.Value)}</b>{(string.IsNullOrWhiteSpace(f.Note) ? "" : $"<span>{e(f.Note)}</span>")}</li>"))
               + "</ul>\n\n";
    }

    private static FormatTabsDto Retitle(FormatTabsDto t, StepRun r)
    {
        t.Title = $"[{r.Number}] {r.Step.Title}";
        return t;
    }

    /// <summary>The research trace: the plan, then what the steps found and how they cross-check.</summary>
    private static void AddResearchStages(AnswerContext answer, Plan plan, List<StepRun> runs, Report report)
    {
        var planStage = new TracePlan
        {
            Stage = "plan",
            Summary = $"{runs.Count} steps: " + string.Join(" · ", runs.Select(r => r.Step.Title)),
            Sections = new List<TraceSection>
            {
                new()
                {
                    Name = "Research plan",
                    Widgets = runs.Select(r => new TraceWidget
                    {
                        Title = $"[{r.Number}] {r.Step.Title}" + (r.Ok ? "" : " (could not run)"),
                        Metrics = r.Basis?.Metric is { Length: > 0 } m ? new List<string> { m } : new List<string>(),
                        Breakdowns = new List<string> { Purpose(r.Step.Purpose) },
                    }).ToList(),
                },
            },
        };
        var differ = report.CrossChecks.Where(c => c.Status == "differ").ToList();
        var analysis = new TraceAnalysis
        {
            Stage = "analysis",
            Summary = differ.Count > 0
                ? $"{differ.Count} cross-check{(differ.Count == 1 ? "" : "s")} disagree"
                : report.CrossChecks.Count > 0 ? "Cross-checks agree" : $"{report.Sections.Sum(x => x.Bullets.Count) + report.Findings.Count} findings",
            Headline = report.Answer,
            Warnings = differ.Select(c => new AnalystWarning { Title = "Sources disagree", Detail = c.Text, LikelyCause = "unknown" }).ToList(),
            Findings = report.Sections.SelectMany(x => x.Bullets).Select(f => f.Text).Concat(report.Findings.Select(f => f.Text)).ToList(),
            Checks = report.CrossChecks.Where(c => c.Status != "differ").Select(c => c.Text).Concat(report.Caveats).ToList(),
        };
        // order: data, plan, definitions, model, analysis, results (the trace sorts by its own stage order)
        answer.Stages.Insert(Math.Min(1, answer.Stages.Count), new AnswerStage { Title = "Planned the research", Stage = planStage });
        var resultsAt = answer.Stages.FindIndex(s => s.Stage is TraceResults);
        answer.Stages.Insert(resultsAt < 0 ? answer.Stages.Count : resultsAt, new AnswerStage { Title = "Checked the findings", Stage = analysis });
        if (resultsAt >= 0 && answer.Stages[^1].Stage is TraceResults results)
        {
            var ok = runs.Count(r => r.Ok);
            results.Summary = $"Ran {ok} of {runs.Count} research steps" + (differ.Count > 0 ? $"; {differ.Count} source disagreement{(differ.Count == 1 ? "" : "s")} flagged" : "");
            answer.Stages[^1].Title = "Wrote the report";
        }
    }

    /// <summary>A failed step in plain words; the technical error stays in the logs.</summary>
    public static string FriendlyError(string? error)
    {
        var e = error ?? "";
        if (e.Contains("could not be written", StringComparison.OrdinalIgnoreCase) || e.Contains("parse", StringComparison.OrdinalIgnoreCase))
            return "the query for it could not be written.";
        if (e.Contains("UNRESOLVED_COLUMN", StringComparison.OrdinalIgnoreCase) || e.Contains("cannot be resolved", StringComparison.OrdinalIgnoreCase))
            return "the query referred to a column the data doesn't have, and the automatic fix didn't work.";
        if (e.Contains("TABLE_OR_VIEW_NOT_FOUND", StringComparison.OrdinalIgnoreCase))
            return "the query referred to a table that isn't available.";
        if (e.Contains("timeout", StringComparison.OrdinalIgnoreCase) || e.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            return "the query took too long.";
        return "the query failed against the data.";
    }

    private static string Purpose(string p) => p switch
    {
        "headline" => "Headline",
        "breakdown" => "Breakdown",
        "trend" => "Trend",
        "driver" => "Driver",
        "cross_check" => "Cross-check",
        "coverage" => "Coverage",
        _ => string.IsNullOrWhiteSpace(p) ? "Analysis" : char.ToUpperInvariant(p[0]) + p[1..],
    };

    /// <summary>Table names in a SQL text (FROM / JOIN targets), for the answer context.</summary>
    // up to 4 parts (BigLake: project.catalog.namespace.table) and hyphens (BigQuery project ids)
    public static IEnumerable<string> TablesIn(string? sql) =>
        string.IsNullOrWhiteSpace(sql)
            ? Enumerable.Empty<string>()
            : System.Text.RegularExpressions.Regex.Matches(sql, @"\b(?:FROM|JOIN)\s+((?:[`""\[]?[A-Za-z0-9_\-]+[`""\]]?\.){0,3}[`""\[]?[A-Za-z0-9_\-]+[`""\]]?)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                .Select(m => m.Groups[1].Value);

    private static AiModelRequestContext Ctx(OrchestrationContext context, string id, string name) => new()
    {
        CompanyId = context.TenantId,
        UserId = context.UserId,
        SessionId = context.SessionId,
        ThreadId = context.ThreadId,
        ComponentId = id,
        ComponentName = name,
        TierKey = "tier1",
    };
}
