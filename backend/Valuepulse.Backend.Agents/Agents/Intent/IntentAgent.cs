using System;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Agents.Intent
{
    public enum Intent
    {
        DataAnalysis,
        SchemaExploration,
        GeneralChat,
        DataInvestigation,
        DrillDown,
        TechnicalQnA,       // <--- ADDED
        Unknown
    }

    public class IntentAgentResponse
    {
        public Intent Intent { get; set; }
        public double Confidence { get; set; }
        public string Reasoning { get; set; }
    }

    public class IntentAgent
    {
        private readonly OpenAIService _openAIService;

        public IntentAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<IntentAgentResponse> DetermineIntentAsync(OrchestrationContext context)
        {
            // 1. LLM Classification
            var prompt = BuildIntentPrompt(context);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "intent-agent",
                ComponentName = "Intent Agent",
                TierKey = "tier2"
            });

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                using var doc = JsonDocument.Parse(jsonContent);
                var root = doc.RootElement;

                var intentString = root.GetProperty("intent").GetString();
                var reasoning = root.GetProperty("reasoning").GetString();
                var confidence = root.GetProperty("confidence").GetDouble();

                if (Enum.TryParse<Intent>(intentString, true, out var parsedIntent))
                {
                    return new IntentAgentResponse
                    {
                        Intent = parsedIntent,
                        Reasoning = reasoning,
                        Confidence = confidence
                    };
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error parsing intent: {ex.Message}");
            }

            return new IntentAgentResponse
            {
                Intent = Intent.Unknown,
                Confidence = 1.0,
                Reasoning = "Could not reliably determine intent."
            };
        }

        private string BuildIntentPrompt(OrchestrationContext context)
        {
            var schemaSummary = context.SemanticViews != null && context.SemanticViews.Any()
                ? string.Join(", ", context.SemanticViews.Select(v => v.TableId))
                : "No specific schema loaded.";

            var history = context.ConversationHistory != null
                ? string.Join("\n", context.ConversationHistory.Select(h => $"{h.Role}: {h.Content}"))
                : "";

            return $@"
                You are an Intent Classification Agent. Analyze the User Message and classify it into one of the defined Intents.

                # Intents Definitions
                1. **`TechnicalQnA`**: 
                   - The user asks about **Definitions** (""What is Gross Profit?""), **Logic** (""How is churn calculated?""), or **Structure**.
                   - The user asks to **Generate Code** (""Write me a SQL query"") without explicitly asking to execute it immediately.
                
                2. **`DataAnalysis`**:
                   - The user wants to SEE data, execute a query, or visualize something.
                   - Keywords: ""Show me..."", ""Rank top..."", ""Plot..."", ""Calculate total..."".
                   - Any question whose answer is a VALUE stored in the data is DataAnalysis, even when phrased as
                     ""Name..."", ""Who is..."", ""Which..."", ""What is the <attribute> of <a specific record>..."", ""Is it true that..."",
                     e.g. ""Name the superhero otherwise known as Charles Chandler"", ""What is the eye colour of X?"".
                     TechnicalQnA is only for questions about meaning, formulas or structure, never about a record's values.

                3. **`DataInvestigation`**: 
                   - The user asks ""Why"" regarding a specific data point or anomaly.

                4. **`DrillDown`**: 
                   - The user wants to filter/breakdown the *currently displayed* data.

                5. **`SchemaExploration`**: 
                   - Very generic requests like ""List all tables"".

                6. **`GeneralChat`**: 
                   - Greetings, thanks, or small talk.

                # Context
                - Visible Tables: {schemaSummary}
                - Recent History:
                {history}

                # User Message
                ""{context.Message}""

                # Output
                Return JSON ONLY.
                {{
                  ""intent"": ""(One of: TechnicalQnA, DataAnalysis, DataInvestigation, DrillDown, SchemaExploration, GeneralChat)"",
                  ""reasoning"": ""Brief justification"",
                  ""confidence"": 0.95
                }}";
        }
    }
}