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
        private async Task<OrchestrationResult> ExecuteBlueprintCoreAsync(string sqlToExecute, OrchestrationContext context, string title, string visualHint = "Standard")
        {
            int maxRetries = 3;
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

                var execResult = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object> { { "sql", sqlToExecute } }, context) as RichAgentResult;
                queryModel = (execResult?.MainOutput as SqlGenerationResult)?.QueryResult;

                if (queryModel != null && queryModel.Success)
                {
                    executionSuccess = true;
                    break; // Success! Exit the loop.
                }

                // --- UPGRADED Repair Logic ---
                string errorMsg = queryModel?.ErrorMessage ?? "An unknown database error occurred.";
                errorHistory.Add((sqlToExecute, errorMsg));

                if (attempt <= maxRetries)
                {
                    await context.ReportProgressAsync("Refining the query for better results...", "working", null);

                    string repairPrompt = $@"The previous SQL query failed on {context.Connection?.PlatformName ?? "unknown"}.
                        FAILED SQL: {sqlToExecute}
                        ERROR: {errorMsg}
                        ORIGINAL REQUEST: {context.Message}

                        AVAILABLE SCHEMA:
                        {repairSchemaContext}

                        INSTRUCTIONS: Analyze the error using the schema above and return ONLY the corrected SQL query.";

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

            // 2. UPGRADED Visualization & Intelligence Flow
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
                    var stats = await WarehouseStatsAsync(context, queryModel);
                    if (all.Count > 40 || context.AnswerBasis.Truncated) context.AnswerBasis.ResultStats = stats;
                }
            }

            var suggestionResult = await _suggestionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_request", context.Message },
                { "sample_data", sampleDataJson }
            }, context) as StructuredSuggestionResult;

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
                ComplexSuggestions = new List<FormatCompoundBaseDto>()
            };
            return finalPayload;

        }

        private static readonly System.Text.RegularExpressions.Regex SkipStat =
            new(@"(^|_)(id|code|key|year|month|day|lat|latitude|lon|lng|longitude|rank)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>The answer's SQL without its trailing ORDER BY / LIMIT / OFFSET, so it can be wrapped and run in full.</summary>
        public static string Unlimited(string sql)
        {
            var s = (sql ?? "").Trim().TrimEnd(';').Trim();
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+LIMIT\s+\d+(\s+OFFSET\s+\d+)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+OFFSET\s+\d+\s*(ROWS)?\s*(FETCH\s+(NEXT|FIRST)\s+\d+\s+ROWS\s+ONLY)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // a trailing ORDER BY (outside any parentheses) is not allowed inside a CTE in every dialect
            var m = System.Text.RegularExpressions.Regex.Match(s, @"\s+ORDER\s+BY\s+[^()]*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) s = s[..m.Index];
            return s;
        }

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
            // the answer's own metric first ("Flight cancellation rate" -> cancellation_rate), then the rest
            var metricWords = System.Text.RegularExpressions.Regex.Split((context.AnswerBasis?.Metric ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 2).ToHashSet();
            int Overlap(string n) => System.Text.RegularExpressions.Regex.Split(n.ToLowerInvariant(), "[^a-z0-9]+").Count(metricWords.Contains);
            measures = measures.OrderByDescending(Overlap).Take(2).ToList();

            var platform = (context.Connection?.PlatformName ?? "").ToLowerInvariant();
            string Q(string n) => platform.Contains("databricks") || platform.Contains("bigquery") || platform.Contains("mysql") || platform.Contains("spark")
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
                if (context.AnswerBasis != null && first != null)
                {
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
                    context.AnswerBasis.Figures = new AnswerFigures
                    {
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
                        Top5Share = isRate || (count ?? 0) <= 5 ? null : V(first + "__top5") / V(first + "__total"),
                    };
                }
                var parts = measures.Select(mName =>
                {
                    var total = V(mName + "__total");
                    var text = $"{mName}: total {F(total)}, average {F(V(mName + "__average"))}, min {F(V(mName + "__min"))}, max {F(V(mName + "__max"))}";
                    var top5 = mName == first ? V(mName + "__top5") : null;
                    if (top5 != null && total is > 0) text += $", top 5 rows hold {F(top5)} ({F(top5 / total * 100)}%)";
                    return text;
                });
                var stats = $"Computed in the warehouse over the FULL result ({F(count)} rows, no row limit): " + string.Join("; ", parts) + ". Use these figures for totals, averages and shares.";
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
                        var physicalTable = context.ScopedMetadata?
                            .FirstOrDefault(m => m.TableVertex.Id == view.TableId || m.TableVertex.Name == view.TableId);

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