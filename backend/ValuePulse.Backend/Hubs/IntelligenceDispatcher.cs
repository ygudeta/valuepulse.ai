using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging; 
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.API.Hubs.Dashboard.Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.BI;
using global::ValuePulse.Backend.API.Hubs.Dashboard.Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.API.Hubs.Orchestrator;
using ValuePulse.Backend.API.Hubs.Model;

namespace ValuePulse.Backend.API.Hubs
{

    public class IntelligenceDispatcher
    {
        private readonly ISessionManager _sessionManager;
        private readonly IHubContext<IntelligenceHub> _hubContext;
        private readonly ILogger<IntelligenceDispatcher> _logger;

        // Orchestrators
        private readonly AgentOrchestrator _agentOrchestrator;
        private readonly DashboardOrchestrator _dashboardOrchestrator;
        private readonly SearchOrchestrator _searchOrchestrator;
        private readonly WidgetOrchestrator _widgetOrchestrator;

        public IntelligenceDispatcher(
            ISessionManager sessionManager,
            IHubContext<IntelligenceHub> hubContext,
            ILogger<IntelligenceDispatcher> logger,
            AgentOrchestrator agentOrchestrator,
            DashboardOrchestrator dashboardOrchestrator,
            SearchOrchestrator searchOrchestrator,
            WidgetOrchestrator widgetOrchestrator)
        {
            _sessionManager = sessionManager;
            _hubContext = hubContext;
            _logger = logger;
            _agentOrchestrator = agentOrchestrator;
            _dashboardOrchestrator = dashboardOrchestrator;
            _searchOrchestrator = searchOrchestrator;
            _widgetOrchestrator = widgetOrchestrator;
        }

        public async Task<IntelligenceResponse> DispatchAsync(IntelligenceRequest request, string connectionId)
        {
            // 1. Determine Context Request Type based on Action
            var sessionRequestType = GetSessionRequestType(request.Action);
            var userMessageRequest = BuildUserMessageRequest(request, sessionRequestType);

            // 2. Fetch the State-Aware Context
            var context = await _sessionManager.GetActiveContextForRequestAsync(userMessageRequest, connectionId);

            // 3. Attach Unified Telemetry Hook 
            context.ReportProgressAsync = async (stepMessage, status, payload) =>
            {
                try
                {
                    // SCENARIO A: The Agent provided a fully structured ReasoningEvent
                    if (payload is ReasoningEvent structuredThought)
                    {
                        // Ensure the reference ties back to the current UI request
                        if (string.IsNullOrEmpty(structuredThought.Reference))
                        {
                            structuredThought.Reference = request.RequestId;
                        }

                        await _hubContext.Clients.Group(request.SessionId).SendAsync("ReceiveIntelligenceEvent", structuredThought);
                        return;
                    }

                    // SCENARIO B: Layout Preview / Data Interception (Dashboard Agent)
                    if (payload is List<DashboardSuggestion> suggestions)
                    {
                        var layoutEvent = new IntelligenceTelemetryEvent
                        {
                            RequestId = request.RequestId,
                            EventType = "LayoutPreview",
                            Status = status ?? "success",
                            Message = stepMessage,
                            // Assuming you moved MapSuggestionsToSkeletonBoard into the dispatcher or a shared UI helper
                            Data = suggestions
                        };
                        await _hubContext.Clients.Group(request.SessionId).SendAsync("ReceiveIntelligenceEvent", layoutEvent);
                        return;
                    }

                    // SCENARIO C: Legacy Simple Text Updates (e.g., Search Hub / SQL Agent string steps)
                    // We automatically map these into your new UI JSON structure so the frontend only has to handle ONE format!
                    var simpleThought = new ReasoningEvent
                    {
                        Type = "thought",
                        Reference = request.RequestId,
                        Steps = new List<ReasoningStep>
                        {
                            new ReasoningStep
                            {
                                Id = Guid.NewGuid().ToString("N"),
                                Title = stepMessage,
                                Flag = "system_status", // Generic flag for simple updates
                                Status = status ?? "working",
                                Created = DateTime.UtcNow,
                                Items = new List<ReasoningItem>() // Empty items list to satisfy the UI model
                            }
                        }
                    };

                    await _hubContext.Clients.Group(request.SessionId).SendAsync("ReceiveIntelligenceEvent", simpleThought);
                }
                catch (Exception ex)
                {
                    // Never let telemetry crashes abort the actual AI generation process
                    _logger.LogWarning(ex, "Failed to broadcast progress telemetry for request {RequestId}", request.RequestId);
                }
            };

            // 4. Route Execution
            object resultData = null;

            switch (request.Action)
            {
                case IntelligenceAction.NaturalLanguageChat:
                    var chatResult = await _agentOrchestrator.ProcessAsync(context);
                    resultData = chatResult.Output;
                    break;

                case IntelligenceAction.PerformSearch:
                    var searchReq = Deserialize<HubSearchRequest>(request.Payload);
                    resultData = await _searchOrchestrator.ProcessSearchAsync(searchReq, context, connectionId);
                    break;

                case IntelligenceAction.Dashboard_GetSources:
                    resultData = _dashboardOrchestrator.GetEnrichedDatasets(context);
                    break;

                case IntelligenceAction.Dashboard_Generate:
                    var boardResult = await _dashboardOrchestrator.ProcessAsync(context);
                    resultData = boardResult.Output;
                    break;

                case IntelligenceAction.Widget_ExecuteRawSql:
                    var sqlReq = Deserialize<RawSqlRequest>(request.Payload); // Define this tiny DTO
                    resultData = await _widgetOrchestrator.ExecuteRawSqlAsync(sqlReq.Query, context);
                    break;

                case IntelligenceAction.Widget_InitAnalysis:
                    var initReq = Deserialize<WidgetActionRequest>(request.Payload); // Define this tiny DTO
                    resultData = await _widgetOrchestrator.InitializeAnalysisAsync(initReq.WidgetId, context);
                    break;

                case IntelligenceAction.Widget_Chat:
                    var widgetChatReq = Deserialize<WidgetChatRequest>(request.Payload);
                    resultData = await _widgetOrchestrator.ProcessWidgetChatAsync(widgetChatReq, context);
                    break;

                // Widget_Create & Widget_Regenerate can be mapped similarly using _widgetOrchestrator

                default:
                    throw new NotSupportedException($"Action {request.Action} is not supported.");
            }

            // 5. Finalize Session (Persist state changes)
            await _sessionManager.FinalizeRequestAsync(context, new OrchestrationResult { Success = true, Output = resultData }, userMessageRequest);

            return IntelligenceResponse.Ok(request.RequestId, resultData);
        }

