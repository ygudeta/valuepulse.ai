using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Agents.Output;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Pipeline.Valuepulse.Backend.Agents.Agents.Planner;
using Valuepulse.Backend.Agents.Tools; // Required for ChatAgentResponse
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Threads;
using System.Reflection;
using System.Text;
using static Valuepulse.Backend.Agents.Tools.RootCauseAnalysisTool;
using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Suggestion; // <-- ADDED: Necessary for the fix

public class AgentOrchestrator2
{
    private readonly PlannerAgent _planner;
    private readonly ToolRegistry _toolRegistry;
    private readonly IHubContext<AgentHub> _hubContext;
    private readonly OutputSelectorAgent _outputSelectorAgent;
    private readonly ILogger<AgentOrchestrator2> _logger;
    private readonly VisualizationTool _visualizationAgent;

    public AgentOrchestrator2(
        PlannerAgent planner,
        ToolRegistry toolRegistry,
        IHubContext<AgentHub> hubContext,
        OutputSelectorAgent outputSelectorAgent,
        ILogger<AgentOrchestrator2> logger,
        VisualizationTool visualizationAgent)
    {
        _planner = planner;
        _toolRegistry = toolRegistry;
        _hubContext = hubContext;
        _outputSelectorAgent = outputSelectorAgent;
        _logger = logger;
        _visualizationAgent = visualizationAgent;
    }

     
    public async Task<OrchestrationResult> ProcessAsync(OrchestrationContext context)
    {
        var scratchpad = new StringBuilder();
        int stepCount = 0;
        const int MAX_STEPS = 10;
        var availableTools = _toolRegistry.GetAllTools();

        await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", "Thinking...");

        while (stepCount < MAX_STEPS)
        {
            stepCount++;

            // 1. REASON: Call the planner to get the next single step
            AgentDecision decision = await _planner.GetNextStepAsync(context, scratchpad.ToString(), availableTools);

            // 2. COMMUNICATE: Send the agent's thought process to the UI
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", decision.Thought);
            scratchpad.AppendLine($"Thought: {decision.Thought}");

            // 3. CHECK FOR COMPLETION: The planner tells us when it's done.
            if (decision.Action.ToolName == "final_answer")
            {
                // The planner has decided the final answer.
                var finalPayload = decision.Action.Parameters.GetValueOrDefault("answer") ?? "I have completed the request.";
                context.StepResults["final_result"] = finalPayload;
                break; // Exit the loop
            }

            // 4. ACT: Execute the tool
            var tool = _toolRegistry.GetTool(decision.Action.ToolName);
            if (tool == null)
            {
                string errorMsg = $"Error: Planner selected a tool '{decision.Action.ToolName}' that does not exist.";
                scratchpad.AppendLine($"Observation: {errorMsg}");
                _logger.LogError(errorMsg);
                continue; // Go to the next reasoning step
            }

            scratchpad.AppendLine($"Action: Executing {tool.Name}...");
            object observation;
            try
            {
                var hydratedParameters = HydrateParameters(decision.Action.Parameters, context.StepResults);
                observation = await tool.ExecuteAsync(hydratedParameters, context);

                // Store the result of this step. Use a unique key for each step.
                context.StepResults[$"step_{stepCount}_{tool.Name}"] = observation;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Execution of tool '{ToolName}' failed in session {SessionId}.", tool.Name, context.SessionId);
                // THIS IS CRITICAL: An error is just another observation for the planner to fix.
                observation = $"Error executing tool '{tool.Name}': {ex.Message}";
            }

            // 5. OBSERVE: Add the result to the scratchpad for the next loop.
            scratchpad.AppendLine($"Observation: {JsonSerializer.Serialize(observation)}");
        }

        if (stepCount >= MAX_STEPS)
        {
            _logger.LogWarning("Orchestration reached max steps ({MAX_STEPS}) for session {SessionId}.", MAX_STEPS, context.SessionId);
        }

        // The final result is whatever was stored in the last successful step, or the final answer.
        var finalResultPayload = context.StepResults.LastOrDefault().Value;
        var result = new OrchestrationResult { Output = finalResultPayload, Success = true, ShouldTerminate = true };

        return await FinalizeOutput(result, context);
    }

    
    private Dictionary<string, object> HydrateParameters(Dictionary<string, object> parameters, Dictionary<string, object> stepResults)
    {
        var hydrated = new Dictionary<string, object>();
        var lastResult = GetLastResult(stepResults); // Helper to get the most recent result

        foreach (var param in parameters)
        {
            // Check if the value is a string that starts with our magic keyword
            if (param.Value is JsonElement element && element.ValueKind == JsonValueKind.String)
            {
                var strValue = element.GetString();
                if (strValue != null && strValue.StartsWith("@outputs."))
                {
                    var path = strValue.Substring("@outputs.".Length);

                    // The most common case: get the entire last result
                    if (path == "last_result")
                    {
                        hydrated[param.Key] = lastResult;
                    }
                    // Support for getting a nested property from the last result
                    else if (path.StartsWith("last_result."))
                    {
                        var propertyPath = path.Substring("last_result.".Length);
                        hydrated[param.Key] = GetPropertyValue(lastResult, propertyPath);
                    }
                    else
                    {
                        // Fallback for old syntax if needed, though less reliable in ReAct
                        // This will now be less common.
                        if (stepResults.TryGetValue(path, out var specificResult))
                        {
                            hydrated[param.Key] = specificResult;
                        }
                        else
                        {
                            throw new InvalidOperationException($"Could not find output from dependency step '{path}'.");
                        }
                    }
                }
                else
                {
                    hydrated[param.Key] = param.Value; // It's a literal value
                }
            }
            else
            {
                hydrated[param.Key] = param.Value; // Not a string or not a special value
            }
        }
        return hydrated;
    }

   
    private object GetLastResult(Dictionary<string, object> stepResults)
    {
        if (stepResults == null || !stepResults.Any())
        {
            return null;
        }
        // Linq's LastOrDefault on a Dictionary gets the last KeyValuePair
        return stepResults.LastOrDefault().Value;
    }
 
