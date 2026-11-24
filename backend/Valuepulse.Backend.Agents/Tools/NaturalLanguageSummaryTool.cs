using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class NaturalLanguageSummaryTool : ITool
    {
        public string Name => "natural_language_summary_tool";
        public string Description => "Generates a rich, narrative text summary of the key insights from a structured query result.";
        public string GetParametersSchema() => @"{ ""query_result"": ""The QueryModel object to be summarized."" }";

        private readonly OpenAIService _openAIService;

        public NaturalLanguageSummaryTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("query_result", out var queryResultObj) || !(queryResultObj is QueryModel queryResult))
            {
                if (queryResultObj is QueryModel directResults)
                {
                    queryResult = directResults;
                }
                else if (queryResultObj is System.Text.Json.JsonElement jsonElement)
                {
                    queryResult = JsonSerializer.Deserialize<QueryModel>(jsonElement.GetRawText());
                }
                else
                {
                    throw new ArgumentException("The 'query_result' parameter is missing or of the wrong type.");
                }
            }

            if (queryResult?.Success != true || queryResult.Output?.Rows?.Data == null || !queryResult.Output.Rows.Data.Any())
            {
                return "The query returned no data to summarize.";
            }

            // Prepare a sample of the data for the LLM
            var sampleData = queryResult.Output.Rows.Data.Take(20);
            var sampleJson = JsonSerializer.Serialize(new
            {
                columns = queryResult.Output.Columns.Data.Select(c => c.Name),
                rows = sampleData
            });

            var prompt = BuildSummaryPrompt(context.Message, sampleJson);
            var summary = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("natural-language-summary-tool", "Natural Language Summary Tool", "tier2"));

            return summary;
        }

        private string BuildSummaryPrompt(string originalUserRequest, string sampleJson)
        {
            return $@"
                You are a data analyst summarizing query results for a business user.
                The user's original request was: ""{originalUserRequest}"".

                Here is a sample of the data returned by the query:
                ```json
                {sampleJson}
                ```

                # Your Task
                1.  Analyze the data sample in the context of the user's original request.
                2.  Write a brief, insightful, and business-friendly paragraph (2-3 sentences) summarizing the key findings.
                3.  Focus on the most important trends, totals, comparisons, or outliers. Do NOT simply list the data.
                4.  Your tone should be helpful and professional. Do not output any other text, just the summary paragraph.
                
                # Example Output
                The data shows that the 'Electronics' category is the highest performer, generating over $2.5M in revenue, which accounts for 45% of the total. While 'Home Goods' has many transactions, its average order value is significantly lower.
            ";
        }
    }
}