        // --- Helpers ---

        private T Deserialize<T>(JsonElement element) =>
            JsonSerializer.Deserialize<T>(element.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        private string GetSessionRequestType(IntelligenceAction action)
        {
            if (action == IntelligenceAction.Dashboard_Generate || action == IntelligenceAction.Dashboard_GetSources) return "Dashboard";
            if (action == IntelligenceAction.NaturalLanguageChat || action == IntelligenceAction.PerformSearch) return "Chat";
            return "Interactive"; // Default for widgets to maintain current state
        }

        private UserMessageRequest BuildUserMessageRequest(IntelligenceRequest request, string type)
        {
            var userReq = new UserMessageRequest
            {
                SessionId = request.SessionId,
                ParentContextId = request.ParentContextId,
                RequestType = type
            };

            if (request.Action == IntelligenceAction.PerformSearch)
            {
                try
                {
                    var searchReq = Deserialize<HubSearchRequest>(request.Payload);
                    userReq.Message = SearchHub.IsSilentProductIntroductionRequest(searchReq)
                        ? string.Empty
                        : searchReq.Query;
                    userReq.ParentContextId = searchReq.ParentContextId ?? userReq.ParentContextId;
                    if (searchReq.Source != null)
                        userReq.Sources = new List<SourceRequest> { searchReq.Source };
                }
                catch { /* Ignore parsing errors */ }
                return userReq;
            }

            try
            {
                using var doc = JsonDocument.Parse(request.Payload.GetRawText());
                var root = doc.RootElement;
                if (root.TryGetProperty("userPrompt", out var promptEl) || root.TryGetProperty("query", out promptEl))
                    userReq.Message = promptEl.GetString();
            }
            catch { /* Ignore parsing errors for empty payloads */ }

            return userReq;
        }

        private string DetermineEventType(string step, object payload)
        {
            // Standardize the event names for the UI
            if (payload is List<DashboardSuggestion>) return "LayoutPreview";
            if (step.Contains("Reasoning", StringComparison.OrdinalIgnoreCase)) return "Reasoning";
            return "StatusUpdate";
        }

        private class RawSqlRequest { public string Query { get; set; } }
        private class WidgetActionRequest { public string WidgetId { get; set; } }
    }

}
