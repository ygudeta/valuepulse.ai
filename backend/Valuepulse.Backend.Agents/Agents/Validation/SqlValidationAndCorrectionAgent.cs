using System.Text.Json;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Services;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace Valuepulse.Backend.Agents.Agents.Validation
{
    public class SqlValidationAndCorrectionAgent : IAgentCommand
    {
        private readonly OpenAIService _openAIService;
        private readonly SqlGlotClient _sqlGlotService;

        public SqlValidationAndCorrectionAgent(OpenAIService openAIService, SqlGlotClient sqlGlotService)
        {
            _openAIService = openAIService;
            _sqlGlotService = sqlGlotService;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var sqlToValidate = context.SqlState.GeneratedSql;
            var dialect = context.SqlState.Dialect;

            var validationResult = await _sqlGlotService.ReadOnlyQueryAsync(sqlToValidate, dialect);

            if (validationResult.IsReadOnly)
            {
                context.SqlState.IsValid = true;
                return new OrchestrationResult { Output = "SQL is valid and read-only." };
            }

            context.SqlState.IsValid = false;
            var correctionPrompt = BuildCorrectionPrompt(sqlToValidate, dialect, validationResult.Message);
            var rawResponse = await _openAIService.GetChatCompletionAsync(correctionPrompt, context.AiFor("sql-validation-agent", "Sql Validation Agent", "tier1"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var correctedResult = JsonSerializer.Deserialize<CorrectionResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                context.SqlState.GeneratedSql = correctedResult?.CorrectedSql ?? sqlToValidate;
            }
            catch
            {
                // Correction failed, keep original SQL
            }

            return new OrchestrationResult { Output = "Attempted to correct invalid SQL." };
        }

        private string BuildCorrectionPrompt(string invalidSql, string dialect, string errorMessage)
        {
            return $@"
                        You are a SQL correction expert. The following SQL query failed validation for the '{dialect}' dialect with the error: ""{errorMessage}"".
                        Your task is to fix the query. Only SELECT statements are allowed.

                        # Original Invalid SQL
                        ```sql
                        {invalidSql}
                        ```

                        # Your Task
                        Correct the SQL query. Return your response as a single, well-formed JSON object with one key, ""correctedSql"". Do not include any other text.
                        ```json
                        {{
                          ""correctedSql"": ""SELECT ...""
                        }}
                        ```";
        }

        private class CorrectionResult { public string CorrectedSql { get; set; } }
    }
}
