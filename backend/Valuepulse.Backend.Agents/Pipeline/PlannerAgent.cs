using System.Text;
using System.Text.Json;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace Valuepulse.Backend.Agents.Pipeline
{
    namespace Valuepulse.Backend.Agents.Agents.Planner
    {
        public class PlannerAgent
        {
            private readonly OpenAIService _openAIService;

            public PlannerAgent(OpenAIService openAIService)
            {
                _openAIService = openAIService;
            }

            public async Task<List<PlanStep>> CreatePlanAsync(OrchestrationContext context, List<ITool> availableTools)
            {
                var formattedHistory = FormatHistoryForPrompt(context.ConversationHistory);

                var primaryTools = availableTools.ToList();

                var prompt = BuildPlannerPrompt(context.Message, formattedHistory, primaryTools, context);
                var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("planner-agent", "Planner Agent", "tier2"));

                try
                {
                    var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                    var plan = JsonSerializer.Deserialize<List<PlanStep>>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    return plan ?? new List<PlanStep>();
                }
                catch (JsonException ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to parse plan from LLM: {ex.Message}");
                    return new List<PlanStep>
                    {
                        new PlanStep
                        {
                            Id = "fallback_chat",
                            ToolName = "chat_tool",
                            Parameters = new Dictionary<string, object> { { "user_message", context.Message } },
                            Justification = "I'm having trouble creating a plan, so I'll respond conversationally."
                        }
                    };
                }
            }

            public async Task<AgentDecision> GetNextStepAsync(OrchestrationContext context, string scratchpad, List<ITool> availableTools)
            {
                var fullContextForPrompt = BuildFullContext(context, scratchpad);

                // Pass the list of tools to the prompt builder
                var prompt = BuildReActPrompt(context.Message, fullContextForPrompt, availableTools, context);
                var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("planner-agent", "Planner Agent", "tier2"));

                try
                {
                    var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                    var decision = JsonSerializer.Deserialize<AgentDecision>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    return decision ?? throw new JsonException("Deserialized decision is null.");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to parse AgentDecision from LLM: {ex.Message}");
                    return new AgentDecision
                    {
                        Thought = "I encountered a critical error while trying to decide the next step and could not recover. I will ask the user to rephrase.",
                        Action = new ActionStep
                        {
                            ToolName = "final_answer",
                            Parameters = new Dictionary<string, object> { { "answer", "I'm sorry, I'm having trouble processing your request right now. Could you please try rephrasing it?" } }
                        }
                    };
                }
            }

            private string BuildFullContext(OrchestrationContext context, string scratchpad)
            {
                var history = FormatHistoryForPrompt(context.ConversationHistory);

                var sb = new StringBuilder();
                sb.AppendLine("# Conversation History (User and Assistant's final messages)");
                sb.AppendLine(history);
                sb.AppendLine();
                sb.AppendLine("# Agent's Internal Reasoning Scratchpad (Thoughts, Actions, Observations)");
                sb.AppendLine(scratchpad);

                return sb.ToString();
            }

            private string BuildReActPrompt(string userGoal, string fullContext, List<ITool> tools, OrchestrationContext context)
            {
                var toolDescriptions = new StringBuilder();
                // Create a list of names for the 'available_capabilities' parameter
                var analyticalToolNames = new List<string>();

                foreach (var tool in tools)
                {
                    toolDescriptions.AppendLine($"- Tool: `{tool.Name}`");
                    toolDescriptions.AppendLine($"  Description: {tool.Description}");
                    toolDescriptions.AppendLine($"  Parameters: {tool.GetParametersSchema()}");

                    // Identify tools that represent advanced capabilities
                    if (tool.Name.Contains("analysis") || tool.Name.Contains("forecast") || tool.Name.Contains("anomaly"))
                    {
                        analyticalToolNames.Add(tool.Name);
                    }
                }

                toolDescriptions.AppendLine($"- Tool: `final_answer`");
                toolDescriptions.AppendLine($"  Description: Use this as your very last step when you have successfully gathered all the information needed to fully respond to the user's request. It signals that the task is complete.");
                toolDescriptions.AppendLine($"  Parameters: {{ \"answer\": \"Your complete, final, user-facing response.\" }}");

                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

                return $@"You are an expert, action-oriented data analyst agent for a '{dialect}' database. Your job is to achieve the user's request by reasoning and selecting the correct tool for each step.

                        # Full Context
                        This section contains the user conversation and your internal reasoning process. You MUST use this to understand follow-up questions and maintain context.
                        ---
                        {fullContext}
                        ---

                        # Available Tools
                        {toolDescriptions}

                        # Your Task & Instructions
                        1.  **Analyze Context**: Carefully review the 'Full Context' to understand the current state of the task.
                        2.  **Reason**: In the 'thought' field, explain your reasoning for the next step. If the last step failed, explain why and how you will fix it.
                        3.  **Act**: Based on your reasoning, choose a single tool from the 'Available Tools' list to make progress.
                        4.  **Capability Awareness (CRITICAL):** When calling `chat_tool`, you MUST populate its `available_capabilities` parameter. Pass it the list of relevant, advanced tool names: [{string.Join(", ", analyticalToolNames.Select(t => $"'{t}'"))}]. This allows the chat tool to generate intelligent, context-aware responses and suggestions.
                        5.  **Complete the Task**: If you have all the information needed to answer the user, you MUST use the `final_answer` tool.
                         
                        6.  **Termination Rule (CRITICAL):** Tools like `chat_tool` or `natural_language_summary_tool` are for conversational final responses. If the previous step involved executing a data tool (like `sql_execution_tool` or `visualization_tool`) and the user's latest message is a simple acknowledgment (e.g., ""thanks"", ""cool"", ""ok""), you should use `chat_tool` to be polite, and then you MUST use the `final_answer` tool as your very next step to terminate the process. Do not re-run the analysis.
                        
                        7.  **Format Your Response**: You MUST format your response as a single, valid JSON object that strictly follows the schema in the 'RESPONSE FORMAT' section below. Do not add any text before or after the JSON object.

                        # RESPONSE FORMAT
                        Your entire output MUST be a single JSON object with the following structure. Do not deviate.
                        ```json
                        {{
                          ""thought"": ""Your detailed, step-by-step reasoning for the chosen action goes here."",
                          ""action"": {{
                            ""tool_name"": ""The exact name of the tool you are calling from the 'Available Tools' list"",
                            ""parameters"": {{
                              ""parameter_name_1"": ""parameter_value_1"",
                              ""parameter_name_2"": ""parameter_value_2""
                            }}
                          }}
                        }}```";
            }
            private string FormatHistoryForPrompt(List<ChatMessage> history)
            {
                if (history == null || !history.Any()) return "No history yet.\n";

                const int maxHistoryTurns = 5;
                var relevantHistory = history.Skip(Math.Max(0, history.Count - maxHistoryTurns));

                var sb = new StringBuilder();
                foreach (var msg in relevantHistory)
                {
                    sb.AppendLine($"{msg.Role}: {msg.Content}");
                }
                return sb.ToString();
            }

            private string BuildPlannerPrompt(string userGoal, string history, List<ITool> tools, OrchestrationContext context)
            {
                var toolDescriptions = new StringBuilder();
                foreach (var tool in tools)
                {
                    toolDescriptions.AppendLine($"- Tool: `{tool.Name}`");
                    toolDescriptions.AppendLine($"  Description: {tool.Description}");
                    toolDescriptions.AppendLine($"  Parameters: {tool.GetParametersSchema()}");
                }

                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName);

                return $@"
                    You are an expert data analysis planner for a '{dialect}' database. Your job is to create a step-by-step plan to achieve the user's goal.
                    You must respond ONLY with a JSON array of plan steps.

                    # User's Goal
                    ""{userGoal}""

                    # Conversation History
                    {history}

                    # Available Tools
                    {toolDescriptions}

                    # Your Task & Instructions
                    1.  **Analyze Intent:** Determine the user's primary goal.
                    2.  **Select Tools & Chain Them:** Create a logical sequence of tool calls to fulfill the request.
                    3.  **Parameter Hydration:** For each step's `parameters`, use literal values or reference a previous step's output using the format `""@outputs.step_id""`.
                    4.  **Capability Awareness:** When calling `chat_tool`, you MUST populate the `available_capabilities` parameter with a list of relevant analytical tools (like forecasting_tool, anomaly_detection_tool) so it can generate intelligent, context-aware responses and suggestions.
                    5.  **Justification:** The `justification` for each step should be a user-friendly sentence explaining what you are doing.

                    ---
                    ## COMMON PLANNING PATTERNS ##

                    **PATTERN 1: Standard SQL Query & Visualization**
                    - **Chain:** `sql_generation_tool` -> `sql_validation_tool` -> `sql_execution_tool` -> `visualization_tool`

                    **PATTERN 2: Database Exploration**
                    - **Chain:** `exploration_tool` 

                    **PATTERN 3: Conversational Follow-up / Greeting**
                    - **Chain:** `chat_tool` (This tool now handles suggestions internally).
                    ---

                    # Response Format
                    You must output a single, well-formed JSON array of plan steps. Do not add any other text.

                    # Example Plan (User asks: ""Thanks, what about our top products?"")
                    [
                      {{
                        ""id"": ""step1_generate_sql"",
                        ""tool_name"": ""sql_generation_tool"",
                        ""parameters"": {{ ""user_request"": ""what about our top products?"" }},
                        ""justification"": ""First, I'll generate a query to find your top products.""
                      }},
                      {{
                        ""id"": ""step2_execute_sql"",
                        ""tool_name"": ""sql_execution_tool"",
                        ""parameters"": {{ ""sql"": ""@outputs.step1_generate_sql"" }},
                        ""justification"": ""Now, I'll run the query to get the data."",
                        ""depends_on"": [""step1_generate_sql""]
                      }},
                       {{
                        ""id"": ""step3_chat_response"",
                        ""tool_name"": ""chat_tool"",
                        ""parameters"": {{
                            ""user_message"": ""what about our top products?"",
                            ""last_action_summary"": ""Displayed a chart of the top products"",
                            ""available_capabilities"": [""comparative_analysis_tool"", ""anomaly_detection_tool""]
                        }},
                        ""justification"": ""I will now provide a summary and some suggestions for what to explore next."",
                        ""depends_on"": [""step2_execute_sql""]
                      }}
                    ]
                    ";
            }
        }
    }
}