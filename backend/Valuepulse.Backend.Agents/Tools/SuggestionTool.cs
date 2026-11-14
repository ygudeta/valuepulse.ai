 
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.Graph.DTO;

namespace Valuepulse.Backend.Agents.Tools
{

    /// <summary>
    /// A helper class to transport the full suggestion package from the SuggestionTool.
    /// It contains both the narrative summary and the list of pre-formatted UI components.
    /// </summary>
    public class StructuredSuggestionResult
    {
        public string Summary { get; set; }
        public List<FormatCompoundBaseDto> SuggestionComponents { get; set; } = new();
    }
    public class SuggestionTool : ITool
    {
        public string Name => "suggestion_tool";
        public string Description => "Generates insights and actionable next steps based on query results and semantic context.";
        public string GetParametersSchema() => @"{ ""sample_data"": ""(Optional) JSON string of query results."", ""user_request"": ""The original user message."", ""available_capabilities"": ""(Optional) list of tool names."" }";

        private readonly OpenAIService _openAIService;

        public SuggestionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            parameters.TryGetValue("sample_data", out var sampleDataObject);
            var sampleDataJson = sampleDataObject as string;


            parameters.TryGetValue("available_capabilities", out var capabilitiesObj);
            var capabilities = capabilitiesObj switch
            {
                List<string> stringList => stringList,
                JsonElement jsonElement => JsonSerializer.Deserialize<List<string>>(jsonElement.GetRawText()) ?? new List<string>(),
                _ => new List<string>()
            };

            // 1. PREPARE SEMANTIC CONTEXT
            var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
            if (context.SemanticViews != null && context.SemanticViews.Any())
            {
                foreach (var view in context.SemanticViews)
                {
                    // We map profiles again to give the suggestion tool context on what columns are available
                    var physicalTable = context.ScopedMetadata?
                        .FirstOrDefault(m => m.TableVertex.Id == view.TableId || m.TableVertex.Name == view.TableId);

                    viewsWithProfiles.Add(new SemanticViewWithProfilesDto
                    {
                        View = view,
                        Profiles = physicalTable?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList()
                                   ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                    });
                }
            }

            var semanticContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets);

            // 2. GET SUGGESTIONS (With Data Analysis)
            var llmResponse = await GetStructuredSuggestionsFromLlmAsync(context, semanticContext, sampleDataJson, capabilities);

            if (llmResponse?.Suggestions == null || !llmResponse.Suggestions.Any())
            {
                return new StructuredSuggestionResult();
            }

            // 3. DEDUPLICATE against conversation history
            var previousQuestions = context.ConversationHistory
                .Where(h => h.Role == "user")
                .Select(h => h.Content?.ToLowerInvariant()?.Trim())
                .Where(c => !string.IsNullOrEmpty(c))
                .ToHashSet();

            var structuredSuggestions = llmResponse.Suggestions
                .Where(s => !previousQuestions.Contains(s.Description?.ToLowerInvariant()?.Trim()))
                .ToList();

            if (!structuredSuggestions.Any())
            {
                return new StructuredSuggestionResult { Summary = llmResponse.Summary };
            }

            // 4. MAP TO UI COMPONENTS -- adaptive layout based on count
            var suggestionComponents = new List<FormatCompoundBaseDto>();
            int total = structuredSuggestions.Count;

            int cardCount = Math.Min(3, total);
            int buttonCount = Math.Min(2, Math.Max(0, total - cardCount));
            int listCount = Math.Max(0, total - cardCount - buttonCount);

            var cardItems = structuredSuggestions.Take(cardCount).ToList();
            if (cardItems.Any())
            {
                suggestionComponents.Add(new FormatCardsDto
                {
                    Title = "Insights & Next Steps",
                    Symbol = "vp:i-[mdi--menu]",
                    Color = "oklch(0.82 0.189 84.429)",
                    Data = cardItems.Select(item => new FormatCardsDto.CardItem
                    {
                        Html = $"<b>{item.Title}</b><p style='font-size: 0.9em; margin-top: 4px;'>{item.Description}</p>",
                        Action = new ResponseActionDto { Prompt = item.Description, Type = "follow" }
                    }).ToList()
                });
            }

            var buttonItems = structuredSuggestions.Skip(cardCount).Take(buttonCount).ToList();
            if (buttonItems.Any())
            {
                suggestionComponents.Add(new FormatButtonsDto
                {
                    Title = "Quick Filters",
                    Data = buttonItems.Select(item => new FormatButtonsDto.ButtonItem
                    {
                        Html = item.Title,
                        Action = new ResponseActionDto { Prompt = item.Description, Type = "followup" }
                    }).ToList()
                });
            }

            var listItems = structuredSuggestions.Skip(cardCount + buttonCount).Take(listCount).ToList();
            if (listItems.Any())
            {
                suggestionComponents.Add(new FormatListDto
                {
                    Title = "Related Questions",
                    Data = listItems.Select(item => new FormatListDto.ListItem
                    {
                        Html = item.Title,
                        Action = new ResponseActionDto { Prompt = item.Description, Type = "followup" }
                    }).ToList()
                });
            }

