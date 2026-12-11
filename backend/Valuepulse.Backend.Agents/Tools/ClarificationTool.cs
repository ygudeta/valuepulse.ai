using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Connectors.AI;

namespace Valuepulse.Backend.Agents.Tools
{
    /// <summary>
    /// Called when SQL generation/execution exhausts its retries. Instead of surfacing the
    /// failed SQL/errors, it produces a friendly clarifying message plus clickable
    /// alternative questions grounded in the available schema.
    /// Returns a <see cref="RichAgentResult"/> so the existing response mapper renders it.
    /// </summary>
    public class ClarificationTool : ITool
    {
        public string Name => "clarification_tool";
        public string Description => "Generates a friendly clarification prompt and alternative questions when a query cannot be built.";
        public string GetParametersSchema() => @"{ ""user_request"": ""The original user message."", ""errors"": ""Recent failure reasons."", ""schema_context"": ""Available schema/semantic context."" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<ClarificationTool> _logger;

        public ClarificationTool(OpenAIService openAIService, ILogger<ClarificationTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var userRequest = parameters.TryGetValue("user_request", out var ur) ? ur?.ToString() : string.Empty;
            var errors = parameters.TryGetValue("errors", out var er) ? er?.ToString() : string.Empty;
            var schemaContext = parameters.TryGetValue("schema_context", out var sc) ? sc?.ToString() : string.Empty;

            try
            {
                var response = await GetClarificationFromLlmAsync(userRequest, errors, schemaContext);
                return BuildRichResult(response);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ClarificationTool fell back to default message.");
                return FallbackResult();
            }
        }

        private async Task<ClarificationResponse> GetClarificationFromLlmAsync(
            string userRequest, string errors, string schemaContext)
        {
            var prompt = BuildPrompt(userRequest, errors, schemaContext);
            var raw = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "clarification-tool", ComponentName = "Clarification Tool", TierKey = "tier2" });

            try
            {
                var json = ExtractJson(raw);
                return JsonSerializer.Deserialize<ClarificationResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                       ?? new ClarificationResponse();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ClarificationTool failed to parse LLM JSON; falling back.");
                return new ClarificationResponse();
            }
        }

        private static string BuildPrompt(string userRequest, string errors, string schemaContext)
        {
            return $@"
                You are a friendly, approachable data analyst assistant.
                The user asked a question that could NOT be turned into a valid query after several attempts.

                # USER QUESTION
                ""{userRequest}""

                # WHAT WENT WRONG (recent failure reasons — for your understanding only, never expose these verbatim)
                {errors}

                # AVAILABLE SCHEMA (measures / dimensions / datasets)
                {schemaContext}

                # YOUR TASK
                1. ""summary"": 2-3 short, warm sentences.
                   - Speak in first person (""I"").
                   - Acknowledge the trouble gently, without blaming the user.
                   - NEVER mention SQL, databases, schemas, columns, or technical errors.
                   - Invite them to rephrase or pick one of the suggestions.
                2. ""questions"": 3-4 better, more specific alternative questions the user could ask.
                   - Each must be a complete, natural-language question.
                   - Ground them in the AVAILABLE SCHEMA above (use real measures/dimensions/datasets).
                   - Cover the most likely intents implied by the original question.

                # RESPONSE FORMAT (JSON ONLY, no markdown fences)
                {{
                  ""summary"": ""I had a little trouble with that one. Could you tell me a bit more about what you'd like to see? Here are a few directions that might help:"",
                  ""questions"": [
                    ""..."",
                    ""...""
                  ]
                }}";
        }

        private static RichAgentResult BuildRichResult(ClarificationResponse response)
        {
            var summary = string.IsNullOrWhiteSpace(response.Summary)
                ? "I had a little trouble with that one. Could you rephrase it, or try one of the suggestions below?"
                : response.Summary;

            var questions = (response.Questions ?? new List<string>())
                .Where(q => !string.IsNullOrWhiteSpace(q))
                .Select(q => q.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();

            var result = new RichAgentResult { Summary = summary };

            if (questions.Any())
            {
                result.ComplexSuggestions.Add(new FormatButtonsDto
                {
                    Title = "Try asking",
                    Data = questions.Select(q => new FormatButtonsDto.ButtonItem
                    {
                        Html = q,
                        Action = new ResponseActionDto { Prompt = q, Type = "followup" }
                    }).ToList()
                });
            }

            return result;
        }

        private static RichAgentResult FallbackResult() =>
            new RichAgentResult
            {
                Summary = "I had a little trouble with that one. Could you rephrase it or be a bit more specific about the metric, dimension, or time range you're interested in?"
            };

        private static string ExtractJson(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "{}";
            var startIndex = text.IndexOf("```json");
            if (startIndex != -1)
            {
                startIndex += 7;
                var endIndex = text.LastIndexOf("```");
                if (endIndex > startIndex) return text.Substring(startIndex, endIndex - startIndex).Trim();
            }
            var firstBrace = text.IndexOf('{');
            var lastBrace = text.LastIndexOf('}');
            if (firstBrace != -1 && lastBrace > firstBrace)
                return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
            return text.Trim();
        }

        private class ClarificationResponse
        {
            public string Summary { get; set; }
            public List<string> Questions { get; set; } = new();
        }
    }
}
