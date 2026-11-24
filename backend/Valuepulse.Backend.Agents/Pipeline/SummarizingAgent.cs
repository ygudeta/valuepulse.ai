using System.Text;
using System.Text.Json;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Pipeline
{
 
    public class SummarizingAgent : IAgentCommand
    {
        private readonly OpenAIService _openAIService;

        public SummarizingAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public string Name => "SummarizingAgent";

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var summaryPrompt = BuildPromptFromSteps(context.Steps);
            var summary = await _openAIService.GetChatCompletionAsync(summaryPrompt, context.AiFor("summarizing-agent", "Summarizing Agent", "tier2"));

            return new OrchestrationResult
            {
                Output = summary,
                ShouldTerminate = false
            };
        }

        private string BuildPromptFromSteps(List<AgentStepResult> steps)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are a summarization assistant. Your task is to produce a concise summary of a user's multi-step interaction with an AI system.");
            sb.AppendLine("Summarize the following steps in clear natural language:");

            foreach (var step in steps)
            {
                sb.AppendLine($"Step: {step.AgentName}");
                sb.AppendLine($"Output: {Sanitize(step.Output)}\n");
            }

            sb.AppendLine("\nSummary:");
            return sb.ToString();
        }

        private string Sanitize(object output)
        {
            if (output == null) return "(no output)";

            if (output is string str) return str;

            try
            {
                return JsonSerializer.Serialize(output);
            }
            catch
            {
                return output.ToString() ?? "(unserializable output)";
            }
        }
    }

}
