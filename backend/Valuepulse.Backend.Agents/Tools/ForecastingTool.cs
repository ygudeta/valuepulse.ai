using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MathNet.Numerics;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Explorer; // Ensure this using statement is present

namespace Valuepulse.Backend.Agents.Tools
{
    public class ForecastingTool : ITool
    {
        public string Name => "forecasting_tool";
        public string Description => "Generates a statistical forecast for future periods based on historical time-series data.";
        public string GetParametersSchema() => @"{ ""query_result"": ""The QueryModel object from a time-series query."", ""periods"": ""The number of future periods to forecast."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            // --- Parameter Deserialization ---
            if (!parameters.TryGetValue("query_result", out var queryResultObj))
            {
                throw new ArgumentException("The 'query_result' parameter is missing.");
            }

            QueryModel queryResult;
            if (queryResultObj is JsonElement jsonElement)
            {
                // Explicitly deserialize if the object is a JsonElement from the planner
                queryResult = JsonSerializer.Deserialize<QueryModel>(jsonElement.GetRawText());
            }
            else if (queryResultObj is QueryModel model)
            {
                queryResult = model;
            }
            else
            {
                throw new ArgumentException("The 'query_result' parameter is of the wrong type.");
            }

            var periodsToForecast = parameters.TryGetValue("periods", out var p) ? Convert.ToInt32(p) : 12;

            // --- Data Validation and Column Identification ---
            if (queryResult?.Output?.Columns?.Data == null || queryResult.Output?.Rows?.Data == null)
            {
                throw new InvalidOperationException("The query result is missing essential data (columns or rows).");
            }

            var columns = queryResult.Output.Columns.Data;
            var rows = queryResult.Output.Rows.Data;

            var dateColumnIndex = columns.FindIndex(c => IsDateTime(c.Type));
            var numericColumnIndex = columns.FindIndex(c => IsNumeric(c.Type));

            if (dateColumnIndex == -1 || numericColumnIndex == -1 || rows.Count < 2)
            {
                throw new InvalidOperationException("Forecasting requires time-series data with at least one date/time column, one numeric column, and at least two data points.");
            }

            // --- Data Processing and Forecasting ---
            var historicalData = rows.Select(r => (
                Date: Convert.ToDateTime(r[dateColumnIndex]),
                Value: Convert.ToDouble(r[numericColumnIndex])
            )).OrderBy(d => d.Date).ToList();

            var firstDate = historicalData.First().Date;

            // Use days since the first date for xData to avoid precision issues with Ticks
            double[] xData = historicalData.Select(d => (d.Date - firstDate).TotalDays).ToArray();
            double[] yData = historicalData.Select(d => d.Value).ToArray();



            //Perform Linear Regression
            (double intercept, double slope) = Fit.Line(xData, yData);

            // Check for valid regression results
            if (double.IsNaN(intercept) || double.IsNaN(slope))
            {
                throw new InvalidOperationException("Could not generate a valid forecast model (linear regression failed). The data might be unsuitable for forecasting.");
            }

            var lastDate = historicalData.Last().Date;
            var timeInterval = GetTimeInterval(historicalData);

            var forecastData = new List<(DateTime Date, double Value)>();
            for (int i = 1; i <= periodsToForecast; i++)
            {
                var futureDate = AddInterval(lastDate, timeInterval, i);
                // Use the same transformation for the future date
                var futureDays = (futureDate - firstDate).TotalDays;
                var forecastValue = (slope * futureDays) + intercept;
                forecastData.Add((futureDate, forecastValue));
            }

            return Task.FromResult<object>(new ForecastResult
            {
                HistoricalData = historicalData.ToDictionary(d => d.Date, d => d.Value),
                ForecastedData = forecastData.ToDictionary(d => d.Date, d => d.Value)
            });
        }

        private (TimeInterval, int) GetTimeInterval(List<(DateTime Date, double Value)> data)
        {
            if (data.Count < 2) return (TimeInterval.Day, 1);
            TimeSpan diff = data[1].Date - data[0].Date;
            if (diff.TotalDays > 25 && diff.TotalDays < 35) return (TimeInterval.Month, 1);
            if (diff.TotalDays > 85 && diff.TotalDays < 95) return (TimeInterval.Quarter, 1);
            if (diff.TotalDays > 360 && diff.TotalDays < 370) return (TimeInterval.Year, 1);
            if (diff.TotalDays > 6 && diff.TotalDays < 8) return (TimeInterval.Week, 1);
            return (TimeInterval.Day, (int)Math.Round(diff.TotalDays));
        }

        private DateTime AddInterval(DateTime date, (TimeInterval, int) interval, int count)
        {
            var (unit, amount) = interval;
            var totalAmount = amount * count;
            switch (unit)
            {
                case TimeInterval.Year: return date.AddYears(totalAmount);
                case TimeInterval.Quarter: return date.AddMonths(totalAmount * 3);
                case TimeInterval.Month: return date.AddMonths(totalAmount);
                case TimeInterval.Week: return date.AddDays(totalAmount * 7);
                case TimeInterval.Day:
                default:
                    return date.AddDays(totalAmount);
            }
        }

        private enum TimeInterval { Day, Week, Month, Quarter, Year }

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

    public class ForecastResult
    {
        public Dictionary<DateTime, double> HistoricalData { get; set; }
        public Dictionary<DateTime, double> ForecastedData { get; set; }
    }
}