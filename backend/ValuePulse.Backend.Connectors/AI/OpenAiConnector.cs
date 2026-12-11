using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Connectors.Model;

namespace ValuePulse.Backend.Connectors.AI
{
    public class OpenAiConnector
    {
        // Routed through the shared AI layer (Claude by default; per-company model selection applies).
        private readonly OpenAIService _chat;

        public OpenAiConnector(OpenAIService chat)
        {
            _chat = chat;
        }

        public async Task<string> GenerateTableDescriptionAsync(UnifiedTable table)
        {
            var result = await GenerateTableDescriptionStructuredAsync(table);
            return result.Summary ?? string.Empty;
        }

        public async Task<TableDescriptionAiResult> GenerateTableDescriptionStructuredAsync(UnifiedTable table)
        {


            var tablePrompt = PromptGenerator.GenerateTableSummaryPrompt(table);

            var prompt = $@"
You are an AI assistant at Valuepulse.ai that writes KPI-aware business descriptions for enterprise data tables.

Using the metadata below, produce TWO fields in valid JSON only (no markdown fences):

1) ""summary"": 2–4 sentences. Focus on business purpose, KPIs or metrics enabled, and typical analytics use cases.
   Avoid technical jargon, SQL, or column-by-column detail.

2) ""friendlyName"": A short human-facing label (about 3–6 words), title-style, for catalogs and UI.
   Describe what the data represents in business terms. Do NOT paste catalog, schema, or full table path names.

--- Table Metadata ---
{tablePrompt}
---

Return valid JSON only with exactly this shape:
{{
  ""summary"": ""..."",
  ""friendlyName"": ""...""
}}";

            var raw = await _chat.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "table-description-generator", ComponentName = "Table Description Generator", TierKey = "tier2" });
            return ParseTableDescriptionAiResult(raw);
        }

        private static TableDescriptionAiResult ParseTableDescriptionAiResult(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new TableDescriptionAiResult();

            var json = raw.Trim();
            if (json.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNl = json.IndexOf('\n');
                if (firstNl >= 0) json = json[(firstNl + 1)..];
                var fence = json.LastIndexOf("```", StringComparison.Ordinal);
                if (fence >= 0) json = json[..fence].Trim();
            }

            try
            {
                var result = JsonSerializer.Deserialize<TableDescriptionAiResult>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (result != null)
                {
                    result.Summary ??= string.Empty;
                    if (!string.IsNullOrWhiteSpace(result.FriendlyName))
                        result.FriendlyName = TrimFriendlyName(result.FriendlyName);
                    return result;
                }
            }
            catch (JsonException)
            {
                var firstBrace = json.IndexOf('{');
                var lastBrace = json.LastIndexOf('}');
                if (firstBrace >= 0 && lastBrace > firstBrace)
                {
                    var inner = json.Substring(firstBrace, lastBrace - firstBrace + 1);
                    try
                    {
                        var result = JsonSerializer.Deserialize<TableDescriptionAiResult>(inner,
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (result != null)
                        {
                            result.Summary ??= string.Empty;
                            if (!string.IsNullOrWhiteSpace(result.FriendlyName))
                                result.FriendlyName = TrimFriendlyName(result.FriendlyName);
                            return result;
                        }
                    }
                    catch (JsonException)
                    {
                        // fall through
                    }
                }
            }

            return new TableDescriptionAiResult { Summary = json.Trim(), FriendlyName = null };
        }

        private static string TrimFriendlyName(string s)
        {
            s = s.Trim();
            if (s.Length > 200)
                s = s[..200];
            return s;
        }

        public async Task<string> GenerateColumnDescriptionAsync(UnifiedTable table, UnifiedColumn column)
        {


            // var prompt = $"You are a data analyst. Given the following JSON structure representing a database table, write a short and human-friendly description of what the table represents and what kind of data it holds:\n\n{tableJson}";

            var columnPrompt = PromptGenerator.GenerateColumnDescriptionPrompt(table, column);

            var prompt = $@"
                            You are a data analyst. Given the following JSON object that contains metadata about a single database column and its parent table, write a short, human-friendly description of what the column likely represents.

                            The table information provides context about the business purpose of the column. Use it to generate a more accurate and meaningful description.

                            Only return a one-sentence description in plain English, suitable for display in a data catalog or to a business user.

                            Here is the JSON:

                            {columnPrompt}
                            ";

            return await _chat.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "column-description-generator", ComponentName = "Column Description Generator", TierKey = "tier3" });

        }

        public async Task<string> GenerateMultiColumnAsync(List<UnifiedColumn> columns)
        {

            //string prompt = $"Generate a short, human-readable description of the following database table structure:\n\n{tableJson}";


            // var prompt = $"You are a data analyst. Given the following JSON structure representing a database table, write a short and human-friendly description of what the table represents and what kind of data it holds:\n\n{tableJson}";

            var columnPrompt = PromptGenerator.GenerateBatchColumnDescriptionPromptJson(columns);

            var prompt = $@"
                            You are a data analyst. Given the following JSON object that contains metadata about a single database column and its parent table, write a short, human-friendly description of what the column likely represents.

                            The table information provides context about the business purpose of the column. Use it to generate a more accurate and meaningful description.

                            Only return a one-sentence description in plain English, suitable for display in a data catalog or to a business user.

                            Here is the JSON:

                            {columnPrompt}
                            ";

            return await _chat.GetChatCompletionAsync(columnPrompt, new AiModelRequestContext { ComponentId = "column-description-generator", ComponentName = "Column Description Generator", TierKey = "tier3" });

        }

        public async Task<string> GenerateSemanticMultiColumnAsync(List<UnifiedColumn> columns)
        {



            var semanticProfilePrompt = PromptGenerator.GenerateSemanticProfilePromptJson(columns);

             
            return await _chat.GetChatCompletionAsync(semanticProfilePrompt, new AiModelRequestContext { ComponentId = "semantic-profile-generator", ComponentName = "Semantic Profile Generator", TierKey = "tier2" });

        }

        public async Task<string> GenerateSemanticProfileForTableAsync(UnifiedTable table)
        {



            var semanticProfilePrompt = PromptGenerator.GenerateSemanticProfilePromptJson(table.Columns);

             
            return await _chat.GetChatCompletionAsync($"Analyze all columns for table {table.Name}:\n\n{semanticProfilePrompt}", new AiModelRequestContext { ComponentId = "semantic-profile-generator", ComponentName = "Semantic Profile Generator", TierKey = "tier2" });

        }




    }


}
