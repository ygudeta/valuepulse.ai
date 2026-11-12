using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Intent;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Threads;

namespace Valuepulse.Backend.Agents.Agents.Sql
{
    public class WidgetAgent
    {
        private readonly IntentAgent _intentAgent;
        private readonly ChatTool _chatTool;
        private readonly ILogger<WidgetAgent> _logger;

        // --- Analysis Tools ---
        private readonly NaturalLanguageSummaryTool _summaryTool;
        private readonly DataQualityCheckTool _qualityTool;
        private readonly AnomalyDetectionTool _anomalyTool;
        private readonly RootCauseAnalysisTool _rootCauseTool;
        private readonly DrilldownTool _drilldownTool;

        // --- Execution & Viz Tools ---
        private readonly SqlGenerationTool _sqlGenerationTool; // Added for self-healing
        private readonly ParallelSqlExecutionTool _executionTool;
        private readonly IntelligentChartSelectionTool _chartSelectionTool; // Added for correct visualization flow
        private readonly VisualIntelligenceTool _visualIntelligenceTool;
        private readonly VisualizationTool _visualizationTool;
        private readonly SuggestionTool _suggestionTool;

        public WidgetAgent(
            IntentAgent intentAgent,
            ChatTool chatTool,
            NaturalLanguageSummaryTool summaryTool,
            DataQualityCheckTool qualityTool,
            AnomalyDetectionTool anomalyTool,
            RootCauseAnalysisTool rootCauseTool,
            DrilldownTool drilldownTool,
            SqlGenerationTool sqlGenerationTool, // Added dependency
            ParallelSqlExecutionTool executionTool,
            IntelligentChartSelectionTool chartSelectionTool, // Added dependency
            VisualIntelligenceTool visualIntelligenceTool,
            VisualizationTool visualizationTool,
            SuggestionTool suggestionTool,
            ILogger<WidgetAgent> logger)
        {
            _intentAgent = intentAgent;
            _chatTool = chatTool;
            _summaryTool = summaryTool;
            _qualityTool = qualityTool;
            _anomalyTool = anomalyTool;
            _rootCauseTool = rootCauseTool;
            _drilldownTool = drilldownTool;
            _sqlGenerationTool = sqlGenerationTool; // Initialize
            _executionTool = executionTool;
            _chartSelectionTool = chartSelectionTool; // Initialize
            _visualIntelligenceTool = visualIntelligenceTool;
            _visualizationTool = visualizationTool;
            _suggestionTool = suggestionTool;
            _logger = logger;
        }


        /// <summary>
        /// 1. INITIALIZATION: Summary & Quality Checks
        /// </summary>
        public async Task<ChatAgentResponse> InitializeAnalysisAsync(OrchestrationContext context, WidgetCommon widget)
        {
            _logger.LogInformation("Initializing Analysis for {Widget}", widget.Name);
            var qualityWarnings = await _qualityTool.ExecuteAsync(new Dictionary<string, object>(), context) as List<DataQualityWarning>;
            var promptArgs = new Dictionary<string, object>
            {
                { "user_message", "Start Analysis" },
                { "last_action_summary", $"User opened analysis for '{widget.Name}'. Query: {widget.Query}. Found {qualityWarnings?.Count ?? 0} data quality warnings." }
            };
            return await _chatTool.ExecuteAsync(promptArgs, context) as ChatAgentResponse;
        }

        /// <summary>
        /// 2. MAIN EXECUTION: Intent Routing
        /// </summary>
        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            try
            {
                var intentResult = await _intentAgent.DetermineIntentAsync(context);
                _logger.LogInformation("Widget Intent: {Intent}", intentResult.Intent);

                switch (intentResult.Intent)
                {
                    case Intent.Intent.DrillDown:
                    case Intent.Intent.DataAnalysis:
                        return await ExecuteDrillDownPipeline(context);

                    case Intent.Intent.DataInvestigation:
                        return await ExecuteInvestigationPipeline(context);

                    case Intent.Intent.GeneralChat:
                    case Intent.Intent.SchemaExploration:
                    default:
                        return await ExecuteGeneralChat(context);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "WidgetAgent Error");
                return new OrchestrationResult { Success = false, Output = new ChatAgentResponse { ResponseText = $"Error: {ex.Message}" } };
            }
        }

