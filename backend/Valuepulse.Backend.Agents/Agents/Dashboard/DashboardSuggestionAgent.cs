using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Agents.Dashboard
{
     
    public class DashboardSuggestionAgent : IAgentCommand
    {
        private readonly OpenAIService _openAIService;

        public DashboardSuggestionAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            // 1. Build the rich context for the LLM
            var metadataContext = BuildMetadataContext(context.ScopedMetadata);
            // In a real scenario, you would fetch these from your graph database for the relevant tables.
            var kpiContext = BuildKpiContext(GetSampleKpis(context.ScopedMetadata));
            var systemPrompt = BuildSystemPrompt(metadataContext, kpiContext, context.Message);

            // 2. Call the LLM to get suggestions
            var rawResponse = await _openAIService.GetChatCompletionForComponentAsync(systemPrompt, "dashboard-suggestion-tool");

            // 3. Process the LLM response
            List<DashboardSuggestion> suggestions;
            try
            {
                var jsonContent = LlmJsonHelper.DashboardExtractJsonBlock(rawResponse);

               
                suggestions = JsonSerializer.Deserialize<List<DashboardSuggestion>>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                              ?? new List<DashboardSuggestion>();
            }
            catch (JsonException)
            {
                // Fallback or error handling if LLM output is not valid JSON
                suggestions = new List<DashboardSuggestion>
                {
                    new DashboardSuggestion { Title = "Error", Description = "Could not generate suggestions from the model.", Prompt = "Show all data from the primary table."}
                };
            }

            context.DashboardSuggestions = suggestions;

            // This agent's output is the list of suggestions for the UI.
            // The orchestrator will then wait for user selection.
            return new OrchestrationResult
            {
                Output = suggestions, 
                ShouldTerminate = false
            };
        }

        /// <summary>
        /// Constructs the main system prompt for the OpenAI model.
        /// </summary>
        private string BuildSystemPrompt(string metadataContext, string kpiContext, string userRequest)
        {
            return $@"
                        You are a world-class data analyst and dashboard design expert. Your task is to generate a list of 5 to 8 insightful dashboard component suggestions based on a user's request, the available database schema, and a list of pre-defined Key Performance Indicators (KPIs).

                        Your response MUST be a single, valid JSON array of objects. Each object represents one dashboard component (a chart, a KPI card, or a table) and must have three properties: ""title"", ""description"", and ""prompt"".

                        # INSTRUCTIONS
                        1.  **Analyze the User Request:** Understand the user's intent from their message: ""{userRequest}"".
                        2.  **Analyze the Schema & KPIs:** Use the detailed table schema and the list of KPIs below to find relevant data points.
                        3.  **Generate Suggestions:** Create a JSON array of 5-8 suggestion objects.
                        4.  **Craft the `prompt` property carefully:** This prompt is critical. It will be fed directly to a downstream SQL generation agent. It must be clear, specific, and self-contained.
                            * **Hint at Visualization:** The prompt MUST include a hint for the desired chart type. Use keywords like:
                                * `'bar chart'` for comparing categories (e.g., sales per product).
                                * `'line chart'` for showing trends over time (e.g., revenue per month).
                                * `'pie chart'` for showing proportions of a whole (e.g., customer segments).
                                * `'single KPI value'` for displaying a single, important number (e.g., total revenue).
                                * `'table'` for showing detailed, raw data.
                            * **Be Specific:** Mention the exact columns to use for axes and values. For example, instead of ""show sales by region"", write ""Generate a bar chart of total sales amount by region"".

                        # DATABASE SCHEMA
                        {metadataContext}

                        # AVAILABLE KPIS
                        {kpiContext}

                        # USER REQUEST
                        ""{userRequest}""

                        Based on all the information above, generate the JSON array of dashboard suggestions now. Your entire response must be ONLY the JSON object, with no other text before or after it.
                        ";
        }

        /// <summary>
        /// Formats the table and column metadata into a string for the LLM prompt.
        /// This is the same logic you provided.
        /// </summary>
        private string BuildMetadataContext(List<TableEmbeddingDto> tables)
        {
            var sb = new StringBuilder();
            foreach (var dto in tables)
            {
                var table = dto.TableVertex;
                sb.AppendLine($"--- TABLE: {table.FullName ?? table.Name} ---");
                if (!string.IsNullOrEmpty(table.Summary)) sb.AppendLine($"Description: {table.Summary}");
                sb.AppendLine("Columns:");
                foreach (var col in dto.ColumnVertices.OrderBy(c => c.OrdinalPosition))
                {
                    var roles = new List<string>();
                    if (col.IsPrimaryKey) roles.Add("PK");
                    if (col.IsForeignKey) roles.Add("FK");
                    var roleText = roles.Any() ? $" [{string.Join(", ", roles)}]" : "";
                    sb.AppendLine($"- {col.Name} ({col.DataType}){roleText}: {col.BusinessMeaning ?? col.Description}");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>
        /// Formats the list of KPIs into a string for the LLM prompt.
        /// </summary>
        private string BuildKpiContext(List<KPIVertex> kpis)
        {
            if (kpis == null || !kpis.Any()) return "No pre-defined KPIs available.";

            var sb = new StringBuilder();
            sb.AppendLine("You can also use these pre-defined Key Performance Indicators:");
            foreach (var kpi in kpis)
            {
                sb.AppendLine($"- **{kpi.Title}**: {kpi.Description}");
            }
            return sb.ToString();
        }

        // This is a mock. In your real application, you'd fetch this from your database.
        private List<KPIVertex> GetSampleKpis(List<TableEmbeddingDto> scopedMetadata)
        {
            // In a real implementation, you would query your graph database
            // for KPIs related to the tables in `scopedMetadata`.
            return new List<KPIVertex>
            {
                new KPIVertex { Title = "Total Revenue", Description = "The total revenue from all sales.", Sql = "SELECT SUM(price) FROM sales" },
                new KPIVertex { Title = "Average Order Value", Description = "The average value of each order.", Sql = "SELECT AVG(order_total) FROM orders" },
                new KPIVertex { Title = "New Customers per Month", Description = "The number of new customers acquired each month.", Sql = "SELECT COUNT(DISTINCT customer_id) FROM customers WHERE created_at >= '2023-01-01' GROUP BY STRFTIME('%Y-%m', created_at)" },
                new KPIVertex { Title = "Top 5 Selling Products", Description = "The top 5 products by sales volume.", Sql = "SELECT product_name, COUNT(*) as sales_count FROM sales GROUP BY product_name ORDER BY sales_count DESC LIMIT 5" },
                new KPIVertex { Title = "Sales by Region", Description = "A breakdown of sales by geographical region.", Sql = "SELECT region, SUM(price) as total_sales FROM sales JOIN customers ON sales.customer_id = customers.id GROUP BY region" }
            };
        }
    }
}
