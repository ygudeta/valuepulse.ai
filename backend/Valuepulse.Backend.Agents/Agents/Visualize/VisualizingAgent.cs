using ArangoDBNetStandard.CollectionApi.Models.Figures;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Agents.Visualization
{
    public class VisualizationAgent : IAgentCommand
    {
        private readonly OpenAIService _openAIService;

        public VisualizationAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var queryResult = context.SqlState.Result;
            if (queryResult == null || queryResult.Output.Rows.Data.Count == 0)
            {
                return new OrchestrationResult { Output = null }; // No data to visualize
            }

            var chartType = DetermineChartType(queryResult.Output.Columns);
            var prompt = BuildVisualizationPrompt(queryResult, chartType);

            var rawResponse = await _openAIService.GetChatCompletionAsync(prompt, context.AiFor("visualizing-agent", "Visualizing Agent", "tier2"));

            try
            {
                var jsonContent = LlmJsonHelper.ExtractJsonBlock(rawResponse);
                var vizResult = JsonSerializer.Deserialize<VisualizationResult>(jsonContent, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new OrchestrationResult { Output = vizResult, ShouldTerminate = true };
            }
            catch
            {
                return new OrchestrationResult { Output = null }; // Failed to generate chart data
            }
        }

        private string DetermineChartType(ColumnDataModel queryColumns)
        {
            int columnCount = queryColumns.Data.Count;
            if (columnCount < 2) return "table";

            var firstColType = queryColumns.Data[0].Type.ToLower();
            var secondColType = queryColumns.Data[1].Type.ToLower();

            // Time series analysis
            if ((firstColType.Contains("date") || firstColType.Contains("time")) && (secondColType.Contains("int") || secondColType.Contains("decimal") || secondColType.Contains("float")))
            {
                return "line";
            }

            // Categorical vs. Numeric
            if ((firstColType.Contains("char") || firstColType.Contains("text")) && (secondColType.Contains("int") || secondColType.Contains("decimal") || secondColType.Contains("float")))
            {
                return "bar";
            }

            // Correlation analysis
            if ((firstColType.Contains("int") || firstColType.Contains("decimal") || firstColType.Contains("float")) && (secondColType.Contains("int") || secondColType.Contains("decimal") || secondColType.Contains("float")))
            {
                return "scatter";
            }

            // Default to table for complex or unhandled cases
            return "table";
        }

        private string BuildVisualizationPrompt(QueryModel queryResult, string chartType)
        {
            var preview = new StringBuilder();
            preview.AppendLine("Columns: " + string.Join(", ", queryResult.Output.Columns.Data.Select(c => $"{c.Name} ({c.Type})")));
            foreach (var row in queryResult.Output.Rows.Data.Take(5))
            {
                preview.AppendLine(string.Join(" | ", row));
            }

            return $@"
                        You are a data visualization expert. Your task is to convert a query result into a JSON data structure suitable for a front-end charting library like Chart.js or ECharts.

                        # Analysis
                        - The query result has been analyzed, and the best chart type is determined to be: **{chartType}**.
                        - The query result preview is:
                        {preview}

                        # Task
                        Based on the recommended chart type and the data preview, generate a JSON object with two keys:
                        1.  `title`: A descriptive title for the chart.
                        2.  `chartData`: The data formatted specifically for a **{chartType}** chart. For example, for a bar/line chart, this typically includes `labels` and `datasets` arrays. For a scatter chart, it's an array of x/y objects.

                        Return ONLY the JSON object.

                        Example for a 'bar' chart:
                        ```json
                        {{
                          ""title"": ""Total Sales by Product"",
                          ""chartType"": ""bar"",
                          ""chartData"": {{
                            ""labels"": [""Product A"", ""Product B"", ""Product C""],
                            ""datasets"": [
                              {{
                                ""label"": ""Sales"",
                                ""data"": [1500, 1200, 1800]
                              }}
                            ]
                          }}
                        }}
                        ```";
        }
    }

    public class VisualizationResult
    {
        /// <summary>
        /// The recommended chart type (e.g., 'bar', 'line', 'pie', 'scatter', 'table').
        /// </summary>
        public string ChartType { get; set; }

        /// <summary>
        /// A descriptive title for the chart.
        /// </summary>
        public string Title { get; set; }

        
        public JsonElement ChartData { get; set; }
    }
}
