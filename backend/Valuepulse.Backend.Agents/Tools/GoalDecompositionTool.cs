using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    public class GoalDecompositionTool : ITool
    {
        public string Name => "goal_decomposition_tool";
        public string Description => "Breaks down a high-level analytical goal (e.g., 'understand churn') into a logical, step-by-step plan of smaller questions.";
        public string GetParametersSchema() => @"{ ""user_goal"": ""The user's high-level analytical goal."" }";

        private readonly OpenAIService _openAIService;

        public GoalDecompositionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userGoal = parameters["user_goal"]?.ToString();
            if (string.IsNullOrWhiteSpace(userGoal))
            {
                throw new ArgumentException("The 'user_goal' parameter is required.");
            }

            var schemaContext = SemanticModelMapper.ToSemanticModel(context.ScopedMetadata);
            var prompt = BuildDecompositionPrompt(userGoal, schemaContext);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("goal-decomposition-tool", "Goal Decomposition Tool", "tier1"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var plan = JsonSerializer.Deserialize<DecomposedPlan>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return plan ?? new DecomposedPlan { Summary = "Could not break down the goal. Please try a more specific request." };
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"Error parsing decomposed plan: {ex.Message}");
                return new DecomposedPlan { Summary = $"I can help with '{userGoal}', but I need a more specific starting point. What is the first question you want to ask?" };
            }
        }

        private string BuildDecompositionPrompt(string userGoal, string schemaContext)
        {
            return $@"
                You are an expert data analyst. A user has a high-level goal. Your task is to break this goal down into a logical, step-by-step analysis plan that a human would follow. Each step should be a clear, actionable question that can likely be answered with a single SQL query.

                # Database Schema
                {schemaContext}

                # User's Goal
                ""{userGoal}""

                # Your Task
                1.  Analyze the user's goal in the context of the available database schema.
                2.  Create a logical sequence of 3-5 analytical questions that build upon each other to achieve the overall goal.
                3.  Start with high-level summary questions and move towards more detailed or segmented questions.
                4.  Provide a brief introductory summary of your proposed plan.
                5.  Return your response as a single JSON object.

                # Response Format
                ```json
                {{
                  ""summary"": ""To help you understand customer churn, I suggest we first calculate the overall rate, then identify the characteristics of churned customers."",
                  ""steps"": [
                    ""What is the overall monthly churn rate over the last 12 months?"",
                    ""What is the average customer tenure for customers who have churned?"",
                    ""Compare the product usage of churned vs. active customers in their final month."",
                    ""What marketing channel brought in the customers with the highest churn rate?""
                  ]
                }}
                ```";
        }
    }

    public class DecomposedPlan
    {
        public string Summary { get; set; }
        public List<string> Steps { get; set; } = new List<string>();
    }
}