            return new StructuredSuggestionResult
            {
                Summary = llmResponse.Summary,
                SuggestionComponents = suggestionComponents
            };
        }

        private async Task<SuggestionResponse> GetStructuredSuggestionsFromLlmAsync(OrchestrationContext context, string semanticContext, string sampleDataJson, List<string> capabilities)
        {
            var historyContext = string.Join("\n", context.ConversationHistory.Select(h => $"{h.Role}: {h.Content}"));

            var prompt = BuildSuggestionPrompt(historyContext, semanticContext, sampleDataJson, capabilities, context.AnswerBasis?.Describe(shownBesideChart: true) ?? "");
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("suggestion-tool", "Suggestion Tool", "tier2"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                return JsonSerializer.Deserialize<SuggestionResponse>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                       ?? new SuggestionResponse();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error deserializing suggestion response: {ex.Message}");
                return new SuggestionResponse();
            }
        }

        private string BuildSuggestionPrompt(string historyContext, string semanticContext, string sampleDataJson, List<string> capabilities, string answerBasis = "")
        {
            var sampleRows = 0;
            try { if (!string.IsNullOrWhiteSpace(sampleDataJson) && sampleDataJson.TrimStart().StartsWith("[")) sampleRows = System.Text.Json.JsonDocument.Parse(sampleDataJson).RootElement.GetArrayLength(); } catch { }
            var shownMatch = System.Text.RegularExpressions.Regex.Match(answerBasis ?? "", @"complete: (\d+) rows");
            var sampleNote = shownMatch.Success && int.TryParse(shownMatch.Groups[1].Value, out var shownRows) && shownRows > sampleRows && sampleRows > 0
                ? $" — {sampleRows} of the {shownRows} result rows (the first and last ones). The reader sees all {shownRows}; never refer to {sampleRows} rows or pairs."
                : "";
            var basis = string.IsNullOrWhiteSpace(answerBasis)
                ? ""
                : $@"
                # What the result measures
                {answerBasis}
                - Name the metric as written above (e.g. ""booking revenue""), not a generic ""revenue"".
                - The summary states FINDINGS (leaders, gaps, shares, outliers). Do not restate how the metric is computed,
                  the attribution, the coverage count or the assumptions: they are shown next to the chart.
                - No filler sentences; every sentence must carry a number or a comparison.
                - The rows above are the first rows of the result, not a sample of the data: never call the result a sample.
                  If not every item appears (shown < total), say how many appear out of how many exist.
                ";
            bool hasData = !string.IsNullOrWhiteSpace(sampleDataJson) && sampleDataJson.Length > 5 && sampleDataJson != "[]";
            int suggestionCount = hasData && sampleDataJson.Length > 200 ? 8 : (hasData ? 5 : 3);

            string analystInstructions;
            if (hasData)
            {
                // DATA-DRIVEN MODE
                analystInstructions = @"
                **MODE: SENIOR DATA ANALYST (Data Available)**
                1. **Analyze the Data**: Look at the `sample_data` JSON provided below.
                   - **Outliers**: Do you see a Region with much higher sales? Suggest: ""Break down [Top Region] by Product"".
                   - **Zero/Nulls**: Do you see values that are 0? Suggest: ""Investigate why [Item] has zero sales"".
                   - **Variance**: Is there a huge gap between the top and bottom rows?
                2. **Intent Matching**:
                   - If the data is a LIST (many rows, no numbers): Suggest **Aggregation** (e.g., ""Count users by Country"").
                   - If the data is an AGGREGATE (few rows, metrics): Suggest **Drill-Downs** (e.g., ""Show trend for [Month]"").
                3. **Strict Constraint**: You MAY use specific values found in `sample_data` for your suggestions (e.g., ""Filter for 'East' region"").
                ";
            }
            else
            {
                // SCHEMA MODE
                analystInstructions = @"
                **MODE: DATA ARCHITECT (No Data / Empty Result)**
                - The query returned NO DATA or was not executed yet.
                - **CRITICAL**: Do NOT suggest filtering by specific values (e.g., do not say ""Filter by 'Nike'"") because you don't know if they exist.
                - Suggest **Structural** changes:
                  - ""Remove the last filter to broaden search.""
                  - ""Group by a different dimension.""
                  - ""Check data for a different date range.""
                ";
            }

            return $@"
                You are an expert AI Data Analyst.

                # Context
                - **Conversation History:** {historyContext}
                - **Semantic Model (Available Measures/Dims):** 
                {semanticContext}
                
                # Sample Data (Result of last query){sampleNote}
                ```json
                {sampleDataJson}
                ```

                {basis}
                # Your Task
                {analystInstructions}

                # Output Requirements
                1. **Summary**: 2-3 sentences. Identify the key trend/insight in the data (if present), or summarize the schema/issue (if no data).
                2. **Suggestions**: Generate exactly {suggestionCount} unique, actionable next steps.
                   - Use the 'Measures' and 'Dimensions' from the Semantic Model.
                   - **Titles**: Short (3-5 words).
                   - **Descriptions**: Full natural language questions the user can click to ask.

                # Response Format
                ```json
                {{
                  ""summary"": ""..."",
                  ""suggestions"": [
                    {{ ""title"": ""Drill into West"", ""description"": ""Show me the breakdown of sales in the West region by product category"" }},
                    ...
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
                    startIndex += 7; // "```json" is 7 chars
                    var endIndex = text.LastIndexOf("```");
                    if (endIndex > startIndex)
                    {
                        return text.Substring(startIndex, endIndex - startIndex).Trim();
                    }
                }
                var firstBrace = text.IndexOf('{');
                var lastBrace = text.LastIndexOf('}');
                if (firstBrace != -1 && lastBrace > firstBrace)
                {
                    return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();
                }
                return text;
            }
        }

        private class SuggestionItem
        {
            public string Title { get; set; }
            public string Description { get; set; }
        }

        private class SuggestionResponse
        {
            public string Summary { get; set; }
            public List<SuggestionItem> Suggestions { get; set; } = new();
        }

    }
}