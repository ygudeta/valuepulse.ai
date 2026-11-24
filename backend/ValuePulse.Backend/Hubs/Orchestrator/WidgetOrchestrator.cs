using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using ValuePulse.Backend.Models.API.BI;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.API.Hubs.Mapper;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Threads;
using global::ValuePulse.Backend.Models.API.BI;
using global::ValuePulse.Backend.Models.API.Explorer;
using global::ValuePulse.Backend.Models.API.Threads;
using Valuepulse.Backend.Agents.Agents.Sql;

namespace ValuePulse.Backend.API.Hubs.Orchestrator
{

    public class WidgetOrchestrator
    {
        private readonly WidgetAgent _widgetAgent;
        private readonly IAgentResponseMapper _responseMapper;
        private readonly ParallelSqlExecutionTool _parallelExecutionTool;
        // Inject dependencies needed from the old DashboardHub here

        public WidgetOrchestrator(
            WidgetAgent widgetAgent,
            IAgentResponseMapper responseMapper,
            ParallelSqlExecutionTool parallelExecutionTool)
        {
            _widgetAgent = widgetAgent;
            _responseMapper = responseMapper;
            _parallelExecutionTool = parallelExecutionTool;
        }

        public async Task<Conversation> InitializeAnalysisAsync(string widgetId, OrchestrationContext context)
        {
            var targetWidget = (context.Board?.Widgets as List<WidgetCommon>)?.FirstOrDefault(w => w.Id == widgetId);
            if (targetWidget == null) throw new Exception("Widget not found.");

            var scopedContext = context.DeepCopy(shareStaticReferences: false);
            if (!string.IsNullOrEmpty(targetWidget.Semantic) && context.SemanticViews != null)
                scopedContext.SemanticViews = context.SemanticViews.Where(v => v.TableId == targetWidget.Semantic).ToList();

            var analysisResult = await _widgetAgent.InitializeAnalysisAsync(scopedContext, targetWidget);
            return new Conversation { Type = "response", Chunks = _responseMapper.MapToResponseChunks(analysisResult) };
        }

        public async Task<Conversation> ProcessWidgetChatAsync(WidgetChatRequest request, OrchestrationContext mainContext)
        {
            var targetWidget = (mainContext.Board?.Widgets as List<WidgetCommon>)?.FirstOrDefault(w => w.Id == request.WidgetId);
            if (targetWidget == null) throw new Exception("Widget not found.");

            if (!mainContext.ActiveWidgetAnalyses.TryGetValue(request.WidgetId, out var widgetState))
            {
                widgetState = new WidgetAnalysisState { LastExecutedSql = targetWidget.Query };
                mainContext.ActiveWidgetAnalyses[request.WidgetId] = widgetState;
            }

            var scopedContext = mainContext.DeepCopy(shareStaticReferences: false);
            scopedContext.SqlState = new SqlContext { LastExecutedSql = widgetState.LastExecutedSql };
            scopedContext.Message = request.UserPrompt;
            scopedContext.ConversationHistory.Add(new ChatMessage { Role = "user", Content = request.UserPrompt });

            if (!string.IsNullOrEmpty(targetWidget.Semantic) && mainContext.SemanticViews != null)
                scopedContext.SemanticViews = mainContext.SemanticViews.Where(v => v.TableId == targetWidget.Semantic).ToList();

            var agentResult = await _widgetAgent.ExecuteAsync(scopedContext);

            if (agentResult.Success)
            {
                widgetState.ConversationHistory = scopedContext.ConversationHistory;
                if (agentResult.Output is RichAgentResult richResult && richResult.MainOutput is DataVisualizationPayload vizPayload)
                {
                    if (!string.IsNullOrWhiteSpace(vizPayload.ExecutedSql))
                        widgetState.LastExecutedSql = vizPayload.ExecutedSql;
                    widgetState.ConversationHistory.Add(new ChatMessage { Role = "assistant", Content = richResult.Summary ?? "Result found." });
                }
                return new Conversation { Type = "response", Chunks = _responseMapper.MapToResponseChunks(agentResult.Output) };
            }
            throw new Exception(agentResult.Output?.ToString() ?? "Analysis failed.");
        }

        public async Task<OutputModel> ExecuteRawSqlAsync(string query, OrchestrationContext context)
        {
            var payload = new SqlGenerationPayload
            {
                Sql = query,
                SuggestionTitle = "Raw Query Execution",
                VisualPattern = "Table",
                LayoutRole = "Detail",
                Metrics = new List<MetricInfo>(),
                Dimensions = new List<DimensionInfo>()
            };

            var execResults = await _parallelExecutionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", new List<SqlGenerationPayload> { payload } }
            }, context) as List<ExecutedQueryContext>;

            return execResults?.FirstOrDefault()?.QueryResult.Output ?? throw new Exception("Execution returned no results.");
        }
    }

}
