using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    public class AmbiguityResolutionTool : ITool
    {
        public string Name => "ambiguity_resolution_tool";
        public string Description => "When a user's request is vague, this tool formulates clarifying questions based on the database schema.";
        public string GetParametersSchema() => @"{ ""user_request"": ""The original, ambiguous user request."" }";

        private readonly OpenAIService _openAIService;

        public AmbiguityResolutionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters["user_request"]?.ToString();
            if (string.IsNullOrWhiteSpace(userRequest))
            {
                throw new ArgumentException("The 'user_request' parameter is required.");
            }

            var schemaContext = SemanticModelMapper.ToSemanticModel(context.ScopedMetadata);
            var prompt = BuildClarificationPrompt(userRequest, schemaContext);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("ambiguity-resolution-tool", "Ambiguity Resolution Tool", "tier2"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var suggestions = JsonSerializer.Deserialize<List<string>>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new ClarificationRequest
                {
                    Question = "To ensure I get the right data for you, could you please clarify your request? For example, are you interested in one of these questions?",
                    Suggestions = suggestions ?? new List<string>()
                };
            }
            catch (Exception ex)
            {
                // Fallback in case of parsing error
                Console.WriteLine($"Error parsing clarification suggestions: {ex.Message}");
                return new ClarificationRequest { Question = "I'm having trouble understanding the specifics of your request. Could you please rephrase it?" };
            }
        }

        private string BuildClarificationPrompt(string userRequest, string schemaContext)
        {
            return $@"
                You are a data analysis assistant. Your task is to resolve ambiguity in a user's request by offering specific, actionable questions they could ask instead, based on the provided database schema.

                # Database Schema
                {schemaContext}

                # Ambiguous User Request
                ""{userRequest}""

                # Your Task
                1. Analyze the user's request and identify the ambiguous term(s) (e.g., 'performance', 'activity', 'sales').
                2. Look at the database schema to find concrete columns that could represent different interpretations of the ambiguous term.
                3. Formulate 3-4 clear, distinct, and business-friendly questions that represent these different interpretations.
                4. The questions should be self-contained and ready for a user to click.
                5. Output ONLY a single JSON array of strings, where each string is a suggested question. Do not add any other text.

                # Example
                ## User Request: ""analyze customer performance""
                ## Schema: Contains tables `customers` (with signup_date) and `orders` (with order_total, order_date).
                ## Expected Output:
                ```json
                [
                  ""What is the total order value per customer?"",
                  ""How many orders has each customer placed?"",
                  ""Show the most recent order date for each customer"",
                  ""What is the average time between a customer's signup and their first order?""
                ]
                ```";
        }
    }

    public class ClarificationRequest
    {
        public string Question { get; set; }
        public List<string> Suggestions { get; set; } = new List<string>();
    }
}