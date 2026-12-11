using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MathNet.Numerics.Statistics;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class AnomalyDetectionTool : ITool
    {
        public string Name => "anomaly_detection_tool";
        public string Description => "Analyzes a query result to find statistically significant outliers or trend changes. Suitable for time-series or categorical data.";
        public string GetParametersSchema() => @"{ ""query_result"": ""The QueryModel object from a previous sql_execution_tool step."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("query_result", out var queryResultObj) || !(queryResultObj is QueryModel queryResult))
            {
                // If the object is passed from the planner, it might be a JsonElement
                if (queryResultObj is System.Text.Json.JsonElement jsonElement)
                {
                    queryResult = System.Text.Json.JsonSerializer.Deserialize<QueryModel>(jsonElement.GetRawText());
                }
                else
                {
                    throw new ArgumentException("The 'query_result' parameter is missing or of the wrong type.");
                }
            }

            if (queryResult?.Output?.Rows?.Data == null || queryResult.Output.Rows.Data.Count < 5)
            {
                return Task.FromResult<object>(new List<AnomalyFinding>()); // Not enough data to analyze
            }

            var columns = queryResult.Output.Columns.Data;
            var rows = queryResult.Output.Rows.Data;

            // Identify dimension and metric columns
            var numericColumnIndex = columns.FindIndex(c => IsNumeric(c.Type));
            var dateColumnIndex = columns.FindIndex(c => IsDateTime(c.Type));
            var dimensionColumnIndex = columns.FindIndex(c => !IsNumeric(c.Type) && !IsDateTime(c.Type));

            if (numericColumnIndex == -1)
            {
                return Task.FromResult<object>(new List<AnomalyFinding>()); // No numeric data to analyze
            }

            var numericData = rows
                .Select(r => Convert.ToDouble(r[numericColumnIndex]))
                .ToList();

            List<AnomalyFinding> anomalies;

            // Choose detection method based on data type
            if (dateColumnIndex != -1) // Time-series data
            {
                anomalies = FindAnomaliesByStdDev(rows, dateColumnIndex, numericColumnIndex);
            }
            else // Categorical data
            {
                anomalies = FindAnomaliesByIQR(rows, dimensionColumnIndex, numericColumnIndex);
            }

            return Task.FromResult<object>(anomalies);
        }

        private List<AnomalyFinding> FindAnomaliesByIQR(List<List<object>> rows, int dimensionIndex, int metricIndex)
        {
            var findings = new List<AnomalyFinding>();
            var numericValues = rows.Select(r => Convert.ToDouble(r[metricIndex])).ToArray();

            if (numericValues.Length < 4) return findings;

            var fiveNumSummary = Statistics.FiveNumberSummary(numericValues);
            var min = fiveNumSummary[0];
            var q1 = fiveNumSummary[1];  
            var median = fiveNumSummary[2];
            var q3 = fiveNumSummary[3];  
            var max = fiveNumSummary[4];

            var iqr = q3 - q1;

            var lowerBound = q1 - (1.5 * iqr);
            var upperBound = q3 + (1.5 * iqr);

            for (int i = 0; i < rows.Count; i++)
            {
                var value = Convert.ToDouble(rows[i][metricIndex]);
                if (value > upperBound || value < lowerBound)
                {
                    findings.Add(new AnomalyFinding
                    {
                        DataPoint = rows[i][dimensionIndex]?.ToString() ?? "N/A",
                        Value = value,
                        Reason = value > upperBound
                            ? $"This value is a high outlier, exceeding the upper bound of {upperBound:N2}."
                            : $"This value is a low outlier, below the lower bound of {lowerBound:N2}."
                    });
                }
            }
            return findings;
        }

        private List<AnomalyFinding> FindAnomaliesByStdDev(List<List<object>> rows, int dateIndex, int metricIndex)
        {
            var findings = new List<AnomalyFinding>();
            if (rows.Count < 3) return findings;

            var numericValues = rows.Select(r => Convert.ToDouble(r[metricIndex])).ToArray();
            var statistics = new DescriptiveStatistics(numericValues);
            var mean = statistics.Mean;
            var stdDev = statistics.StandardDeviation;

            if (stdDev == 0) return findings; // Avoid division by zero

            var zScoreThreshold = 2.0; // A common threshold for anomaly detection

            for (int i = 0; i < rows.Count; i++)
            {
                var value = Convert.ToDouble(rows[i][metricIndex]);
                var zScore = (value - mean) / stdDev;

                if (Math.Abs(zScore) > zScoreThreshold)
                {
                    findings.Add(new AnomalyFinding
                    {
                        DataPoint = rows[i][dateIndex]?.ToString() ?? "N/A",
                        Value = value,
                        Reason = $"This value has a Z-score of {zScore:F2}, which is outside the normal range (threshold is {zScoreThreshold})."
                    });
                }
            }
            return findings;
        }

        private bool IsNumeric(string dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return false;
            var lower = dataType.ToLower();
            return lower.Contains("int") || lower.Contains("double") || lower.Contains("float") || lower.Contains("decimal") || lower.Contains("numeric") || lower.Contains("long");
        }
        private bool IsDateTime(string dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return false;
            var lower = dataType.ToLower();
            return lower.Contains("date") || lower.Contains("time");
        }
    }

    public class AnomalyFinding
    {
        public string DataPoint { get; set; }
        public double Value { get; set; }
        public string Reason { get; set; }
    }
}