    private object GetPropertyValue(object source, string propertyPath)
    {
        var properties = propertyPath.Split('.');
        var currentObject = source;

        foreach (var propertyName in properties)
        {
            if (currentObject == null) return null;

            // If the current object is a JsonElement, we need to handle it differently
            if (currentObject is JsonElement jsonElement)
            {
                if (jsonElement.TryGetProperty(propertyName, out var property))
                {
                    currentObject = property;
                }
                else // Try case-insensitive lookup for JsonElement
                {
                    var foundProp = jsonElement.EnumerateObject()
                        .FirstOrDefault(p => string.Equals(p.Name, propertyName, StringComparison.OrdinalIgnoreCase));

                    if (foundProp.Value.ValueKind != JsonValueKind.Undefined)
                    {
                        currentObject = foundProp.Value;
                    }
                    else
                    {
                        throw new InvalidOperationException($"Property '{propertyName}' not found on JsonElement.");
                    }
                }
                continue; // Move to the next property in the path
            }

            // Standard reflection for regular C# objects
            var type = currentObject.GetType();
            var propInfo = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

            if (propInfo == null)
            {
                throw new InvalidOperationException($"Property '{propertyName}' not found on type '{type.Name}'.");
            }
            currentObject = propInfo.GetValue(currentObject);
        }

        // If the final result is still a JsonElement, deserialize it to a standard type
        if (currentObject is JsonElement finalElement)
        {
            return finalElement.Deserialize<object>();
        }

        return currentObject;
    }
     

