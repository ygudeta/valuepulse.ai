using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    // This class remains the same
    public class KpiSuggestion
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string Payload { get; set; }
    }

   
    public class KpiGenerationResult
    {
        public string Summary { get; set; }
        public List<KpiSuggestion> Suggestions { get; set; }
    }


    public class KpiSuggestionTool : ITool
    {
        public string Name => "kpi_suggestion_tool";
        public string Description => "Generates high-impact KPI (Key Performance Indicator) suggestions and a summary description based on a rich business glossary for a dataset.";
        public string GetParametersSchema() => @"{ ""glossary"": ""The complete business glossary for the dataset in Markdown format."" }";

        private readonly OpenAIService _openAIService;

        public KpiSuggestionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("glossary", out var glossaryObject) || !(glossaryObject is string glossary) || string.IsNullOrWhiteSpace(glossary))
            {
                // Return an empty result object on failure
                return new KpiGenerationResult { Summary = string.Empty, Suggestions = new List<KpiSuggestion>() };
            }

            var prompt = BuildPromptForKpiGeneration(glossary);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("kpi-suggestion-tool", "Kpi Suggestion Tool", "tier3"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var result = JsonSerializer.Deserialize<KpiGenerationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return result ?? new KpiGenerationResult { Summary = string.Empty, Suggestions = new List<KpiSuggestion>() };
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"Error deserializing KPI suggestions: {ex.Message}");
                return new KpiGenerationResult { Summary = string.Empty, Suggestions = new List<KpiSuggestion>() }; // Return empty object on failure
            }
        }


        private string BuildPromptForKpiGeneration(string glossary)
        {
            return $@"
                You are a Principal Data Strategist. Your task is to review a business glossary for a dataset and propose high-impact Key Performance Indicators (KPIs) for a business user.

                # Business Glossary
                ```markdown
                {glossary}
                ```

                # Your Task
                1.  First, write a concise, one-paragraph summary of the dataset's business purpose based on the glossary. This summary will serve as an introduction for a business analyst.
                2.  Next, generate exactly 3 distinct and actionable KPI suggestions that an analyst could immediately calculate or visualize with this data.
                3.  Each suggestion must be a specific KPI. For example, instead of ""Analyze employee tenure,"" suggest ""Calculate the average tenure for active employees.""
                4.  Your entire response must be a single, well-formed JSON object. This object must contain two keys: ""summary"" (containing your introductory paragraph) and ""suggestions"" (containing a JSON array of the KPI objects).
                5.  Each object in the ""suggestions"" array must contain three keys: ""title"", ""description"", and ""payload"". The ""payload"" must be a clear, natural language prompt a user would type to generate the KPI.

                # Example JSON Output
                ```json
                {{
                  ""summary"": ""This dataset provides a comprehensive overview of the company's workforce, detailing employee demographics, compensation, and departmental structure. It is designed to support HR analytics and strategic workforce planning."",
                  ""suggestions"": [
                    {{
                      ""title"": ""Employee Headcount by Department"",
                      ""description"": ""Count the total number of employees within each department to understand workforce distribution."",
                      ""payload"": ""Show me the headcount for each department.""
                    }},
                    {{
                      ""title"": ""Average Base Salary by Country"",
                      ""description"": ""Compare the average base salary across different countries to identify regional compensation trends."",
                      ""payload"": ""What is the average base salary for employees in each country?""
                    }},
                    {{
                      ""title"": ""Average Employee Tenure"",
                      ""description"": ""Calculate the average length of service for active employees to assess workforce stability and experience."",
                      ""payload"": ""Calculate the average tenure of all active employees.""
                    }}
                  ]
                }}
                ```";
        }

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
                // Fallback for responses that might not use markdown code fences
                var firstBrace = text.IndexOf('{');
                var lastBrace = text.LastIndexOf('}');
                if (firstBrace != -1 && lastBrace > firstBrace)
                {
                    return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
                }
                return text;
            }
        }
    }
}