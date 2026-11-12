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
            // A. Suggestions (Preserved from original agent)
            await context.ReportProgressAsync("Analyzing results...", "working", null);
            string sampleDataJson = "[]";
            if (queryModel.Output?.Rows?.Data != null)
                sampleDataJson = System.Text.Json.JsonSerializer.Serialize(queryModel.Output.Rows.Data.Take(20));

            var suggestionResult = await _suggestionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_request", context.Message },
                { "sample_data", sampleDataJson }
            }, context) as StructuredSuggestionResult;

            // B. Deterministic Chart Selection
            var chartSelectionInput = new List<QueryModel> { queryModel };
            var resultsWithCharts = await _chartSelectionTool.ExecuteAsync(new Dictionary<string, object> { { "query_results", chartSelectionInput } }, context) as List<QueryModel>;
            var queryModelWithChart = resultsWithCharts?.FirstOrDefault() ?? queryModel;

            bool isChartable = !string.Equals(queryModelWithChart.RecommendedChartType, "table", StringComparison.OrdinalIgnoreCase);

            // C. Visual Intelligence (uses RecommendedChartType as a constraint)
            var vizContext = await _visualIntelligenceTool.AnalyzeAndMapDataForSqlExecutionAsync(queryModelWithChart, context.Message);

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
                ComplexSuggestions = suggestionResult?.SuggestionComponents ?? new List<FormatCompoundBaseDto>()
            };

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