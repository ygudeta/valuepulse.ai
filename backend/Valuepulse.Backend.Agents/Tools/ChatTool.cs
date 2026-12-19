using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.API.Hubs.Mapper; // Required for Semantic mapping
using ValuePulse.Backend.Models.Graph.DTO; // Required for DTOs

namespace Valuepulse.Backend.Agents.Tools
{
    public class ChatTool : ITool
    {
        public string Name => "chat_tool";
        public string Description => "A general-purpose tool for conversational responses and generating suggestions. Use for greetings, follow-ups, or when no other tool is appropriate. It produces both the text response and suggestions for the next step.";
        public string GetParametersSchema() => @"{ ""user_message"": ""The original message from the user."", ""last_action_summary"": ""(Optional) A brief summary of the last action the agent performed."", ""available_capabilities"": ""(Optional) A list of advanced tool names."" }";

        private readonly OpenAIService _openAIService;

        public ChatTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // 1. PREPARE SEMANTIC CONTEXT (Aligns with SqlGenerationTool & SuggestionTool)
            var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
            if (context.SemanticViews != null && context.SemanticViews.Any())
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

            // Generate the YAML representation (Measures, Dimensions, Joins)
            var semanticContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets);
            semanticContext += SemanticModelMapper.SourceDetailsBlock(context.ScopedMetadata);

            // 2. BUILD PROMPT
            var prompt = BuildChatPrompt(parameters, context, semanticContext);

            // 3. EXECUTE LLM
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "chat-tool",
                ComponentName = "Chat Tool",
                TierKey = "tier2"
            });

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);

                // Parse into an internal intermediate DTO to handle the LLM's string output
                var internalResponse = JsonSerializer.Deserialize<LlmResponseDto>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                // 4. MAP TO DEPENDENCY STRUCTURE (SuggestedAction)
                // We map the simple strings from the LLM into the required SuggestedAction objects.
                var finalResponse = new ChatAgentResponse
                {
                    ResponseText = internalResponse?.ResponseText ?? "I'm sorry, I had trouble generating a response. Could you try again?",
                    Suggestions = internalResponse?.Suggestions?.Select(s => new SuggestedAction
                    {
                        DisplayText = s,
                        Payload = s // The payload is usually the follow-up question itself
                    }).ToList() ?? new List<SuggestedAction>()
                };

                return finalResponse;
            }
            catch (JsonException)
            {
                // Fallback: Return raw text with empty suggestions
                return new ChatAgentResponse
                {
                    ResponseText = rawResponse,
                    Suggestions = new List<SuggestedAction>()
                };
            }
        }

        private string BuildChatPrompt(Dictionary<string, object> parameters, OrchestrationContext context, string semanticContext)
        {
            parameters.TryGetValue("last_action_summary", out var lastActionSummary);
            parameters.TryGetValue("available_capabilities", out var capabilitiesObj);

            // Extract capabilities list
            var capabilities = new List<string>();
            if (capabilitiesObj is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Array)
            {
                capabilities = JsonSerializer.Deserialize<List<string>>(jsonElement.GetRawText()) ?? new List<string>();
            }
            else if (capabilitiesObj is List<string> list)
            {
                capabilities = list;
            }

            var situationalContext = lastActionSummary?.ToString() ?? GetSituationalContext(context);

            var capabilitiesInstruction = capabilities.Any()
                ? $"The user has access to these advanced tools: [{string.Join(", ", capabilities)}]. If relevant, include at least one suggestion that triggers these (e.g., 'Forecast sales' or 'Detect anomalies')."
                : "";

            return $@"
                You are a professional and insightful data assistant. Your role is to generate a conversational response and a list of helpful next-step suggestions.

                # Semantic Data Model (Measures & Dimensions)
                You must use the terminology defined below (Friendly Names, Measures, Dimensions) for any data-related suggestions.
                {semanticContext}

                # Situational Context
                {situationalContext}

                # User's Latest Message
                ""{context.Message}""

                # Your Task
                1.  **Response Text:** Generate a brief, friendly, and helpful response that directly acknowledges the user's input.
                
                2.  **Suggestions:** Generate 3-4 relevant, actionable questions for the user to click.
                    - **CONSTRAINT:** You DO NOT have access to specific data rows right now. 
                    - **STRICT RULE:** Do NOT guess specific values (e.g., do not suggest ""Show me Tesla sales"" unless you are 100% sure 'Tesla' exists). 
                    - **INSTEAD:** Suggest Structural Queries using the Semantic Model (e.g., ""Show Total Sales by Customer"" or ""Top 10 Products by Revenue"").
                    - {capabilitiesInstruction}

                # Response Format
                Output ONLY a single JSON object. Do not add any other text.
                ```json
                {{
                  ""responseText"": ""Hello! I can help you analyze your Sales and Inventory data. What would you like to start with?"",
                  ""suggestions"": [
                    ""Show Total Sales by Region"",
                    ""What are the Top 10 Products?"",
                    ""Analyze Revenue trends over time""
                  ]
                }}
                ```";
        }

        private string GetSituationalContext(OrchestrationContext context)
        {
            if (context.ConversationHistory == null || context.ConversationHistory.Count <= 1)
                return "Start of conversation. The user has just connected. Introduce the available data briefly.";

            if (!string.IsNullOrEmpty(context.SqlState?.LastExecutedSql))
                return "The user was just shown data or a visualization. Acknowledge their message and offer to pivot the analysis (e.g. break down by a different dimension).";

            return "General conversation. Be helpful and guide them back to data analysis.";
        }

        private static class LlmJsonHelper
        {
            public static string ExtractJsonBlock(string text)
            {
                var startIndex = text.IndexOf("```json");
                if (startIndex != -1)
                {
                    startIndex += 7;
                    var endIndex = text.LastIndexOf("```");
                    if (endIndex > startIndex)
                    {
                        return text.Substring(startIndex, endIndex - startIndex).Trim();
                    }
                }
                var firstBrace = text.IndexOf('{');
                var lastBrace = text.LastIndexOf('}');
                if (firstBrace != -1 && lastBrace > firstBrace)
                {
                    return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
                }
                return text;
            }
        }

        // --- Internal DTO for LLM Parsing (Keeps prompt simple) ---
        private class LlmResponseDto
        {
            public string ResponseText { get; set; }
            public List<string> Suggestions { get; set; } = new();
        }
    }

    // --- Public Response Classes (Satisfies Dependencies) ---

    public class ChatAgentResponse
    {
        public string ResponseText { get; set; }
        public List<SuggestedAction> Suggestions { get; set; } = new();
    }

    public class SuggestedAction
    {
        public string DisplayText { get; set; }
        public string Payload { get; set; }
    }
}