        // --- PIPELINE A: DRILL DOWN (Returns Chart) ---
        private async Task<OrchestrationResult> ExecuteDrillDownPipeline(OrchestrationContext context)
        {
            await context.ReportProgressAsync("Generatng drill-down strategy...", "thinking", null);
            var strategyResult = await _drilldownTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_request", context.Message },
                { "original_sql", context.SqlState.LastExecutedSql }
            }, context) as SqlGenerationResult;

            if (strategyResult == null || string.IsNullOrWhiteSpace(strategyResult.Sql))
            {
                return await ExecuteGeneralChat(context, "I couldn't generate a drill-down query.");
            }

            return await ExecuteWidgetBlueprint(strategyResult.Sql, context, "Drill Down", "Composition");
        }

        // --- PIPELINE B: INVESTIGATION (Returns Chart) ---
        private async Task<OrchestrationResult> ExecuteInvestigationPipeline(OrchestrationContext context)
        {
            await context.ReportProgressAsync("Checking data anomalies...", "analyzing", null);
            var currentSql = context.SqlState.LastExecutedSql;
            var payload = new SqlGenerationPayload { Sql = currentSql, VisualPattern = "Table" };
            var execResults = await _executionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", new List<SqlGenerationPayload> { payload } }
            }, context) as List<ExecutedQueryContext>;

            var queryResult = execResults?.FirstOrDefault()?.QueryResult;
            var anomalies = await _anomalyTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_result", queryResult }
            }, context) as List<AnomalyFinding>;

            if (anomalies != null && anomalies.Any())
            {
                await context.ReportProgressAsync("Analyzing root causes...", "thinking", null);
                var rootCauseStrategy = await _rootCauseTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "anomaly_finding", anomalies.First() },
                    { "original_sql", currentSql }
                }, context) as SqlGenerationResult;

                if (rootCauseStrategy != null && !string.IsNullOrEmpty(rootCauseStrategy.Sql))
                {
                    return await ExecuteWidgetBlueprint(rootCauseStrategy.Sql, context, "Root Cause", "Ranking");
                }
            }
            return await ExecuteWidgetBlueprint(currentSql, context, "Investigation", "Trend");
        }

        // --- CORE BLUEPRINT (UPGRADED with Healing, Chart Selection, and adapted for ParallelSqlExecutionTool) ---
        private async Task<OrchestrationResult> ExecuteWidgetBlueprint(string sqlToExecute, OrchestrationContext context, string title, string visualHint)
        {
            await context.ReportProgressAsync("Executing query...", "processing", null);

            int maxRetries = 3;
            int attempt = 0;
            QueryModel queryModel = null;
            ExecutedQueryContext execContext = null;
            bool executionSuccess = false;
            var errorHistory = new List<(string Sql, string Error)>();

            // 1. SELF-HEALING LOOP
            while (attempt <= maxRetries)
            {
                attempt++;
                var payload = new SqlGenerationPayload { Sql = sqlToExecute, SuggestionTitle = title, VisualPattern = visualHint };
                var execResults = await _executionTool.ExecuteAsync(new Dictionary<string, object>
                {
                    { "queries", new List<SqlGenerationPayload> { payload } }
                }, context) as List<ExecutedQueryContext>;

                execContext = execResults?.FirstOrDefault();
                queryModel = execContext?.QueryResult;

                if (queryModel != null && queryModel.Success)
                {
                    executionSuccess = true;
                    break;
                }

                string errorMsg = queryModel?.ErrorMessage ?? "Execution failed without a specific database error.";
                errorHistory.Add((sqlToExecute, errorMsg));

                if (attempt <= maxRetries)
                {
                    await context.ReportProgressAsync("Query failed, attempting to fix...", "repairing", null);
                    string repairPrompt = $@"The previous SQL query failed on {context.Connection.PlatformName}.
                                            FAILED SQL: {sqlToExecute}
                                            ERROR: {errorMsg}
                                            ORIGINAL REQUEST: {context.Message}
                                            INSTRUCTIONS: Analyze the error and original request, then return ONLY the corrected SQL query.";

                    var repairedSql = await _sqlGenerationTool.ExecuteAsync(new Dictionary<string, object> { { "user_request", repairPrompt } }, context) as string;
                    if (!string.IsNullOrWhiteSpace(repairedSql))
                    {
                        sqlToExecute = repairedSql;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            if (!executionSuccess)
            {
                return new OrchestrationResult { Success = false, Output = GenerateErrorSummaryHtml(errorHistory), ShouldTerminate = true };
            }

            // 2. VISUALIZATION FLOW
            await context.ReportProgressAsync("Visualizing results...", "visualizing", null);

            // A. Intelligent Chart Selection
            var resultsWithCharts = await _chartSelectionTool.ExecuteAsync(new Dictionary<string, object> { { "query_results", new List<QueryModel> { queryModel } } }, context) as List<QueryModel>;
            var queryModelWithChart = resultsWithCharts?.FirstOrDefault() ?? queryModel;

            // B. Visual Intelligence & Mapping
            execContext.QueryResult = queryModelWithChart; // Update context with chart-aware model
            execContext.VisualPattern = queryModelWithChart.RecommendedChartType ?? visualHint; // Enforce selected chart type
            var intelligentContext = await _visualIntelligenceTool.GenerateDirectiveWithIntentAsync(execContext);

            // C. Visualization
            var vizComponents = await _visualizationTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "query_contexts", new List<ExecutedQueryContext> { intelligentContext } }
            }, context) as List<ChartComponent>;

            // 3. SUGGESTIONS
            var sampleJson = JsonSerializer.Serialize(queryModel.Output?.Rows?.Data?.Take(10) ?? new List<List<object>>());
            var suggestions = await _suggestionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_request", context.Message },
                { "sample_data", sampleJson }
            }, context) as StructuredSuggestionResult;

            // 4. BUILD PAYLOAD
            var finalPayload = new DataVisualizationPayload
            {
                Title = title,
                ChartOptions = vizComponents?.FirstOrDefault(),
                VisualizationType = vizComponents?.FirstOrDefault()?.Type,
                TableData = new TableDataPayload
                {
                    Columns = queryModel.Output.Columns.Data.Select(c => c.Name).ToList(),
                    Rows = queryModel.Output.Rows.Data
                },
                ExecutedSql = queryModel.ExecutedSql,
                ComplexSuggestions = suggestions?.SuggestionComponents
            };

            return new OrchestrationResult
            {
                Success = true,
                Output = new RichAgentResult
                {
                    Summary = suggestions?.Summary ?? "Analysis complete.",
                    MainOutput = finalPayload,
                    ComplexSuggestions = finalPayload.ComplexSuggestions
                }
            };
        }

        // --- FALLBACK & HELPERS ---
        private async Task<OrchestrationResult> ExecuteGeneralChat(OrchestrationContext context, string overrideMsg = null)
        {
            var response = await _chatTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "user_message", context.Message },
                { "last_action_summary", overrideMsg ?? $"General chat about widget query: {context.SqlState.LastExecutedSql}" }
            }, context) as ChatAgentResponse;

            return new OrchestrationResult { Success = true, Output = response };
        }

        private string GenerateErrorSummaryHtml(List<(string Sql, string Error)> history)
        {
            var sb = new StringBuilder();
            sb.Append("<div style='font-family: sans-serif; padding:15px; border:1px solid #ffcccc; border-radius:8px; background-color:#fff5f5;'>");
            sb.Append("<h3 style='color:#d32f2f; margin-top:0;'>SQL Execution Failed</h3>");
            sb.Append($"<p>I attempted to fix the query {history.Count} times but encountered errors. Here is a summary:</p>");
            int step = 1;
            foreach (var (sql, error) in history)
            {
                sb.Append($"<div style='margin-bottom:15px; border-top:1px solid #ffdddd; padding-top:10px;'>");
                sb.Append($"<h4 style='color:#b71c1c; margin-bottom:5px;'>Attempt {step++}</h4>");
                sb.Append("<div style='font-size:0.9em; font-weight:bold; color:#555;'>Failed SQL:</div>");
                sb.Append($"<pre style='background:#f4f4f4; padding:8px; border-radius:4px; overflow-x:auto; font-size:0.85em; color:#333;'>{System.Net.WebUtility.HtmlEncode(sql)}</pre>");
                sb.Append("<div style='font-size:0.9em; font-weight:bold; color:#555;'>Database Error:</div>");
                sb.Append($"<pre style='background:#f4f4f4; padding:8px; border-radius:4px; font-size:0.85em; color:#c62828;'>{System.Net.WebUtility.HtmlEncode(error)}</pre>");
                sb.Append("</div>");
            }
            sb.Append("</div>");
            return sb.ToString();
        }
    }
}