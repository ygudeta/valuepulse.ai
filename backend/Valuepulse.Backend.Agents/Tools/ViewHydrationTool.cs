using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ViewHydrationTool : ITool
    {
        public string Name => "view_hydration_tool";
        public string Description => "Generates strictly typed View Models (ChartComponent) directly from Query Contexts. Does not generate ECharts Options.";
        public string GetParametersSchema() => @"{ ""query_contexts"": ""List of ExecutedQueryContext"" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var queryContexts = GetQueryContexts(parameters["query_contexts"]);
            var components = new List<ChartComponent>();

            foreach (var ctx in queryContexts)
            {
                if (ctx?.QueryResult?.Output?.Rows?.Data == null) continue;

                try
                {
                    // Call the helper to build the FULL component from scratch
                    var component = ViewBuilderHelper.BuildComponent(ctx);
                    components.Add(component);
                }
                catch (Exception ex)
                {
                    // Fallback for individual failure
                    components.Add(new ChartComponent
                    {
                        Type = "table",
                        Title = "Error Generating View",
                        Insight = ex.Message
                    });
                }
            }

            return Task.FromResult<object>(components);
        }

        private List<ExecutedQueryContext> GetQueryContexts(object obj) =>
            obj is JsonElement j
            ? JsonSerializer.Deserialize<List<ExecutedQueryContext>>(j.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            : (List<ExecutedQueryContext>)obj;
    }
}