    public async Task<OrchestrationResult> FinalizeOutput(OrchestrationResult finalResult, OrchestrationContext context)
    {
        if (finalResult == null)
        {
            return new OrchestrationResult { Success = false, Output = "An unexpected error occurred, and no output was generated." };
        }

        object finalPayload = finalResult.Output;
        Conversation finalConversation;

         
        switch (finalPayload)
        {
            // --- Primary RichAgentResult Handler (Delegates to MainOutput) ---
            case RichAgentResult richResult:
                finalConversation = await ProcessRichAgentResult(richResult);
                break;

            // --- Direct Component Handlers (from ExplorationTool & ProfilingTool) ---
            case TableListComponent tableList:
                finalConversation = ProcessTableListComponent(tableList);
                break;
            case TableSchemaComponent schema:
                finalConversation = ProcessTableSchemaComponent(schema);
                break;
            case TableProfilingResult profilingResult:
                finalConversation = ProcessProfilingResult(profilingResult);
                break;

            // --- Standard Dashboard & UI Handlers ---
            case List<object> dashboardComponents:
                finalConversation = ProcessDashboardComponents(dashboardComponents);
                break;
            case List<SuggestedAction> suggestions:
                finalConversation = ProcessSuggestions(suggestions);
                break;
            case ChatAgentResponse chatResponse:
                finalConversation = ProcessChatResponse(chatResponse);
                break;

            // --- NEW: Handlers for all other specific tool outputs ---
            case ClarificationRequest clarification:
                finalConversation = ProcessClarificationRequest(clarification);
                break;
            case List<AnomalyFinding> anomalyFindings:
                finalConversation = ProcessAnomalyFindings(anomalyFindings);
                break;
            case ComparisonResult comparisonResult:
                finalConversation = ProcessComparisonResult(comparisonResult);
                break;
            case List<DataQualityWarning> dqWarnings:
                finalConversation = ProcessDataQualityWarnings(dqWarnings);
                break;
            case ForecastResult forecast:
                finalConversation = ProcessForecastResult(forecast);
                break;
            case DecomposedPlan plan:
                finalConversation = ProcessDecomposedPlan(plan);
                break;
            //case AnalysisFinding rootCause:
            //    finalConversation = ProcessRootCauseAnalysis(rootCause);
                break;
            case GlossaryEntry glossaryEntry:
                finalConversation = ProcessGlossaryEntry(glossaryEntry);
                break;

            // --- Fallback for simple string results (from Drilldown, NLSummary, etc.) ---
            case string textResult when !string.IsNullOrWhiteSpace(textResult):
                finalConversation = ProcessDefaultOutput(textResult);
                break;

            default:
                _logger.LogWarning("FinalizeOutput received an unhandled payload type: {Type}", finalPayload?.GetType().Name);
                finalConversation = ProcessDefaultOutput(finalPayload);
                break;
        }

        finalResult.Output = finalConversation;

        if (context.IsBranch && !string.IsNullOrEmpty(context.BranchSourceMessageId))
        {
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveInPlaceUpdate", context.BranchSourceMessageId, finalResult.Output);
            finalResult.Output = null;
        }

        return finalResult;
    }

     
    private async Task<Conversation> ProcessRichAgentResult(RichAgentResult richResult)
    {
        
        switch (richResult.MainOutput)
        {
            case SqlGenerationResult sqlResult:
                // This is the most common path for queries.
                // We use the generic output selector and then enrich it with SQL data.
                var conversation = _outputSelectorAgent.GenerateConversationFromResult(richResult);
                var tableModality = conversation.Modalities.FirstOrDefault(m => m.Type == "table");
                if (tableModality != null && sqlResult.QueryResult != null)
                {
                    tableModality.Data = new Valuepulse.Backend.Agents.Pipeline.TableDataPayload(sqlResult.QueryResult, sqlResult.Sql);
                }
                return conversation;

            // Add explicit handlers for the custom components from Exploration/Profiling tools
            case TableListComponent tableList:
                return ProcessTableListComponent(tableList, richResult.Suggestions);

            case TableSchemaComponent schema:
                return ProcessTableSchemaComponent(schema, richResult.Suggestions);

            case TableProfilingResult profilingResult:
                return ProcessProfilingResult(profilingResult, richResult.Suggestions);

            default:
                // Fallback for any other RichAgentResult
                return _outputSelectorAgent.GenerateConversationFromResult(richResult);
        }
    }

