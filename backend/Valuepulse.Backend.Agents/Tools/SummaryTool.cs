 
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    public class SummaryTool : ITool
    {
        public string Name => "summary_tool";
        public string Description => "Generates a concise title and a descriptive note for a conversation based on the initial interaction.";
        public string GetParametersSchema() => @"{ ""user_message"": ""The user's first message."", ""assistant_response"": ""The assistant's first response."" }";

        private readonly OpenAIService _openAIService;

        public SummaryTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userMessage = parameters["user_message"]?.ToString();
            var assistantResponse = parameters["assistant_response"]?.ToString();

            if (string.IsNullOrWhiteSpace(userMessage) || string.IsNullOrWhiteSpace(assistantResponse))
            {
                return new SummaryResult { Name = "New Chat Session", Note = "No initial interaction to summarize." };
            }

            var prompt = BuildSummaryPrompt(userMessage, assistantResponse);
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "summary-tool",
                ComponentName = "Summary Tool",
                TierKey = "tier3"
            });

            try
            {
                var jsonContent = ExtractJsonBlock(rawResponse);
                var result = JsonSerializer.Deserialize<SummaryResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return result ?? new SummaryResult { Name = "Chat Summary", Note = rawResponse };
            }
            catch (Exception)
            {
                return new SummaryResult { Name = userMessage.Substring(0, Math.Min(userMessage.Length, 80)), Note = "Failed to generate a detailed summary." };
            }
        }

        private string BuildSummaryPrompt(string userMessage, string assistantResponse)
        {
            return $@"
                You are a summarization expert. Your task is to create a short, descriptive title and a slightly more detailed note for a conversation based on its first interaction.

                # Conversation Start
                ## User
                ""{userMessage}""

                ## Assistant
                ""{assistantResponse}""

                # Your Task
                Analyze the interaction and generate a JSON object with two fields:
                1.  `name`: A concise, meaningful title, like a document name (max 10 words).
                2.  `note`: A one or two-sentence description that provides more context about the conversation's purpose.

                # Response Format
                Output ONLY a single JSON object. Do not add any other text.
                ```json
                {{
                  ""name"": ""Analysis of European Sales Data"",
                  ""note"": ""A conversation started to investigate sales performance and trends across different European regions for top-selling products.""
                }}
                ```";
        }

        private static string ExtractJsonBlock(string text)
        {
            var firstBrace = text.IndexOf('{');
            var lastBrace = text.LastIndexOf('}');
            if (firstBrace != -1 && lastBrace > firstBrace)
            {
                return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
            }
            return text;
        }
    }

    public class SummaryResult
    {
        public string Name { get; set; }
        public string Note { get; set; }
    }
}
 