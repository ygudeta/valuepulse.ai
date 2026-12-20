using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Intent;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Agents.Sql
{
    // --- Payload Models (Required for Mapper) ---
    public class DataVisualizationPayload
    {
        public string Title { get; set; }
        public object ChartOptions { get; set; }
        public object View { get; set; }
        public TableDataPayload TableData { get; set; }
        public string ExecutedSql { get; set; }
        public double ExecutionTimeMs { get; set; }
        public List<string> Suggestions { get; set; } = new List<string>();
        public List<FormatCompoundBaseDto> ComplexSuggestions { get; set; } = new List<FormatCompoundBaseDto>();
        public string VisualizationType { get; set; }
        public bool IsChartable { get; set; } = true;
        /// <summary>The visual as a dashboard widget (query + chart settings).</summary>
        public AnswerWidgetDto? Widget { get; set; }
    }

    public class TableDataPayload
    {
        public List<string> Columns { get; set; }
        public List<List<object>> Rows { get; set; }
    }

    public class SqlAgent
    {
        // --- Core Execution Tools ---
        private readonly SqlGenerationTool _sqlGenerationTool;
        private readonly SqlExecutionTool _sqlExecutionTool;
        private readonly ParallelSqlExecutionTool _parallelExecutionTool;

        // --- Advanced Analysis Tools ---
        private readonly DrilldownTool _drilldownTool;
        private readonly RootCauseAnalysisTool _rootCauseTool;
        private readonly AnomalyDetectionTool _anomalyTool;

        // --- Visualization & Intelligence Tools ---
        private readonly IntelligentChartSelectionTool _chartSelectionTool; // This was unused before, now it's integrated.
        private readonly VisualIntelligenceTool _visualIntelligenceTool;
        private readonly VisualizationTool _visualizationTool;
        private readonly ViewHydrationTool _viewHydrationTool;
        private readonly SuggestionTool _suggestionTool;
        private readonly IconSelectionTool _iconSelectionTool;
        private readonly SchemaScopingAgent _schemaScopingAgent;
        private readonly ConceptResolutionTool _conceptResolutionTool;
        private readonly OntologyTraversalTool _ontologyTraversalTool;
        private readonly ClarificationTool _clarificationTool;
        private readonly ILogger<SqlAgent> _logger;

        public SqlAgent(
             SqlGenerationTool sqlGenerationTool,
             SqlExecutionTool sqlExecutionTool,
             ParallelSqlExecutionTool parallelExecutionTool,
             DrilldownTool drilldownTool,
             RootCauseAnalysisTool rootCauseTool,
             AnomalyDetectionTool anomalyTool,
             IntelligentChartSelectionTool chartSelectionTool,
             VisualIntelligenceTool visualIntelligenceTool,
             VisualizationTool visualizationTool,
             ViewHydrationTool viewHydrationTool,
             SuggestionTool suggestionTool,
             IconSelectionTool iconSelectionTool,
             SchemaScopingAgent schemaScopingAgent,
             ConceptResolutionTool conceptResolutionTool,
             OntologyTraversalTool ontologyTraversalTool,
             ClarificationTool clarificationTool,
             ILogger<SqlAgent> logger)
        {
            _sqlGenerationTool = sqlGenerationTool;
            _sqlExecutionTool = sqlExecutionTool;
            _parallelExecutionTool = parallelExecutionTool;
            _drilldownTool = drilldownTool;
            _rootCauseTool = rootCauseTool;
            _anomalyTool = anomalyTool;
            _chartSelectionTool = chartSelectionTool;
            _visualIntelligenceTool = visualIntelligenceTool;
            _visualizationTool = visualizationTool;
            _viewHydrationTool = viewHydrationTool;
            _suggestionTool = suggestionTool;
            _iconSelectionTool = iconSelectionTool;
            _schemaScopingAgent = schemaScopingAgent;
            _conceptResolutionTool = conceptResolutionTool;
            _ontologyTraversalTool = ontologyTraversalTool;
            _clarificationTool = clarificationTool;
            _logger = logger;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            // ROUTING: Dispatch based on Intent (Preserved from original agent)
            switch (context.IntentInfo?.Intent)
            {
                case Intent.Intent.DrillDown:
                    return await ExecuteDrillDownAsync(context);

                case Intent.Intent.DataInvestigation:
                    return await ExecuteInvestigationAsync(context);

                case Intent.Intent.DataAnalysis:
                default:
                    // Standard Path: scope schema (when possible) -> Generate SQL -> Blueprint
                    context.ScopedYaml = null;
                    await context.ReportProgressAsync("Selecting relevant tables for your question...", "working", null);

                    var scopingBrief = BuildScopingBrief(context);

                    // --- Phase 4: Ontology-Aware Schema Scoping ---
                    var conceptDetail = await _conceptResolutionTool.ResolveDetailedAsync(context.Message, context.OntologyConcepts);
                    var resolvedConcepts = conceptDetail.ToConceptList();
                    context.ResolvedConceptLabels = resolvedConcepts.Select(c => c.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct().ToList();

                    if (conceptDetail.OutOfDomain && !resolvedConcepts.Any() && context.Is360Product)
                    {
                        _logger.LogInformation("Concept resolution flagged out_of_domain for session {SessionId}: {Reasoning}",
                            context.SessionId, conceptDetail.Reasoning);
                        return new OrchestrationResult
                        {
                            Success = false,
                            Output = $"I don't have any data relevant to that question. {conceptDetail.Reasoning}",
                            ShouldTerminate = true
                        };
                    }

                    if (resolvedConcepts.Any() && context.Is360Product)
                    {
                        await context.ReportProgressAsync("Resolving business concepts...", "working", null);
                        var conceptIds = resolvedConcepts.Select(c => c.Id).ToList();
                        var traversalResult = await _ontologyTraversalTool.ExecuteAsync(new Dictionary<string, object>
                        {
                            { "concept_ids", conceptIds },
                            { "max_hops", 3 }
                        }, context) as List<OntologyTraversalResult>;

                        if (traversalResult?.Any() == true)
                        {
                            var scopedTableIds = traversalResult
                                .SelectMany(r => r.TableIds)
                                .Distinct()
                                .ToList();

                            // Also include the original resolved concepts' table IDs
                            scopedTableIds.AddRange(resolvedConcepts.SelectMany(c => c.MappedTableIds));
                            scopedTableIds = scopedTableIds.Distinct().ToList();

                            if (scopedTableIds.Any() && context.SemanticViews?.Any() == true)
                            {
                                var originalCount = context.SemanticViews.Count;
                                var originalViews = context.SemanticViews.ToList();

                                context.PrimaryConceptTableIds = resolvedConcepts
                                    .SelectMany(c => c.MappedTableIds ?? new List<string>())
                                    .Distinct()
                                    .ToList();

                                context.SemanticViews = originalViews
                                    .Where(sv => scopedTableIds.Contains(sv.TableId))
                                    .ToList();

                                context.SemanticViews = ExpandWithBridgeTables(
                                    context.SemanticViews, originalViews, maxHops: 3);

                                _logger.LogInformation(
                                    "Ontology scoping narrowed SemanticViews from {OriginalCount} to {ScopedCount} tables (after bridge closure).",
                                    originalCount, context.SemanticViews.Count);
                            }
                        }
                    }

                    //var scopedCtx = await _schemaScopingAgent.ExecuteWithLlmCatalogSelectionAsync(
                    //    scopingBrief,
                    //    context.TenantId,
                    //    context.SemanticViews,
                    //    context.ScopedMetadata);

                    //if (!scopedCtx.IsFeasible)
                    //{
                    //    _logger.LogWarning(
                    //        "SchemaScopingAgent returned infeasible: {Reason}. Proceeding with full schema.",
                    //        scopedCtx.FeasibilityReason);
                    //    await context.ReportProgressAsync(scopedCtx.FeasibilityReason, "info", null);
                    //}
                    //else
                    //{
                    //    var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(
                    //                        context.Connection?.PlatformName?.ToLowerInvariant() ?? "postgres");

                    //    context.ScopedYaml = SchemaScopingAgent.BuildScopedYaml(scopedCtx, dialect);

                    //    _logger.LogInformation(
                    //        "SchemaScopingAgent scoped to {Count} tables via {Strategy}.",
                    //        scopedCtx.SelectedTables.Count,
                    //        scopedCtx.StrategyUsed);
                    //}

                    await context.ReportProgressAsync("Generating SQL query...", "working", null);
                    context.AnswerBasis = null;
                    var generatedSql = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object>
                    {
                        { "user_request", scopingBrief}
                    }, context) as string;

                    return await ExecuteBlueprintCoreAsync(generatedSql, context, "Query Result", "Standard");
            }
        }

        // --- PATH 1: DRILL DOWN (Preserved) ---
        private async Task<OrchestrationResult> ExecuteDrillDownAsync(OrchestrationContext context)
        {
            context.ScopedYaml = null;
            await context.ReportProgressAsync("Breaking the results down further...", "working", null);
            await context.ReportProgressAsync("Generating a more detailed query...", "working", null);

            var drillParams = new Dictionary<string, object>
            {
                { "user_request", context.Message },
                { "original_sql", context.SqlState.LastExecutedSql }
            };

            var info = context.DrilldownInfo;
            if (info != null)
            {
                if (!string.IsNullOrWhiteSpace(info.DrilldownField))
                    drillParams["drilldown_field"] = info.DrilldownField;
                if (!string.IsNullOrWhiteSpace(info.DrilldownValue))
                    drillParams["drilldown_value"] = info.DrilldownValue;
                if (!string.IsNullOrWhiteSpace(info.ChartTitle))
                    drillParams["chart_title"] = info.ChartTitle;
                if (!string.IsNullOrWhiteSpace(info.OriginalSql))
                    drillParams["original_sql"] = info.OriginalSql;
            }

            var sqlGenResult = await _drilldownTool.ExecuteAsync(drillParams, context) as SqlGenerationResult;

            if (sqlGenResult == null || string.IsNullOrWhiteSpace(sqlGenResult.Sql))
            {
                return new OrchestrationResult { Success = false, Output = "I couldn't determine a valid path to drill down." };
            }

            // Execute the generated SQL through the blueprint to get a Chart/Table
            return await ExecuteBlueprintCoreAsync(sqlGenResult.Sql, context, "Drill Down Analysis", "Composition");
        }

        // --- PATH 2: INVESTIGATION (ROOT CAUSE) (Preserved) ---
        private async Task<OrchestrationResult> ExecuteInvestigationAsync(OrchestrationContext context)
        {
            context.ScopedYaml = null;
            await context.ReportProgressAsync("Looking for unusual patterns...", "working", null);

            // 1. Get Current Data (Internal execution to feed the Anomaly Tool)
            var currentSql = context.SqlState.LastExecutedSql;
            if (string.IsNullOrEmpty(currentSql)) return await ExecuteAsync(context); // Fallback to Analysis

            var execResult = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "sql", currentSql } }, context) as RichAgentResult;
            var currentQueryModel = (execResult?.MainOutput as SqlGenerationResult)?.QueryResult;

            // 2. Anomaly Detection
            var anomalies = await _anomalyTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_result", currentQueryModel }
            }, context) as List<AnomalyFinding>;

            // 3. Root Cause Analysis
            if (anomalies != null && anomalies.Any())
            {
                await context.ReportProgressAsync($"Found {anomalies.Count} unusual patterns. Checking what may be driving them...", "info", null);
                await context.ReportProgressAsync("Investigating what may be driving the change...", "working", null);

                var rootCauseResult = await _rootCauseTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "anomaly_finding", anomalies.First() },
                    { "original_sql", currentSql }
                }, context) as SqlGenerationResult;

                if (rootCauseResult != null && !string.IsNullOrWhiteSpace(rootCauseResult.Sql))
                {
                    // Execute the Root Cause SQL. Hint 'Ranking' to visualize the drivers.
                    return await ExecuteBlueprintCoreAsync(rootCauseResult.Sql, context, "Root Cause Analysis", "Ranking");
                }
            }

            // Fallback: Just show the trend if no specific root cause found
            return await ExecuteBlueprintCoreAsync(currentSql, context, "Investigation Result", "Trend");
        }

        public async Task<OrchestrationResult> ExecuteDirectSqlAsync(string title, string sql, OrchestrationContext context)
        {
            context.ScopedYaml = null;
            title = string.IsNullOrWhiteSpace(title) ? "Query Result" : title;
            return await ExecuteBlueprintCoreAsync(sql, context, title);
        }

        // --- CORE BLUEPRINT: EXECUTE -> VISUALIZE -> SUGGEST ---
        // *** UPGRADED with robust healing and correct chart selection flow ***
        /// <summary>
        /// Runs approved SQL exactly as written, once: no quote fixing, no model repair, no relaxed re-run. When it fails the result
        /// is <c>Success = false</c> with the database error text in <c>Output</c> (nothing else is answered in its place).
        /// </summary>
        public async Task<OrchestrationResult> ExecuteVerbatimSqlAsync(string title, string sql, OrchestrationContext context)
        {
            context.ScopedYaml = null;
            title = string.IsNullOrWhiteSpace(title) ? "Query Result" : title;
            return await ExecuteBlueprintCoreAsync(sql, context, title, "Standard", verbatim: true);
        }

        /// <summary>The answer when a masking policy refused the query: the guard's own message, and nothing run in its place.</summary>
        internal static OrchestrationResult PolicyRefusal(string refusal) => new()
        {
            Success = false,
            Output = new RichAgentResult { Summary = refusal },
            ShouldTerminate = true,
        };

        private async Task<OrchestrationResult> ExecuteBlueprintCoreAsync(string sqlToExecute, OrchestrationContext context, string title, string visualHint = "Standard", bool verbatim = false)
        {
            int maxRetries = verbatim ? 0 : 3;
            int attempt = 0;
            QueryModel queryModel = null;
            bool executionSuccess = false;
            var errorHistory = new List<(string Sql, string Error)>();

            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(
                context.Connection?.PlatformName?.ToLowerInvariant() ?? "postgres");
            var repairSchemaContext = BuildRepairSchemaContext(context, dialect);

            while (attempt <= maxRetries)
            {
                attempt++;
                await context.ReportProgressAsync("Executing query...", "working", null);

                var execParams = new Dictionary<string, object> { { "sql", sqlToExecute } };
                if (verbatim) execParams[SqlExecutionTool.ReadOnlyParam] = true; // approved SQL served to others: read-only transaction
                var execResult = await _sqlExecutionTool.ExecuteAsync(execParams, context) as RichAgentResult;
                queryModel = (execResult?.MainOutput as SqlGenerationResult)?.QueryResult;

                if (queryModel != null && queryModel.Success)
                {
                    executionSuccess = true;
                    break; // Success! Exit the loop.
                }

                // --- UPGRADED Repair Logic ---
                string errorMsg = queryModel?.ErrorMessage ?? "An unknown database error occurred.";
                errorHistory.Add((sqlToExecute, errorMsg));

                // a masking policy the source can't enforce refused the query (MariaDB, ClickHouse): that is the answer, in
                // the same words Explorer shows (policy, column, reason). No repair or rephrasing is tried around the policy.
                if (ValuePulse.Backend.Repository.Helper.MaskingPolicyGuard.IsRefusal(errorMsg))
                    return PolicyRefusal(errorMsg);

                if (verbatim) break;

                // deterministic first: a column written as 'Some Column' is text, not a column; quote it and retry
                // before spending a model call on the repair
                if (attempt <= maxRetries)
                {
                    var quoteFixed = ValuePulse.Backend.DialectRules.QuotedColumnFixer.Fix(sqlToExecute, KnownColumns(context), dialect);
                    if (!string.Equals(quoteFixed, sqlToExecute, StringComparison.Ordinal))
                    {
                        _logger.LogInformation("SQL failed ({Error}); retrying with single-quoted column names fixed", errorMsg);
                        sqlToExecute = quoteFixed;
                        continue;
                    }
                }

                if (attempt <= maxRetries)
                {
                    await context.ReportProgressAsync("Refining the query for better results...", "working", null);

                    string repairPrompt = $@"The previous SQL query failed on {context.Connection?.PlatformName ?? "unknown"}.
                        FAILED SQL: {sqlToExecute}
                        ERROR: {errorMsg}
                        ORIGINAL REQUEST: {context.Message}

                        AVAILABLE SCHEMA:
                        {repairSchemaContext}

                        INSTRUCTIONS: Analyze the error using the schema above and return ONLY the corrected SQL query.{RepairHint(errorMsg)}";

                    var repairedSql = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object> { { "user_request", repairPrompt } }, context) as string;
                    if (!string.IsNullOrWhiteSpace(repairedSql))
                    {
                        sqlToExecute = repairedSql; // Use the fixed SQL for the next attempt
                    }
                    else
                    {
                        // If the LLM can't fix it, stop trying.
                        break;
                    }
                }
            }

            if (!executionSuccess && verbatim)
                return new OrchestrationResult { Success = false, Output = errorHistory.LastOrDefault().Error ?? "The query failed.", ShouldTerminate = true };

            if (!executionSuccess)
            {
                // All retries failed: instead of surfacing failed SQL/errors, ask the user to
                // rephrase and offer clickable, schema-grounded alternative questions.
                await context.ReportProgressAsync("I couldn't quite build that query — preparing some suggestions...", "info", null);

                var errorsDigest = string.Join(" | ", errorHistory.Select(e => e.Error));
                var clarification = await _clarificationTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "user_request", context.Message },
                    { "errors", errorsDigest },
                    { "schema_context", repairSchemaContext }
                }, context) as RichAgentResult;

                return new OrchestrationResult
                {
                    Success = false,
                    Output = clarification ?? new RichAgentResult
                    {
                        Summary = "I had a little trouble with that one. Could you rephrase it or be a bit more specific?"
                    },
                    ShouldTerminate = true
                };
            }

            // 1b. An empty answer is rarely what was asked: when a cut-off the question didn't state ("load factor under
            // 60%") filtered everything out, answer with the closest results instead and say so.
            string? emptyNote = null;
            if (!verbatim && queryModel.Output?.Rows?.Data is { Count: 0 })
            {
                var relaxed = await RelaxEmptyAsync(context, sqlToExecute, context.Message);
                if (relaxed != null)
                {
                    (sqlToExecute, queryModel) = relaxed.Value;
                    emptyNote = EmptyNote;
                }
            }

            // 2. UPGRADED Visualization & Intelligence Flow
            context.NoteResult(queryModel.Output?.Columns?.Data?.Select(c => c.Name).ToList(), queryModel.Output?.Rows?.Data);
            await FillCoverageAsync(context, queryModel);

            // A. Suggestions (Preserved from original agent)
            await context.ReportProgressAsync("Analyzing results...", "working", null);
            string sampleDataJson = "[]";
            if (queryModel.Output?.Rows?.Data != null)
            {
                var all = queryModel.Output.Rows.Data;
                // a long result: its head and tail, plus totals over every row, so the summary describes all of it
                var sample = all.Count > 40 ? all.Take(30).Concat(all.Skip(all.Count - 10)).ToList() : all;
                sampleDataJson = System.Text.Json.JsonSerializer.Serialize(sample);
                // a long or cut result: its figures come from the warehouse, over every row (not from the rows here)
                // key figures for every ranking/breakdown (tiles above the answer); the summary uses them too when the
                // result is long or cut
                if (context.AnswerBasis != null && all.Count > 1)
                {
                    // always: the text quotes the same warehouse figures the tiles show (a model adding up 20 rows
                    // wrote 68 where the tile, over the same result, said 66)
                    context.AnswerBasis.ResultStats = await WarehouseStatsAsync(context, queryModel);
                }
            }

            var suggestionResult = await _suggestionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_request", emptyNote == null ? context.Message : $"{context.Message}\n\n(Note for the summary: {emptyNote} Say this first, then describe the closest results.)" },
                { "sample_data", sampleDataJson }
            }, context) as StructuredSuggestionResult;

            // the tiles agree with the text: the measure it quotes, and no tile it contradicts
            if (context.AnswerBasis?.FigureCandidates.Count > 0 && !string.IsNullOrWhiteSpace(suggestionResult?.Summary))
            {
                var before = context.AnswerBasis.Figures;
                context.AnswerBasis.Figures = AnswerFiguresCheck.Reconcile(context.AnswerBasis.FigureCandidates, suggestionResult!.Summary);
                if (!ReferenceEquals(before, context.AnswerBasis.Figures) || before?.Total == null || before?.Max == null)
                    _logger.LogInformation("Answer tiles matched to the text: {Measure} (total {Total}, highest {Max})",
                        context.AnswerBasis.Figures?.Measure, context.AnswerBasis.Figures?.Total, context.AnswerBasis.Figures?.Max);
            }

            // only tiles that say something, at most four
            if (context.AnswerBasis?.Figures != null) context.AnswerBasis.Figures = AnswerFiguresCheck.Trim(context.AnswerBasis.Figures);

            var finalPayload = await VisualizeAsync(queryModel, context, context.Message, title);
            finalPayload.ComplexSuggestions = suggestionResult?.SuggestionComponents ?? new List<FormatCompoundBaseDto>();

            CaptureTurnSummary(context, queryModel, finalPayload, visualHint);

            return new OrchestrationResult
            {
                Success = true,
                Output = new RichAgentResult
                {
                    Summary = suggestionResult?.Summary ?? "Here are the results.",
                    MainOutput = finalPayload,
                    ComplexSuggestions = finalPayload.ComplexSuggestions
                },
                ShouldTerminate = true
            };
        }

        /// <summary>Last 30 days against the 30 before for a one-figure answer; null when there is nothing safe to compare.</summary>
        private async Task<Dashboard.KpiComparison> CompareAnswerAsync(QueryModel query, OrchestrationContext context)
        {
            try
            {
                if (query.Output?.Rows?.Data?.Count != 1 || query.Output?.Columns?.Data?.Count != 1) return null;
                var metric = Dashboard.KpiComparisonSql.AnswerMetric(query.ExecutedSql, context);
                var sql = metric == null ? null : Dashboard.KpiComparisonSql.Build(metric, context);                if (sql == null) return null;
                const string name = "__kpi_compare_answer";
                var payloads = new List<SqlGenerationPayload> { new() { SuggestionTitle = name, Sql = sql, SqlTemplate = sql } };
                var results = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "queries", payloads } }, context) as List<ExecutedQueryContext>;
                return Dashboard.KpiComparisonSql.Read(results?.FirstOrDefault(r => r.QueryResult?.Title == name), query.Title ?? query.Output.Columns.Data[0].Name);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Answer comparison failed; the figure is shown without it.");
                return null;
            }
        }

        /// <summary>
        /// The visual for a query result: deterministic chart choice, axis mapping, the chart or map, and the table and
        /// SQL, as one payload the response mapper turns into tabs. Used by single answers and research steps alike.
        /// </summary>
        public async Task<DataVisualizationPayload> VisualizeAsync(QueryModel queryModel, OrchestrationContext context, string question, string title)
        {
            // B. Deterministic Chart Selection
            var chartSelectionInput = new List<QueryModel> { queryModel };
            var resultsWithCharts = await _chartSelectionTool.ExecuteAsync(new Dictionary<string, object> { { "query_results", chartSelectionInput } }, context) as List<QueryModel>;
            var queryModelWithChart = resultsWithCharts?.FirstOrDefault() ?? queryModel;

            bool isChartable = !string.Equals(queryModelWithChart.RecommendedChartType, "table", StringComparison.OrdinalIgnoreCase);

            // C. Visual Intelligence (uses RecommendedChartType as a constraint)
            var vizContext = await _visualIntelligenceTool.AnalyzeAndMapDataForSqlExecutionAsync(queryModelWithChart, question);
            // the chart plots the measure the headline and tiles are about (the disruptions sum, not flight_count)
            if (vizContext?.Directive != null && context.AnswerBasis?.Figures != null
                && AnswerFiguresCheck.AlignChart(vizContext.Directive, context.AnswerBasis.Figures, queryModel.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new List<string>()))
                _logger.LogInformation("Answer chart aligned to the tiles' measure: {Measure}", context.AnswerBasis.Figures.Measure);

            // a single headline figure also gets the dashboard KPI card's recent movement, where it can be computed safely
            if (vizContext != null) vizContext.Comparison = await CompareAnswerAsync(queryModel, context);

            // D. Visualization
            await context.ReportProgressAsync("Building visualizations...", "working", null);
            var vizComponents = await _visualizationTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_results", vizContext }
            }, context) as List<ChartComponent>;

            var exceutedContexts = new List<ExecutedQueryContext>();
            exceutedContexts.Add(vizContext);
            // E. Hydrate Views (NEW STEP)
            var hydratedComponents = await _viewHydrationTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_contexts", exceutedContexts },
            }, context) as List<ChartComponent>;

            // Prefer VisualizationTool ECharts Option for map / kpi / gauge; ViewHydration yields declarative View + null Option.
            var vizList = vizComponents ?? new List<ChartComponent>();
            for (int i = 0; i < (hydratedComponents?.Count ?? 0); i++)
            {
                if (i >= vizList.Count) break;
                var t = vizList[i]?.Type;
                if (string.IsNullOrEmpty(t)) continue;
                if ( string.Equals(t, "kpi", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t, "gauge", StringComparison.OrdinalIgnoreCase))
                {
                    hydratedComponents[i] = vizList[i];
                }
            }

            // F. AI Icon Selection for KPIs
            hydratedComponents = await _iconSelectionTool.AssignIconsAsync(hydratedComponents);

            var finalComponent = hydratedComponents?.FirstOrDefault();

            // 3. Construct Final Payload
            var finalPayload = new DataVisualizationPayload
            {
                Title = queryModel.Title ?? title,
                ChartOptions = finalComponent,
                View = finalComponent?.View,
                VisualizationType = finalComponent?.Type,
                IsChartable = isChartable,
                TableData = new TableDataPayload
                {
                    Columns = queryModel.Output.Columns.Data.Select(c => c.Name).ToList(),
                    Rows = queryModel.Output.Rows.Data
                },
                ExecutedSql = queryModel.ExecutedSql,
                ExecutionTimeMs = queryModel.ExecutionTimeMs,
                ComplexSuggestions = new List<FormatCompoundBaseDto>(),
                Widget = WidgetOf(queryModel, vizContext, finalComponent?.Type, isChartable, title),
            };
            return finalPayload;

        }

        /// <summary>A known database error with a known fix, said plainly to the repair step.</summary>
        /// <summary>Column names of every table in the chat's scope (semantic views and graph metadata).</summary>
        internal static List<string> KnownColumns(OrchestrationContext context)
        {
            var names = new List<string>();
            foreach (var v in context.SemanticViews ?? new())
                names.AddRange(global::SemanticModelMapper.ColumnNamesOf(v, context.ScopedMetadata));
            foreach (var m in context.ScopedMetadata ?? new())
                if (m.ColumnVertices != null) names.AddRange(m.ColumnVertices.Select(c => c.Name));
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string RepairHint(string? error)
        {
            var e = error ?? "";
            if (e.Contains("ORA-22848") || (e.Contains("ORA-00932") && e.Contains("CLOB", StringComparison.OrdinalIgnoreCase)))
                return "\n                        HINT: a CLOB column was compared, joined, grouped or sorted. Wrap EVERY use of a CLOB column (type CLOB in the schema) in `=`, IN, JOIN ON, GROUP BY, ORDER BY, DISTINCT or UNION as DBMS_LOB.SUBSTR(col, 4000, 1), on both sides of a join.";
            if (e.Contains("Conversion failed when converting", StringComparison.OrdinalIgnoreCase))
                return "\n                        HINT: a text column holds values that don't convert. Use TRY_CONVERT / TRY_CAST and filter out NULL results.";
            return "";
        }

        public const string EmptyNote = "Nothing met the cut-off in the original query, so this shows the closest results, ranked.";

        /// <summary>
        /// A query that ran but returned no rows, rewritten once as a ranking without the cut-offs the question didn't
        /// state. Returns the new SQL and result when it has rows; otherwise null and the context is left as it was.
        /// </summary>
        public async Task<(string Sql, QueryModel Result)?> RelaxEmptyAsync(OrchestrationContext context, string sql, string request)
        {
            var basis = context.AnswerBasis;
            try
            {
                await context.ReportProgressAsync("No rows matched; looking for the closest results instead...", "working", null);
                var prompt = $@"{request}

The SQL below ran without error but returned NO rows:
{sql}

A cut-off made the answer empty. Rewrite it to answer the same question as a ranking: keep the same grouping, measures, joins and definitions, but remove thresholds on measures that the question did not give as an exact number (for example HAVING AVG(load_factor) < 0.6, a rate below a constant, or a minimum volume the data doesn't reach). Keep filters that define the population (not cancelled, operated flights, date range). Order by the main measure in the direction the question points to (lowest first for half-empty, worst, underperforming, slowest; highest first otherwise) and return at most 20 rows.";
                var relaxed = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object> { { "user_request", prompt } }, context) as string;
                if (string.IsNullOrWhiteSpace(relaxed) || relaxed.Trim() == sql.Trim()) { context.AnswerBasis = basis; return null; }
                var exec = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "sql", relaxed } }, context) as RichAgentResult;
                var result = (exec?.MainOutput as SqlGenerationResult)?.QueryResult;
                if (result?.Success != true || result.Output?.Rows?.Data is not { Count: > 0 }) { context.AnswerBasis = basis; return null; }
                context.AnswerBasis ??= basis;
                if (context.AnswerBasis != null && !context.AnswerBasis.Assumptions.Contains(EmptyNote)) context.AnswerBasis.Assumptions.Insert(0, EmptyNote);
                return (relaxed, result);
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Relaxing an empty result failed.");
                context.AnswerBasis = basis;
                return null;
            }
        }

        /// <summary>The answer's visual as a PulseBI widget: the same SQL, chart type and axes, so a dashboard can re-run it.</summary>
        public static AnswerWidgetDto? WidgetOf(QueryModel q, ExecutedQueryContext? viz, string? visualType, bool chartable, string? title)
        {
            var sql = q?.ExecutedSql;
            if (string.IsNullOrWhiteSpace(sql)) return null;
            var d = viz?.Directive;
            var type = (chartable ? visualType ?? d?.ChartType ?? q!.RecommendedChartType : "table") ?? "table";
            if (string.Equals(type, "empty", StringComparison.OrdinalIgnoreCase)) type = "table";
            return new AnswerWidgetDto
            {
                Title = !string.IsNullOrWhiteSpace(d?.WidgetTitle) ? d!.WidgetTitle : q!.Title ?? title,
                Description = d?.HeadlineInsight,
                Sql = sql!,
                ChartType = type.ToLowerInvariant(),
                X = d?.AxisMapping?.XAxisColumn,
                Y = d?.AxisMapping?.YAxisColumns?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? new(),
                Series = d?.AxisMapping?.SeriesColumn,
                Size = d?.AxisMapping?.SizeColumn,
                Columns = q!.Output?.Columns?.Data?.Select(c => c.Name).ToList() ?? new(),
                Measures = viz?.Metrics?.Select(m => m.SqlAlias ?? m.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList() ?? new(),
                Dimensions = viz?.Dimensions?.Select(m => m.SqlAlias ?? m.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList() ?? new(),
            };
        }

        private static readonly System.Text.RegularExpressions.Regex SkipStat =
            new(@"(^|_)(id|code|key|year|month|day|lat|latitude|lon|lng|longitude|rank)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>The answer's SQL without its trailing ORDER BY / LIMIT / OFFSET, so it can be wrapped and run in full.</summary>
        public static string Unlimited(string sql)
        {
            var s = (sql ?? "").Trim().TrimEnd(';').Trim();
            // only the page cap is removed: a query's own limit ("LIMIT 1" for "the highest") is part of the answer, and
            // the figures describe that answer, not every row it ranked
            var own = ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient.OuterRowLimit(s);
            if (own.HasLimit && own.Limit < PageCap) return s;
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+LIMIT\s+\d+(\s+OFFSET\s+\d+)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+OFFSET\s+\d+\s*(ROWS)?\s*(FETCH\s+(NEXT|FIRST)\s+\d+\s+ROWS\s+ONLY)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+FETCH\s+(NEXT|FIRST)\s+\d+\s+ROWS\s+ONLY\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // a trailing ORDER BY (outside any parentheses) is not allowed inside a CTE in every dialect
            var m = System.Text.RegularExpressions.Regex.Match(s, @"\s+ORDER\s+BY\s+[^()]*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) s = s[..m.Index];
            return s;
        }

        /// <summary>The most rows a page of results returns (the repositories cap pagination at this).</summary>
        public const int PageCap = 1000;

        /// <summary>
        /// The figures a summary needs, computed in the warehouse over the FULL answer (no row limit): how many rows,
        /// and for the main measures their total, average, min, max and the top-5 share. The summary never works from
        /// a truncated or sampled result.
        /// </summary>
        public async Task<string?> WarehouseStatsAsync(OrchestrationContext context, QueryModel q)
        {
            var cols = q.Output?.Columns?.Data;
            var rows = q.Output?.Rows?.Data;
            var sql = q.ExecutedSql ?? context.SqlState?.LastExecutedSql;
            if (cols == null || rows == null || rows.Count == 0 || string.IsNullOrWhiteSpace(sql)) return null;

            static bool Num(object? v) => v != null && double.TryParse(v.ToString()!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
            var measures = cols.Select((c, i) => (c.Name, i))
                .Where(c => !string.IsNullOrWhiteSpace(c.Name) && !SkipStat.IsMatch(c.Name) && rows.Take(50).All(r => c.i < r.Count && (r[c.i] == null || Num(r[c.i]))))
                .Select(c => c.Name).ToList();
            // the measure the result is ranked by (what the text will talk about), then the answer's own metric
            // ("Flight disruptions" -> disrupted_flights, word stems), then the rest
            measures = AnswerFiguresCheck.OrderMeasures(measures, context.AnswerBasis?.Metric, sql).Take(3).ToList();

            var platform = (context.Connection?.PlatformName ?? "").ToLowerInvariant();
            string Q(string n) => platform.Contains("databricks") || platform.Contains("bigquery") || platform.Contains("mysql") || platform.Contains("mariadb") || platform.Contains("clickhouse") || platform.Contains("spark")
                ? $"`{n.Replace("`", "")}`" : $"\"{n.Replace("\"", "")}\"";
            var first = measures.FirstOrDefault();
            var select = new List<string> { "COUNT(*) AS vp_rows" };
            foreach (var mName in measures)
                select.AddRange(new[] { $"SUM({Q(mName)}) AS {Q(mName + "__total")}", $"AVG({Q(mName)}) AS {Q(mName + "__average")}", $"MIN({Q(mName)}) AS {Q(mName + "__min")}", $"MAX({Q(mName)}) AS {Q(mName + "__max")}" });
            if (first != null) select.Add($"SUM(CASE WHEN vp_rank <= 5 THEN {Q(first)} ELSE 0 END) AS {Q(first + "__top5")}");
            var statsSql = $"WITH vp_answer AS ({Unlimited(sql)}), vp_ranked AS (SELECT a.*, " +
                           (first != null ? $"ROW_NUMBER() OVER (ORDER BY {Q(first)} DESC)" : "1") +
                           $" AS vp_rank FROM vp_answer a) SELECT {string.Join(", ", select)} FROM vp_ranked";

            var answerSql = context.SqlState?.LastExecutedSql;
            try
            {
                var exec = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "sql", statsSql } }, context) as RichAgentResult;
                var model = (exec?.MainOutput as SqlGenerationResult)?.QueryResult;
                if (model?.Success != true)
                {
                    _logger.LogInformation("Warehouse figures query failed: {Error}", model?.ErrorMessage);
                    return null;
                }
                var names = model.Output!.Columns!.Data!.Select(c => c.Name).ToList();
                var values = model.Output.Rows!.Data!.FirstOrDefault();
                if (values == null) return null;
                double? V(string n) { var i = names.FindIndex(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)); return i >= 0 && Num(values[i]) ? double.Parse(values[i]!.ToString()!.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture) : null; }
                string F(double? d) => d == null ? "?" : d.Value.ToString(Math.Abs(d.Value) >= 100 ? "#,##0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);
                var count = V("vp_rows");
                if (context.AnswerBasis != null && count != null && context.AnswerBasis.Truncated)
                    context.AnswerBasis.Total ??= (long)count.Value;
                if (context.AnswerBasis != null) context.AnswerBasis.FigureCandidates = new List<AnswerFigures>();
                // a ranking by the SUM of two result columns ("cancelled + delayed arrivals"): the text talks about that
                // sum (90 disruptions, Sep 2 highest with 16), which no column holds, so it gets its own candidate below
                var sumCols = AnswerFiguresCheck.RankedBySum(sql);
                if (sumCols != null && !sumCols.All(c => cols.Any(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase)))) sumCols = null;
                var metricHead = AnswerFiguresCheck.MetricHead(context.AnswerBasis?.Metric);
                var compositeName = sumCols == null ? null
                    : metricHead.Length > 0 ? metricHead
                    : string.Join(" + ", sumCols.Select(c => c.Replace('_', ' ')));
                // only the measure the metric is about says what the metric counts (a "delayed arrival count" tile must
                // never read "cancelled plus delayed arrivals")
                var definitionOwner = AnswerFiguresCheck.DefinitionOwner(measures, context.AnswerBasis?.Metric, compositeName);
                // the query's own row limit was reached ("top 20"): its sums describe those rows only, so no total tile
                var own = ValuePulse.Backend.Connectors.SqLGlot.SqlGlotClient.OuterRowLimit(sql);
                long? topN = own.HasLimit && own.Limit is long lim && lim < PageCap && rows.Count >= lim ? lim : null;
                // rows of a finer grain than the entity named ("flight date" while each row is a date AND a route)
                var labelColsAll = cols.Select((c, i) => i).Where(i => rows.Take(20).All(r => i < r.Count && r[i] != null && !Num(r[i]))).ToList();
                string? rowsLabel = null;
                if (labelColsAll.Count >= 2 && context.AnswerBasis != null)
                {
                    var entityStems = AnswerFiguresCheck.Stems(context.AnswerBasis.Entity ?? "");
                    var uncovered = labelColsAll.Where(i => !AnswerFiguresCheck.Stems((cols[i].Name ?? "").Replace('_', ' ')).Any(entityStems.Contains)).ToList();
                    if (uncovered.Count > 0)
                        rowsLabel = string.Join(" and ", labelColsAll.Take(3).Select(i => (cols[i].Name ?? "").Replace('_', ' ').Trim()));
                }
                else if (labelColsAll.Count == 1 && context.AnswerBasis != null
                         && AnswerFiguresCheck.GroupingEntity(context.AnswerBasis.Entity, cols[labelColsAll[0]].Name) is { } grouping)
                {
                    // the result is grouped by something else than the entity the basis names (a follow-up "and Denver?"
                    // grouped by route while the basis still said "flight date"): the tiles and coverage say what the rows are
                    context.AnswerBasis.Entity = grouping;
                    context.AnswerBasis.Total = null;
                    context.AnswerBasis.AppearsWhen = null;
                }
                foreach (var measure in context.AnswerBasis != null ? measures : new List<string>())
                {
                    var first0 = first;
                    first = measure;
                    // the measure's own name and format, and which rows hold its highest and lowest value
                    var fi = cols.FindIndex(c => c.Name == first);
                    var labelCols = cols.Select((c, i) => i).Where(i => i != fi && rows.Take(20).All(r => i < r.Count && r[i] != null && !Num(r[i]))).Take(2).ToList();
                    string? LabelAt(double? target)
                    {
                        if (target == null || labelCols.Count == 0) return null;
                        var row = rows.FirstOrDefault(r => fi < r.Count && Num(r[fi]) && Math.Abs(double.Parse(r[fi]!.ToString()!.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture) - target.Value) < 1e-9);
                        if (row == null) return null;
                        var parts = labelCols.Select(i => row[i]?.ToString()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                        // an origin and a destination read "SEA → JFK"; a code and its name read "LaGuardia (LGA)"
                        var pair = labelCols.Count == 2 && System.Text.RegularExpressions.Regex.IsMatch(cols[labelCols[0]].Name ?? "", "origin|from|departure|source|src", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                                   && System.Text.RegularExpressions.Regex.IsMatch(cols[labelCols[1]].Name ?? "", "dest|to|arrival|target|dst", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        return parts.Count == 2 && !pair ? $"{parts[1]} ({parts[0]})" : string.Join(" → ", parts);
                    }
                    var name = System.Text.RegularExpressions.Regex.Replace(first.Replace('_', ' '), "^(total|sum of|count of)\\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                    var isRate = System.Text.RegularExpressions.Regex.IsMatch(first.Replace('_', ' '), @"\b(rate|share|ratio|pct|percent|percentage|factor)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    var isMoney = System.Text.RegularExpressions.Regex.IsMatch(first.Replace('_', ' '), @"\b(revenue|sales|cost|price|fare|spend|profit|income|amount)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    var max = V(first + "__max");
                    var metricStems = AnswerFiguresCheck.Stems(context.AnswerBasis!.Metric ?? "");
                    var isMetric = metricStems.Count > 0 && AnswerFiguresCheck.Stems(first.Replace('_', ' ')).Any(metricStems.Contains);
                    var figures = new AnswerFigures
                    {
                        // the tile says what it counts when the metric defines it ("cancelled + diverted flights")
                        Definition = isMetric && string.Equals(first, definitionOwner, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(context.AnswerBasis.Measure) ? context.AnswerBasis.Measure : null,
                        Measure = name.Length == 0 ? first : char.ToUpperInvariant(name[0]) + name[1..],
                        Format = isRate ? (max is <= 1.0001 ? "percent" : "percent100") : isMoney ? "currency" : "number",
                        Rows = (long)(count ?? rows.Count),
                        // a rate does not add up: no total, no share
                        Total = isRate ? null : V(first + "__total"),
                        Average = V(first + "__average"),
                        Min = V(first + "__min"),
                        Max = max,
                        MinLabel = context.AnswerBasis.Truncated ? null : LabelAt(V(first + "__min")),
                        MaxLabel = LabelAt(max),
                        // the top-5 share is computed for the ranking measure only
                        Top5Share = isRate || (count ?? 0) <= 5 || first != first0 ? null : V(first + "__top5") / V(first + "__total"),
                    };
                    figures.Columns = new List<string> { first };
                    context.AnswerBasis.FigureCandidates.Add(figures);
                    first = first0;
                }
                string? compositeStats = null;
                if (context.AnswerBasis != null && sumCols != null && compositeName != null && !context.AnswerBasis.Truncated)
                {
                    var idx = sumCols.Select(c => cols.FindIndex(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase))).ToList();
                    var lc = labelColsAll.Take(2).ToList();
                    var perRow = rows.Where(r => idx.All(i => i < r.Count && Num(r[i])))
                        .Select(r => (Label: lc.Count == 0 ? null : string.Join(" → ", lc.Select(i => r[i]?.ToString()).Where(x => !string.IsNullOrWhiteSpace(x))),
                                      Value: idx.Sum(i => double.Parse(r[i]!.ToString()!.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture))))
                        .ToList();
                    if (perRow.Count == rows.Count && AnswerFiguresCheck.Composite(char.ToUpperInvariant(compositeName[0]) + compositeName[1..], context.AnswerBasis.Measure, perRow) is { } comp)
                    {
                        // first: ties with a single column go to the measure the answer ranks by
                        comp.Columns = sumCols.ToList();
                        context.AnswerBasis.FigureCandidates.Insert(0, comp);
                        compositeStats = $"{compositeName} ({string.Join(" + ", sumCols)} per row): total {F(comp.Total)}, average {F(comp.Average)}, min {F(comp.Min)} ({comp.MinLabel}), max {F(comp.Max)} ({comp.MaxLabel})";
                    }
                }
                if (context.AnswerBasis != null)
                    foreach (var c in context.AnswerBasis.FigureCandidates)
                    {
                        c.RowsLabel = rowsLabel;
                        if (topN == null) continue;
                        // "Total flight count 51" over the top 20 rows reads as every flight: only highest and average stay
                        c.TopN = topN;
                        c.Total = null; c.Top5Share = null; c.Min = null; c.MinLabel = null;
                    }
                if (context.AnswerBasis != null) context.AnswerBasis.Figures = context.AnswerBasis.FigureCandidates.FirstOrDefault();
                var parts = measures.Select(mName =>
                {
                    var total = V(mName + "__total");
                    var text = $"{mName}: total {F(total)}, average {F(V(mName + "__average"))}, min {F(V(mName + "__min"))}, max {F(V(mName + "__max"))}";
                    var top5 = mName == first ? V(mName + "__top5") : null;
                    if (top5 != null && total is > 0) text += $", top 5 rows hold {F(top5)} ({F(top5 / total * 100)}%)";
                    return text;
                });
                var tiles = context.AnswerBasis?.Figures is { } tf ? $" The key-figure tiles above the answer show {tf.Measure.ToLowerInvariant()}{(tf.Definition != null ? $" ({tf.Definition})" : "")}: when you give a total or the highest row, use that measure's figures here and name the measure (e.g. 'cancelled flights' vs 'disruptions')." : "";
                if (compositeStats != null) parts = new[] { compositeStats }.Concat(parts);
                var scope = topN != null ? $" The query keeps only its top {topN} rows: these totals describe those {topN} rows, not everything; say \"in the top {topN}\" when you quote a total." : "";
                var stats = $"Computed in the warehouse over the FULL result ({F(count)} rows, no row limit): " + string.Join("; ", parts) + ". Use these figures for totals, averages and shares; never add rows up yourself." + scope + tiles;
                _logger.LogInformation("Answer figures from the warehouse: {Stats}", stats);
                return stats;
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Warehouse figures for the summary could not be computed.");
                return null;
            }
            finally
            {
                if (context.SqlState != null) context.SqlState.LastExecutedSql = answerSql;
            }
        }

        private static readonly System.Text.RegularExpressions.Regex Unsafe =
            new(@"\b(insert|update|delete|merge|drop|alter|create|truncate|grant|revoke|call|exec|copy|put)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Coverage of the answer: rows shown, and how many of the row entity exist (one read-only COUNT the SQL step
        /// proposed). "9 of 30 airports" tells a reader what is missing from a map or ranking.
        /// </summary>
        private async Task FillCoverageAsync(OrchestrationContext context, QueryModel queryModel)
        {
            var basis = context.AnswerBasis;
            if (basis == null) return;
            var rows = queryModel.Output?.Rows?.Data?.Count ?? 0;
            basis.Shown = rows;
            basis.Truncated = rows >= 1000;
            // a KPI answer (one row, one numeric cell): its number lets the source popover say how many rows a COUNT(*) counted
            basis.SingleValue = null;
            if (rows == 1 && queryModel.Output?.Rows?.Data?[0] is { Count: 1 } only && only[0] != null
                && double.TryParse(only[0]!.ToString()!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var single))
                basis.SingleValue = single;
            // a row limit that cut nothing is noise, and "top 10 shown" is false when all 305 came back: keep only
            // assumptions that describe what actually ran
            if (!basis.Truncated)
                basis.Assumptions = basis.Assumptions
                    .Where(a => !System.Text.RegularExpressions.Regex.IsMatch(a ?? "", @"\b(limit(ed)?|capped|\d{3,}\s+rows)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    .Where(a =>
                    {
                        var top = System.Text.RegularExpressions.Regex.Match(a ?? "", @"\btop\s+(\d+)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        return !top.Success || int.Parse(top.Groups[1].Value) >= rows;
                    })
                    .ToList();
            var sql = basis.CoverageSql?.Trim().TrimEnd(';');
            if (string.IsNullOrWhiteSpace(basis.Entity) || string.IsNullOrWhiteSpace(sql) || sql.Contains(';') || Unsafe.IsMatch(sql)
                || !(sql.StartsWith("select", StringComparison.OrdinalIgnoreCase) || sql.StartsWith("with", StringComparison.OrdinalIgnoreCase)))
                return;
            // the execution tool records the last executed SQL; the answer's SQL must stay the one follow-ups build on
            var answerSql = context.SqlState?.LastExecutedSql;
            try
            {
                var exec = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "sql", sql } }, context) as RichAgentResult;
                var model = (exec?.MainOutput as SqlGenerationResult)?.QueryResult;
                var cell = model?.Success == true ? model.Output?.Rows?.Data?.FirstOrDefault()?.FirstOrDefault() : null;
                if (cell != null && long.TryParse(cell.ToString()?.Replace(",", "").Split('.')[0], out var total) && total >= rows)
                    basis.Total = total;
            }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "Coverage query failed; the answer is shown without coverage.");
            }
            finally
            {
                if (context.SqlState != null) context.SqlState.LastExecutedSql = answerSql;
            }
        }

        private string BuildRepairSchemaContext(OrchestrationContext context, string dialect)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(context.ScopedYaml))
                    return context.ScopedYaml;

                var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
                if (context.SemanticViews != null)
                {
                    foreach (var view in context.SemanticViews)
                    {
                        var physicalTable = context.ScopedMetadata?.FirstOrDefault(m => global::SemanticModelMapper.IsTable(m, view.TableId));

                        viewsWithProfiles.Add(new SemanticViewWithProfilesDto
                        {
                            View = view,
                            Profiles = physicalTable?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList()
                                       ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                        });
                    }
                }
                return SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialect, context.ScopedMetadata);
            }
            catch
            {
                return "Schema context unavailable.";
            }
        }


        private static void CaptureTurnSummary(OrchestrationContext context, QueryModel queryModel, DataVisualizationPayload payload, string visualHint)
        {
            try
            {
                var summary = new TurnSummary
                {
                    Intent = context.IntentInfo?.Intent.ToString() ?? visualHint,
                    UserMessage = context.Message,
                    ExecutedSql = payload.ExecutedSql,
                    ChartType = payload.VisualizationType,
                    VisualizationTitle = payload.Title,
                    RowCount = payload.TableData?.Rows?.Count ?? 0,
                    PrimaryColumns = payload.TableData?.Columns?.Take(8).ToList() ?? new List<string>()
                };

                context.TurnSummaries ??= new List<TurnSummary>();
                context.TurnSummaries.Add(summary);
            }
            catch
            {
                // Turn summary is best-effort; never fail a successful query over it
            }
        }

        private static string BuildScopingBrief(OrchestrationContext context)
        {
            var compactHistory = FormatTurnSummaries(context.TurnSummaries);
            var currentQuestion = context.Message;

            if (string.IsNullOrWhiteSpace(compactHistory))
                return currentQuestion;

            return $"[Recent turns — for context only, do not generate SQL from this]\n{compactHistory}\n\n[Current question]\n{currentQuestion}";
        }

        private static string FormatTurnSummaries(List<TurnSummary> summaries)
        {
            if (summaries == null || summaries.Count == 0) return string.Empty;

            var recent = summaries.Count > 6 ? summaries.Skip(summaries.Count - 6).ToList() : summaries;
            var lines = recent
                .Select(s => s.ToCompactBrief())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            return lines.Count > 0 ? string.Join("\n", lines) : string.Empty;
        }

        private static List<SemanticViewVertex> ExpandWithBridgeTables(
            List<SemanticViewVertex> scopedViews,
            List<SemanticViewVertex> allViews,
            int maxHops)
        {
            if (scopedViews == null || !scopedViews.Any() || allViews == null || !allViews.Any())
                return scopedViews;

            var viewsByTableId = allViews
                .Where(v => v?.TableId != null)
                .GroupBy(v => v.TableId)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var inScope = scopedViews.Select(v => v.TableId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var frontier = new Queue<string>(inScope);

            for (int hop = 0; hop < maxHops && frontier.Count > 0; hop++)
            {
                var frontierSize = frontier.Count;
                for (int i = 0; i < frontierSize; i++)
                {
                    var currentId = frontier.Dequeue();
                    if (!viewsByTableId.TryGetValue(currentId, out var view)) continue;
                    if (view.Relationships == null) continue;

                    foreach (var rel in view.Relationships)
                    {
                        if (string.IsNullOrWhiteSpace(rel?.TargetTableId)) continue;
                        if (inScope.Contains(rel.TargetTableId)) continue;
                        if (!viewsByTableId.ContainsKey(rel.TargetTableId)) continue;

                        inScope.Add(rel.TargetTableId);
                        frontier.Enqueue(rel.TargetTableId);
                    }
                }
            }

            if (inScope.Count == scopedViews.Count)
                return scopedViews;

            return allViews.Where(v => inScope.Contains(v.TableId)).ToList();
        }


    }
}