    // --- NEW HELPER METHODS FOR EACH TOOL'S OUTPUT ---

    // For ExplorationTool
    private Conversation ProcessTableListComponent(TableListComponent tableList, List<string> suggestions = null)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = "Here are the tables I can access:" });
        conversation.Modalities.Add(new Modality { Type = "table_list", Data = tableList });
        if (suggestions?.Any() == true)
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }).ToList() });
        return conversation;
    }

    // For ExplorationTool
    private Conversation ProcessTableSchemaComponent(TableSchemaComponent schema, List<string> suggestions = null)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = $"Here is the schema for the `{schema.ActualTableName}` table:" });
        conversation.Modalities.Add(new Modality { Type = "table_schema", Data = schema });
        if (suggestions?.Any() == true)
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }).ToList() });
        return conversation;
    }

    // For ProfilingTool
    private Conversation ProcessProfilingResult(TableProfilingResult profilingResult, List<string> suggestions = null)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = $"Here is a data profile for the `{profilingResult.TableName}` table:" });
        conversation.Modalities.Add(new Modality { Type = "profile_summary", Data = profilingResult });
        if (suggestions?.Any() == true)
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }).ToList() });
        return conversation;
    }

    // For AmbiguityResolutionTool
    private Conversation ProcessClarificationRequest(ClarificationRequest clarification)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = clarification.Question });
        // Use the same suggestions modality, the UI can render it
        if (clarification.Suggestions?.Any() == true)
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = clarification.Suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }).ToList() });
        return conversation;
    }

    // For AnomalyDetectionTool
    private Conversation ProcessAnomalyFindings(List<AnomalyFinding> findings)
    {
        var conversation = new Conversation { Type = "response" };
        if (!findings.Any())
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = "I analyzed the data but did not find any significant anomalies." });
        }
        else
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = "I've detected some potential anomalies in the data:" });
            conversation.Modalities.Add(new Modality { Type = "anomaly_findings", Data = findings });
        }
        return conversation;
    }

    // For ComparativeAnalysisTool
    private Conversation ProcessComparisonResult(ComparisonResult comparison)
    {
        var conversation = new Conversation { Type = "response" };
        // The Summary property is perfect for the HTML part
        conversation.Modalities.Add(new Modality { Type = "html", Data = comparison.Summary });
        // Send the structured data for a potential custom KPI-style component
        conversation.Modalities.Add(new Modality { Type = "comparison_result", Data = comparison });
        return conversation;
    }

    // For DataQualityCheckTool
    private Conversation ProcessDataQualityWarnings(List<DataQualityWarning> warnings)
    {
        var conversation = new Conversation { Type = "response" };
        if (!warnings.Any())
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = "I ran a quick data quality check and everything looks good." });
        }
        else
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = "Before proceeding, please be aware of these data quality issues I found:" });
            conversation.Modalities.Add(new Modality { Type = "data_quality_warnings", Data = warnings });
        }
        return conversation;
    }

    // For ForecastingTool
    private Conversation ProcessForecastResult(ForecastResult forecast)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = "I've generated a forecast based on the historical data." });
        // This payload is perfect for a chart that combines historical (solid line) and forecast (dashed line) data
        conversation.Modalities.Add(new Modality { Type = "forecast_chart", Data = forecast });
        return conversation;
    }

    // For GoalDecompositionTool
    private Conversation ProcessDecomposedPlan(DecomposedPlan plan)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = plan.Summary });
        // Use the suggestions modality to show the clickable steps of the plan
        if (plan.Steps?.Any() == true)
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = plan.Steps.Select(s => new SuggestedAction { DisplayText = s, Payload = s }).ToList() });
        return conversation;
    }

    // For RootCauseAnalysisTool
    //private Conversation ProcessRootCauseAnalysis(AnalysisFinding rootCause)
    //{
    //    var conversation = new Conversation { Type = "response" };
    //    conversation.Modalities.Add(new Modality { Type = "html", Data = rootCause.Summary });
    //    if (rootCause.TopDriver?.SupportingData != null)
    //    {
    //        // Recursively call the visualization tool to generate a chart for the supporting data
    //        var chartComponents = _visualizationAgent.ExecuteAsync(new Dictionary<string, object>
    //    {
    //        { "query_results", new List<QueryModel> { rootCause.TopDriver.SupportingData } }
    //    }, null).Result as List<object>;

    //        if (chartComponents?.Any() == true)
    //        {
    //            conversation.Modalities.Add(new Modality { Type = "dashboard", Data = chartComponents });
    //        }
    //    }
    //    return conversation;
    //}

    // For SemanticGlossaryTool
    private Conversation ProcessGlossaryEntry(GlossaryEntry glossaryEntry)
    {
        var conversation = new Conversation { Type = "response" };
        // The default output works well here, but a custom modality is more structured.
        conversation.Modalities.Add(new Modality { Type = "html", Data = $"Here is the definition for **{glossaryEntry.Term}**:" });
        conversation.Modalities.Add(new Modality { Type = "glossary_entry", Data = glossaryEntry });
        return conversation;
    }


    // For Chat
    private Conversation ProcessChatResponse(ChatAgentResponse chatResponse)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = chatResponse.ResponseText });
        return conversation;
    }

    // For Dashboard Components
    private Conversation ProcessDashboardComponents(List<object> components)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = "Here is the dashboard you requested:" });
        conversation.Modalities.Add(new Modality { Type = "dashboard", Data = components });
        return conversation;
    }

    // For Suggestions
    private Conversation ProcessSuggestions(List<SuggestedAction> suggestions)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = "What would you like to do next?" });
        conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestions });
        return conversation;
    }

    private Conversation ProcessDefaultOutput(object output)
    {
        var conversation = new Conversation { Type = "response" };
        var outputString = output?.ToString() ?? "Completed.";
        // Ensure we don't just output a raw JSON object
        if (outputString.StartsWith("{") && outputString.EndsWith("}"))
        {
            outputString = "I have completed the task.";
        }
        conversation.Modalities.Add(new Modality { Type = "html", Data = outputString });
        return conversation;
    }


    public async Task<OrchestrationResult> ProcessAsyncOld(OrchestrationContext context)
    {
        if (!context.HasActivePlan)
        {
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", "Creating a plan...");
            var availableTools = _toolRegistry.GetAllTools();
            context.CurrentPlan = await _planner.CreatePlanAsync(context, availableTools);
            context.CurrentStepIndex = 0;
            context.StepResults.Clear();
        }

        if (context.CurrentPlan == null || !context.CurrentPlan.Any())
        {
            _logger.LogWarning("Planner returned no plan for session {SessionId}.", context.SessionId);
            return new OrchestrationResult { Output = "I'm sorry, I could not create a plan to fulfill your request.", ShouldTerminate = true, Success = false };
        }

        const int MAX_PLAN_STEPS = 10;
        if (context.CurrentPlan.Count > MAX_PLAN_STEPS)
        {
            _logger.LogWarning("Plan exceeds max steps ({MAX_PLAN_STEPS}) for session {SessionId}.", MAX_PLAN_STEPS, context.SessionId);
            return new OrchestrationResult { Output = "The generated plan is too complex. Please try a simpler request.", ShouldTerminate = true, Success = false };
        }

        while (context.CurrentStepIndex < context.CurrentPlan.Count)
        {
            var step = context.CurrentPlan[context.CurrentStepIndex];
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", step.Justification);

            var tool = _toolRegistry.GetTool(step.ToolName);
            if (tool == null)
            {
                _logger.LogError("Tool '{ToolName}' not found in registry for session {SessionId}.", step.ToolName, context.SessionId);
                return new OrchestrationResult { Output = $"Error: Tool '{step.ToolName}' not found.", ShouldTerminate = true, Success = false };
            }

            try
            {
                var hydratedParameters = HydrateParameters(step.Parameters, context.StepResults);
                object result = await tool.ExecuteAsync(hydratedParameters, context);
                context.StepResults[step.Id] = result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Execution of tool '{ToolName}' failed in session {SessionId}.", tool.Name, context.SessionId);
                string errorMessage = $"Execution of tool '{tool.Name}' failed: {ex.Message}";
                await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveReasoningStep", errorMessage);
                return new OrchestrationResult { Output = errorMessage, ShouldTerminate = true, Success = false };
            }

            context.CurrentStepIndex++;
        }

        var finalResult = new OrchestrationResult { Output = context.StepResults, Success = true, ShouldTerminate = true, Steps = context.Steps };

        return await FinalizeOutput(finalResult, context);
    }
     

    private Dictionary<string, object> HydrateParametersOld(Dictionary<string, object> parameters, Dictionary<string, object> stepResults)
    {
        var hydrated = new Dictionary<string, object>();
        foreach (var param in parameters)
        {
            if (param.Value is JsonElement element && element.ValueKind == JsonValueKind.String)
            {
                var strValue = element.GetString();
                if (strValue != null && strValue.StartsWith("@outputs."))
                {
                    // Path can now be "step1" or "step1.MainOutput.QueryResult"
                    var path = strValue.Substring("@outputs.".Length);
                    var parts = path.Split(new[] { '.' }, 2);
                    var stepId = parts[0];
                    var propertyPath = parts.Length > 1 ? parts[1] : null;

                    if (stepResults.TryGetValue(stepId, out var result))
                    {
                        if (propertyPath != null)
                        {
                            // Use the helper to get the nested property value
                            hydrated[param.Key] = GetPropertyValue(result, propertyPath);
                        }
                        else
                        {
                            // Keep old behavior for just @outputs.stepId to pass the whole object
                            hydrated[param.Key] = result;
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException($"Could not find output from dependency step '{stepId}'.");
                    }
                }
                else
                {
                    hydrated[param.Key] = strValue;
                }
            }
            else
            {
                hydrated[param.Key] = param.Value;
            }
        }
        return hydrated;
    }

    // === NEW HELPER METHOD ===
    /// <summary>
    /// Traverses an object using a dot-notated property path and returns the final value.
    /// This method is case-insensitive.
    /// </summary>
    private object GetPropertyValueOld(object source, string propertyPath)
    {
        var properties = propertyPath.Split('.');
        var currentObject = source;

        foreach (var propertyName in properties)
        {
            if (currentObject == null)
            {
                throw new InvalidOperationException($"Cannot access property '{propertyName}' because the parent object is null.");
            }

            var type = currentObject.GetType();
            // Use BindingFlags.IgnoreCase to make property matching case-insensitive
            var propInfo = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

            if (propInfo == null)
            {
                throw new InvalidOperationException($"Property '{propertyName}' not found on type '{type.Name}'.");
            }

            currentObject = propInfo.GetValue(currentObject);
        }

        return currentObject;
    }

    // === MODIFIED METHOD (UNCHANGED FROM ORIGINAL) ===
    public async Task<OrchestrationResult> FinalizeOutputOld(OrchestrationResult? finalResult, OrchestrationContext context)
    {
        finalResult ??= new OrchestrationResult { Output = context.StepResults, Steps = context.Steps };
        object finalPayload = finalResult.Output;

        // --- Combination Logic for multi-step plans ---
        if (finalResult.Output is Dictionary<string, object> stepResults && stepResults.Any())
        {
            var conversation = new Conversation { Type = "response" };

            // Find key results from the steps
            var vizResult = stepResults.Values.OfType<List<object>>().FirstOrDefault();
            var suggestionResult = stepResults.Values.OfType<List<SuggestedAction>>().FirstOrDefault();
            var chatResult = stepResults.Values.OfType<ChatAgentResponse>().FirstOrDefault();

            // Add chat response modality first if it exists
            if (chatResult != null)
            {
                conversation.Modalities.Add(new Modality { Type = "html", Data = chatResult.ResponseText });
            }

            // Add visualization modalities if they exist
            if (vizResult != null)
            {
                if (!conversation.Modalities.Any(m => m.Type == "html"))
                {
                    conversation.Modalities.Add(new Modality { Type = "html", Data = "Here is the dashboard you requested:" });
                }
                conversation.Modalities.Add(new Modality { Type = "dashboard", Data = vizResult });
            }

            // Add suggestion modalities if they exist
            if (suggestionResult != null)
            {
                if (!conversation.Modalities.Any(m => m.Type == "html"))
                {
                    conversation.Modalities.Add(new Modality { Type = "html", Data = "Here are some suggestions for what to do next:" });
                }
                conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestionResult });
            }

            if (conversation.Modalities.Any())
            {
                finalPayload = conversation;
            }
            else
            {
                finalPayload = stepResults.LastOrDefault().Value;
            }
        }

        // --- Single Payload Processing Logic ---
        if (finalPayload is Conversation conv)
        {
            finalResult.Output = conv;
        }
        else if (finalPayload is ChatAgentResponse chatResponse) // <-- NEW HANDLER
        {
            finalResult.Output = ProcessChatResponse(chatResponse);
        }
        else if (finalPayload is RichAgentResult richResult)
        {
            finalResult.Output = await ProcessRichAgentResult(richResult);
        }
        else if (finalPayload is List<object> dashboardComponents)
        {
            finalResult.Output = ProcessDashboardComponents(dashboardComponents);
        }
        else if (finalPayload is List<Modality> modalities)
        {
            finalResult.Output = ProcessModalityList(modalities);
        }
        else
        {
            finalResult.Output = ProcessDefaultOutput(finalPayload);
        }

        if (context.IsBranch && !string.IsNullOrEmpty(context.BranchSourceMessageId))
        {
            await _hubContext.Clients.Client(context.ConnectionId).SendAsync("ReceiveInPlaceUpdate", context.BranchSourceMessageId, finalResult.Output);
            finalResult.Output = null;
        }

        return finalResult;
    }

    // === NEW METHOD (UNCHANGED FROM ORIGINAL) ===
    /// <summary>
    /// Processes the output of the ChatTool into a standard Conversation object.
    /// </summary>
    private Conversation ProcessChatResponseOld(ChatAgentResponse chatResponse)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = chatResponse.ResponseText });
        return conversation;
    }

    private async Task<Conversation> ProcessRichAgentResultOld(RichAgentResult richResult)
    {
        if (richResult.MainOutput is List<object> dashboardComponents)
        {
            return ProcessDashboardComponentsOld(dashboardComponents);
        }

        var conversation = _outputSelectorAgent.GenerateConversationFromResult(richResult);

        var sqlResultForPayload = richResult.MainOutput as SqlGenerationResult;
        if (sqlResultForPayload?.QueryResult != null && !string.IsNullOrEmpty(sqlResultForPayload.Sql))
        {
            var tableModality = conversation.Modalities.FirstOrDefault(m => m.Type == "table");
            if (tableModality != null)
            {
                tableModality.Data = new Valuepulse.Backend.Agents.Pipeline.TableDataPayload((QueryModel)sqlResultForPayload.QueryResult, sqlResultForPayload.Sql);
            }
        }

        return conversation;
    }

    private Conversation ProcessDashboardComponentsOld(List<object> components)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.Add(new Modality { Type = "html", Data = "Here is the dashboard you requested:" });
        conversation.Modalities.Add(new Modality { Type = "dashboard", Data = components });
        return conversation;
    }

    private Conversation ProcessModalityList(List<Modality> modalities)
    {
        var conversation = new Conversation { Type = "response" };
        conversation.Modalities.AddRange(modalities);
        return conversation;
    }

    private Conversation ProcessDefaultOutputOld(object output)
    {
        var conversation = new Conversation { Type = "response", Modalities = new List<Modality>() };
        if (output is List<SuggestedAction> suggestions)
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = "Here are some suggestions:" });
            conversation.Modalities.Add(new Modality { Type = "suggestions", Data = suggestions });
        }
        else
        {
            conversation.Modalities.Add(new Modality { Type = "html", Data = output?.ToString() ?? "No output available." });
        }
        return conversation;
    }
}