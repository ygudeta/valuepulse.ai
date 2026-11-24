using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class ComparativeAnalysisTool : ITool
    {
        public string Name => "comparative_analysis_tool";
        public string Description => "Compares two query results from different time periods or segments to calculate the difference and generate a summary.";
        public string GetParametersSchema() => @"{ ""current_period_result"": ""The QueryModel for the current period."", ""previous_period_result"": ""The QueryModel for the comparison period."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var currentResult = GetQueryModelFromParam(parameters, "current_period_result");
            var previousResult = GetQueryModelFromParam(parameters, "previous_period_result");

            if (currentResult == null || previousResult == null)
            {
                throw new ArgumentException("One or both query results for comparison are missing.");
            }

            // This tool is best suited for comparing single KPI values.
            var currentValue = ExtractKpiValue(currentResult);
            var previousValue = ExtractKpiValue(previousResult);

            if (currentValue == null || previousValue == null)
            {
                return Task.FromResult<object>(new ComparisonResult { Summary = "Could not extract a comparable metric from the query results." });
            }

            var diff = currentValue.Value - previousValue.Value;
            double percentageChange = 0;
            if (previousValue.Value != 0)
            {
                percentageChange = (diff / Math.Abs(previousValue.Value)) * 100;
            }

            var summary = BuildSummary(currentValue.Value, previousValue.Value, percentageChange);

            return Task.FromResult<object>(new ComparisonResult
            {
                CurrentValue = currentValue.Value,
                PreviousValue = previousValue.Value,
                AbsoluteChange = diff,
                PercentageChange = percentageChange,
                Summary = summary
            });
        }

        private QueryModel GetQueryModelFromParam(Dictionary<string, object> parameters, string key)
        {
            if (!parameters.TryGetValue(key, out var resultObj) || resultObj == null) return null;
            if (resultObj is QueryModel qm) return qm;
            if (resultObj is System.Text.Json.JsonElement json)
            {
                return System.Text.Json.JsonSerializer.Deserialize<QueryModel>(json.GetRawText());
            }
            return null;
        }

        private double? ExtractKpiValue(QueryModel model)
        {
            if (model?.Success == true && model.Output?.Rows?.Data?.Any() == true && model.Output.Rows.Data[0].Any())
            {
                if (double.TryParse(model.Output.Rows.Data[0][0]?.ToString(), out var value))
                {
                    return value;
                }
            }
            return null;
        }

        private string BuildSummary(double current, double previous, double percentageChange)
        {
            if (previous == 0 && current > 0) return $"Value is {current:N}, up from zero.";

            var direction = percentageChange > 0 ? "increase" : "decrease";
            var formattedChange = $"{Math.Abs(percentageChange):F1}%";

            return $"The current value is {current:N}, a {formattedChange} {direction} from the previous period's value of {previous:N}.";
        }
    }

    public class ComparisonResult
    {
        public double CurrentValue { get; set; }
        public double PreviousValue { get; set; }
        public double AbsoluteChange { get; set; }
        public double PercentageChange { get; set; }
        public string Summary { get; set; }
    }
}