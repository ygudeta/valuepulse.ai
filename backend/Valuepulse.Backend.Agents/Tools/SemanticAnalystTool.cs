using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.Graph.DTO; 

namespace Valuepulse.Backend.Agents.Tools
{
    public class SemanticAnalystTool : ITool
    {
        public string Name => "semantic_analyst_tool";
        public string Description => "Explains data definitions, business logic, and generates executable SQL or dashboard suggestions. Returns structured JSON.";
        public string GetParametersSchema() => @"{ ""user_query"": ""The specific question about data structure or logic."" }";

        private readonly OpenAIService _openAIService;

        public SemanticAnalystTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // 1. Prepare Semantic Context (Blueprint)
            var viewsWithProfiles = new List<SemanticViewWithProfilesDto>();
            if (context.SemanticViews != null && context.SemanticViews.Any())
            {
                foreach (var view in context.SemanticViews)
                {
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

            var userQuery = parameters.ContainsKey("user_query") ? parameters["user_query"].ToString() : context.Message;

            // 2. Resolve SQL Dialect from Context
            var dialect = "Generic SQL";
            string dialectForQuoting = null;
            if (context.Connection != null)
            {
                dialect = context.Connection.PlatformName ?? "Standard SQL";
                dialectForQuoting = ValuePulse.Backend.Connectors.SqLGlot.SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection.PlatformName ?? "databricks");
            }
            var semanticContext = SemanticModelMapper.ToSemanticModelYaml(viewsWithProfiles, context.Datasets, dialectForQuoting, context.ScopedMetadata);

            // 3. Build the "Semantic Analyst" Prompt
            var prompt = $@"
                You are a Senior Data Engineer and Semantic Analyst. 
                You have access to the *Schema Definitions* (Metadata) but NOT the actual data rows.

                # Your Goal
                Answer the user's technical question about the data, definitions, logic, or schema relationships.

                # The Semantic Model (Your Knowledge Base)
                {semanticContext}

                # Environment Context
                - **SQL Dialect:** {dialect} (Ensure any generated code is valid for this dialect).

                # User Question
                ""{userQuery}""

                # Style Guide (Strictly follow these Emojis)
                - 📘 **Definitions:** When defining a term from the schema.
                - 💡 **Logic:** When explaining a calculation or formula.
                - ⚠️ **Caveats:** When mentioning data quality, nulls, or limitations.
                - 🔗 **Relationships:** When explaining how tables join.
                - ⚡ **Action:** When suggesting a query.

                # Response Format
                You must output a SINGLE JSON object. Do not output markdown outside the JSON.
                {{
                  ""explanation"": ""(String) The detailed Markdown explanation. Use headers (###), lists, and the emojis above."",
                  ""executableSql"": ""(String | null) If the user asked for a query OR if a query is the best way to answer, put the RAW SQL here. Otherwise null."",
                  ""dashboardPrompt"": ""(String | null) If the user's request implies a visualization need (e.g. 'Monitor sales'), write a prompt for the Dashboard Creator here. Otherwise null.""
                }}
            ";

            // 4. Execute LLM
            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext
            {
                CompanyId = context.TenantId,
                UserId = context.UserId,
                SessionId = context.SessionId,
                ThreadId = context.ThreadId,
                ComponentId = "semantic-analyst-tool",
                ComponentName = "Semantic Analyst Tool",
                TierKey = "tier2"
            });

            try
            {
                var jsonContent = ExtractJsonBlock(rawResponse);
                var responseDto = JsonSerializer.Deserialize<AnalystResponseDto>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return responseDto;
            }
            catch (Exception)
            {
                // Fallback if JSON fails: Return object with just markdown
                return new AnalystResponseDto
                {
                    Explanation = rawResponse, // The raw text
                    ExecutableSql = null,
                    DashboardPrompt = null
                };
            }
        }

        private static string ExtractJsonBlock(string text)
        {
            var startIndex = text.IndexOf("```json");
            if (startIndex != -1)
            {
                startIndex += 7;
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

        // DTO for Internal Use
        public class AnalystResponseDto
        {
            public string Explanation { get; set; }
            public string ExecutableSql { get; set; }
            public string DashboardPrompt { get; set; }
        }
    }
}