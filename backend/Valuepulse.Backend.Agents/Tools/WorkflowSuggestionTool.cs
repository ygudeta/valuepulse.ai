using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    
    public class WorkflowSuggestion
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string Payload { get; set; }
    }

    public class WorkflowSuggestionTool : ITool
    {
        public string Name => "workflow_suggestion_tool";
        public string Description => "Generates high-level analytical workflow suggestions based on a rich business glossary for a dataset.";
        public string GetParametersSchema() => @"{ ""glossary"": ""The complete business glossary for the dataset in Markdown format."" }";

        private readonly OpenAIService _openAIService;

        public WorkflowSuggestionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("glossary", out var glossaryObject) || !(glossaryObject is string glossary) || string.IsNullOrWhiteSpace(glossary))
            {
                return new List<WorkflowSuggestion>();
            }

            var prompt = BuildPromptForWorkflowGeneration(glossary);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("workflow-suggestion-tool", "Workflow Suggestion Tool", "tier2"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var suggestions = JsonSerializer.Deserialize<List<WorkflowSuggestion>>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return suggestions ?? new List<WorkflowSuggestion>();
            }
            catch (JsonException ex)
            {
                // Log the exception for debugging purposes.
                Console.WriteLine($"Error deserializing workflow suggestions: {ex.Message}");
                return new List<WorkflowSuggestion>(); // Return empty list on failure
            }
        }

        private string BuildPromptForWorkflowGeneration(string glossary)
        {
            return $@"
                You are a Principal Data Strategist. Your task is to review a business glossary for a dataset and propose exactly 3 high-impact analytical workflows for a business user. You must suggest strategic actions, not just simple metrics.

                # Business Glossary
                ```markdown
                {glossary}
                ```

                # Your Task
                1.  Thoroughly analyze the provided business glossary, paying attention to the definition, use cases, key attributes (metrics and dimensions), and business rules.
                2.  Generate exactly 3 distinct and actionable workflow suggestions that a business analyst could perform using this data.
                3.  Each suggestion must be strategic. For example, instead of ""Show sales by region,"" suggest ""Analyze Regional Performance to identify top markets and growth opportunities.""
                4.  Your entire response must be a single, well-formed JSON array of objects. Each object must contain three keys: ""title"", ""description"", and ""payload"". The ""payload"" must be a clear, natural language prompt that a user would type to start the analysis.

                # Example JSON Output
                ```json
                [
                  {{
                    ""title"": ""Customer Segmentation Analysis"",
                    ""description"": ""Group customers into segments like 'High-Value' or 'At-Risk' to tailor marketing campaigns."",
                    ""payload"": ""Segment customers based on their total purchase amount and last order date.""
                  }},
                  {{
                    ""title"": ""Identify Top-Performing Products"",
                    ""description"": ""Analyze product sales to optimize inventory and focus marketing efforts on key items."",
                    ""payload"": ""List the top 10 products by total revenue for the last quarter.""
                  }},
                  {{
                    ""title"": ""Analyze Regional Performance"",
                    ""description"": ""Compare sales metrics across different regions to identify top-performing areas and opportunities for growth."",
                    ""payload"": ""Compare total sales and average order value between all available regions.""
                  }}
                ]
                ```";
        }

        // Re-using the helper from SuggestionTool for consistency
        private static class LlmJsonHelper
        {
            public static string ExtractJsonBlock(string text)
            {
                var startIndex = text.IndexOf("```json");
                if (startIndex != -1)
                {
                    startIndex += 7; // Move past "```json"
                    var endIndex = text.LastIndexOf("```");
                    if (endIndex > startIndex)
                    {
                        return text.Substring(startIndex, endIndex - startIndex).Trim();
                    }
                }
                var firstBrace = text.IndexOf('['); // Suggestions are a JSON array
                var lastBrace = text.LastIndexOf(']');
                if (firstBrace != -1 && lastBrace > firstBrace)
                {
                    return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
                }
                return text; // Fallback
            }
        }
    }
}