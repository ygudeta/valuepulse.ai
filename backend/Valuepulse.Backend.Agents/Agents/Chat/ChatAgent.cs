using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace Valuepulse.Backend.Agents.Agents
{
    public class ChatAgent
    {
        private readonly ChatTool _chatTool;

        public ChatAgent(ChatTool chatTool)
        {
            _chatTool = chatTool;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var parameters = new Dictionary<string, object>
            {
                { "user_message", context.Message },
                { "last_action_summary", BuildDataContextSummary(context) }
            };

            var result = await _chatTool.ExecuteAsync(parameters, context);

            if (ShouldEscalateToDataAnalysis(context.Message, result as ChatAgentResponse))
            {
                return new OrchestrationResult
                {
                    RequiresReRoute = true,
                    ReRouteToIntent = "DataAnalysis",
                    ShouldTerminate = false
                };
            }

            return new OrchestrationResult { Output = result, ShouldTerminate = true };
        }

        private static readonly string[] DataKeywords = {
            "show me", "how many", "total", "average", "count", "sum",
            "top ", "rank", "compare", "trend", "revenue", "sales",
            "group by", "breakdown", "calculate", "list all", "what is the"
        };

        private bool ShouldEscalateToDataAnalysis(string userMessage, ChatAgentResponse response)
        {
            if (string.IsNullOrWhiteSpace(userMessage)) return false;

            var lower = userMessage.ToLowerInvariant();
            bool messageHasDataIntent = DataKeywords.Any(k => lower.Contains(k));

            if (!messageHasDataIntent) return false;

            if (response == null) return true;

            var responseLower = response.ResponseText?.ToLowerInvariant() ?? "";
            bool responseAdmitsLimitation = responseLower.Contains("i can't query")
                || responseLower.Contains("i cannot query")
                || responseLower.Contains("i don't have access to")
                || responseLower.Contains("you could ask me to")
                || responseLower.Contains("try asking");

            return responseAdmitsLimitation;
        }

        private string BuildDataContextSummary(OrchestrationContext context)
        {
            var sb = new StringBuilder();

            var lastSql = context.SqlState?.LastExecutedSql;
            var lastResult = context.SqlState?.Result;

            if (lastResult?.Success == true && lastResult.Output?.Rows?.Data != null)
            {
                var columns = lastResult.Output.Columns?.Data?.Select(c => c.Name).ToList() ?? new List<string>();
                int rowCount = lastResult.Output.Rows.Data.Count;

                sb.Append($"Last query: '{lastResult.Title ?? "Untitled"}' returned {rowCount} rows");
                if (columns.Any())
                    sb.Append($" with columns [{string.Join(", ", columns)}]");
                sb.Append(".");

                if (!string.IsNullOrEmpty(lastSql))
                    sb.Append($" SQL: {lastSql}");
            }
            else if (!string.IsNullOrEmpty(lastSql))
            {
                sb.Append($"The user previously ran a query. SQL: {lastSql}");
            }
            else
            {
                sb.Append("Start of conversation or no data queries have been run yet.");
            }

            return sb.ToString();
        }
    }
}