using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools
{
    public class InsightGenerationTool : ITool
    {
        public string Name => "insight_generation_tool";
        public string Description => "Analyzes query results to generate insights, intelligently determines data formats, and decides between KPI/Gauge visualization.";
        public string GetParametersSchema() => @"{ ""query_contexts"": ""List of ExecutedQueryContext objects."" }";

        private readonly OpenAIService _openAIService;
        private readonly ILogger<InsightGenerationTool> _logger;

        public InsightGenerationTool(OpenAIService openAIService, ILogger<InsightGenerationTool> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            if (!parameters.TryGetValue("query_contexts", out var ctxObj))
                return new List<ExecutedQueryContext>();

            var contexts = DeserializeContexts(ctxObj);

            // Process contexts in parallel
            var tasks = contexts.Select(async ctx =>
            {
                try
                {
                    // Basic Validation
                    if (ctx.QueryResult == null || !ctx.QueryResult.Success ||
                        ctx.QueryResult.Output?.Rows?.Data == null || !ctx.QueryResult.Output.Rows.Data.Any())
                    {
                        return;
                    }

                    // 1. ROUTING LOGIC
                    bool isHero = string.Equals(ctx.LayoutRole, "Hero", StringComparison.OrdinalIgnoreCase);
                    bool isMapPattern = string.Equals(ctx.VisualPattern, "Geospatial", StringComparison.OrdinalIgnoreCase);

                    // --- FIX 1: BYPASS DETECTION FOR STRICT PATTERNS ---
                    // If the plan explicitly asked for specific charts, do NOT look for maps.
                    var exemptPatterns = new[] { "Correlation", "Flow", "Hierarchy", "Trend", "Financial", "Distribution" };
                    bool isStrictPattern = !string.IsNullOrEmpty(ctx.VisualPattern) &&
                                           exemptPatterns.Contains(ctx.VisualPattern, StringComparer.OrdinalIgnoreCase);

                    bool looksLikeMap = false;

                    // Only scan for "Accidental Maps" if it's a generic pattern (e.g. Ranking/Table)
                    if (!isHero && !isStrictPattern)
                    {
                        looksLikeMap = DetectLatLonSignatures(ctx.QueryResult);
                    }
                    // -------------------------------------------------------

                    if (isHero)
                    {
                        await AnalyzeHeroSmartAsync(ctx);
                    }
                    else if (isMapPattern || looksLikeMap)
                    {
                        await AnalyzeGeospatialRolesAsync(ctx);
                    }
                    else
                    {
                        // Standard Trend/Bar/Table/Scatter Analysis
                        await AnalyzeGeneralDatasetAsync(ctx);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Analysis failed for {Title}", ctx.QueryResult?.Title);
                }
            });

            await Task.WhenAll(tasks);
            return contexts;
        }

        // ---------------------------------------------------------------------
        // STRATEGY 1: GENERAL DATASET (Tables, Bars, Lines, Scatter)
        // ---------------------------------------------------------------------
        private async Task AnalyzeGeneralDatasetAsync(ExecutedQueryContext ctx)
        {
            var query = ctx.QueryResult;
            var columns = query.Output.Columns.Data.Select(c => c.Name).ToList();

            // Take sample for AI
            var rows = query.Output.Rows.Data.Take(3).ToList();
            var jsonSample = JsonSerializer.Serialize(new { Columns = columns, Rows = rows });

            var prompt = $@"
                You are a Data Analyst. Analyze this dataset for the widget ""{query.Title}"".
                
                # DATA SAMPLE
                {jsonSample}

                # TASK
                1. **Insight:** Generate a single sentence summary of the main trend or outlier.
                2. **Format Detection:** For EACH column, determine Semantic Format ('Currency', 'Percent', 'Date', 'Number', 'String').

                # OUTPUT FORMAT (JSON)
                {{
                   ""insight"": ""Revenue increased by 15%."",
                   ""columnFormats"": {{ ""OrderDate"": ""Date"", ""TotalRevenue"": ""Currency"" }}
                }}
            ";

            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "insight-generation-tool");
            var result = ParseAiJson(response);

            //if (result.ContainsKey("insight")) ctx.Insight = result["insight"].ToString();
            if (result.ContainsKey("columnFormats")) ApplyFormatsToColumns(ctx.QueryResult, result["columnFormats"]);
        }

        // ---------------------------------------------------------------------
        // STRATEGY 2: INTELLIGENT HERO (KPI vs GAUGE)
        // ---------------------------------------------------------------------
        private async Task AnalyzeHeroSmartAsync(ExecutedQueryContext ctx)
        {
            var result = ctx.QueryResult;
            var rows = result.Output.Rows.Data;
            var cols = result.Output.Columns.Data;

            // Heuristic to find the "Metric" column
            int valIdx = -1;
            for (int i = 0; i < cols.Count; i++) { if (IsNumeric(cols[i].Type)) { valIdx = i; break; } }
            if (valIdx == -1 && cols.Count > 0) valIdx = cols.Count - 1;

            // Math Calculation (Trend/Percent)
            var (kpiValue, trendDir, percentChange) = CalculateLocalKpiMath(rows, valIdx, cols);
            var rowValues = rows.FirstOrDefault() ?? new List<object>();

            var prompt = $@"
                I have a Hero Widget: ""{result.Title}"".
                Column Metadata: [{string.Join(", ", cols.Select(c => c.Name))}]
                Row Data: [{string.Join(", ", rowValues)}]

                DECISION REQUIRED:
                1. **Format:** Is this 'Currency', 'Percent', 'Number', or 'String'?
                2. **Sentiment:** If trend is '{trendDir}', is this 'positive' or 'negative'? 
                3. **Visualization Type:** 
                   - If data represents Progress against Target/Budget, select 'gauge'.
                   - Otherwise, select 'kpi'.

                Return JSON: {{ ""format"": ""Currency"", ""sign"": ""positive"", ""chartType"": ""kpi"" }}
            ";

            var aiResponse = await _openAIService.GetChatCompletionForComponentAsync(prompt, "insight-generation-tool");
            var decision = ParseAiJson(aiResponse);

            // Apply AI Decisions
            string detectedFormat = decision.GetValueOrDefault("format", "Number").ToString();
            cols[valIdx].Format = detectedFormat;
            cols[valIdx].Kind = "Metric";

            string sign = decision.GetValueOrDefault("sign", "neutral").ToString();
            string recommendedChart = decision.GetValueOrDefault("chartType", "kpi").ToString().ToLowerInvariant();

            // Set Chart Type
            if (recommendedChart == "gauge") ctx.QueryResult.RecommendedChartType = "gauge";
            else ctx.QueryResult.RecommendedChartType = "kpi";

            // Save Insight
            var insightPayload = new { value = kpiValue, trend = trendDir, sign = sign, percentChange = percentChange, format = detectedFormat };
            //ctx.Insight = JsonSerializer.Serialize(insightPayload);
        }

        // ---------------------------------------------------------------------
        // STRATEGY 3: GEOSPATIAL MAPPING
        // ---------------------------------------------------------------------
        private async Task AnalyzeGeospatialRolesAsync(ExecutedQueryContext ctx)
        {
            var query = ctx.QueryResult;
            var columns = query.Output.Columns.Data.Select(c => c.Name).ToList();
            var rows = query.Output.Rows.Data.Take(3).ToList();
            var jsonSample = JsonSerializer.Serialize(new { Columns = columns, Rows = rows });

            // --- FIX 2: RANGE CHECK IN PROMPT ---
            var prompt = $@"
                You are a GIS Specialist. Verify if this data is suitable for a Map.
                
                # DATA SAMPLE
                {jsonSample}

                # CRITICAL VALIDATION
                1. **Range Check:** Real coordinates are small numbers (Lat: -90 to 90, Lon: -180 to 180). 
                   - If data contains large numbers (e.g. 100,000), it is REVENUE/VOLUME, NOT coordinates.
                   - In that case, return {{ ""isGeospatial"": false }}.
                2. **Format:** If valid, identify indices for Lat, Lon, and Value metric.

                # OUTPUT FORMAT (JSON)
                {{
                   ""isGeospatial"": true,
                   ""latIndex"": 0,
                   ""lonIndex"": 1,
                   ""valueIndex"": 3,
                   ""valueFormat"": ""Currency""
                }}
            ";

            var response = await _openAIService.GetChatCompletionForComponentAsync(prompt, "insight-generation-tool");
            var analysis = ParseAiJson(response);

            if (bool.TryParse(analysis.GetValueOrDefault("isGeospatial", "false").ToString(), out bool isGeo) && isGeo)
            {
                int latIdx = int.Parse(analysis["latIndex"].ToString());
                int lonIdx = int.Parse(analysis["lonIndex"].ToString());
                int valIdx = int.Parse(analysis["valueIndex"].ToString());
                string fmt = analysis.GetValueOrDefault("valueFormat", "Number").ToString();

                var cols = ctx.QueryResult.Output.Columns.Data;
                if (latIdx < cols.Count) cols[latIdx].Kind = "Latitude";
                if (lonIdx < cols.Count) cols[lonIdx].Kind = "Longitude";
                if (valIdx < cols.Count) { cols[valIdx].Kind = "Metric"; cols[valIdx].Format = fmt; }

                ctx.QueryResult.RecommendedChartType = "map";
                //ctx.Insight = JsonSerializer.Serialize(analysis);
            }
            else
            {
                // Fallback to general if AI realizes it's not a map
                await AnalyzeGeneralDatasetAsync(ctx);
            }
        }

        // ---------------------------------------------------------------------
        // COMPACT HELPERS (This is why the file is shorter!)
        // ---------------------------------------------------------------------

        private void ApplyFormatsToColumns(QueryModel query, object formatsObj)
        {
            try
            {
                var formatDict = JsonSerializer.Deserialize<Dictionary<string, string>>(formatsObj.ToString());
                var cols = query.Output.Columns.Data;
                foreach (var kvp in formatDict)
                {
                    var col = cols.FirstOrDefault(c => c.Name.Equals(kvp.Key, StringComparison.OrdinalIgnoreCase));
                    if (col != null)
                    {
                        col.Format = kvp.Value;
                        if (kvp.Value == "Currency" || kvp.Value == "Percent") col.Kind = "Metric";
                        if (kvp.Value == "Date") col.Kind = "Time";
                    }
                }
            }
            catch { }
        }

        private (double val, string trend, string pct) CalculateLocalKpiMath(List<List<object>> rows, int valIdx, List<ColumnInfo> cols)
        {
            if (rows.Count == 0) return (0, "flat", "");
            double GetVal(List<object> r) => (r.Count > valIdx && double.TryParse(r[valIdx]?.ToString(), out double d)) ? d : 0;

            bool isTime = cols.Any(c => c.Kind == "Time");
            // Condensed ternary logic for Current/Prev
            double current = isTime ? GetVal(rows.Last()) : rows.Sum(r => GetVal(r));
            double prev = isTime && rows.Count > 1 ? GetVal(rows[rows.Count - 2]) : 0;

            string trend = "flat";
            string pct = "";
            if (prev != 0)
            {
                double chg = (current - prev) / Math.Abs(prev);
                pct = (chg * 100).ToString("0.0") + "%";
                trend = current > prev ? "up" : (current < prev ? "down" : "flat");
            }
            return (current, trend, pct);
        }

        private Dictionary<string, object> ParseAiJson(string json)
        {
            try
            {
                var clean = json.Trim();
                if (clean.StartsWith("```json")) clean = clean.Substring(7);
                else if (clean.StartsWith("```")) clean = clean.Substring(3);
                if (clean.EndsWith("```")) clean = clean.Substring(0, clean.Length - 3);

                int start = clean.IndexOf('{');
                int end = clean.LastIndexOf('}');
                if (start >= 0 && end > start) clean = clean.Substring(start, end - start + 1);

                return JsonSerializer.Deserialize<Dictionary<string, object>>(clean, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Dictionary<string, object>();
            }
            catch { return new Dictionary<string, object>(); }
        }

        // --- FIX 3: Strict Lat/Lon Keywords ---
        private bool DetectLatLonSignatures(QueryModel query)
        {
            var cols = query.Output.Columns.Data;
            // Strict keywords only (removed partial matches like "Contains('lat')")
            var latKeywords = new[] { "latitude", "lat", "geo_lat" };
            var lonKeywords = new[] { "longitude", "lon", "lng", "geo_lon" };

            // Logic: Must match Exactly OR end with _lat (e.g. end_lat). 
            // This avoids "relation" or "cumulative".
            bool hasLat = cols.Any(c => latKeywords.Any(k => c.Name.Equals(k, StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith($"_{k}", StringComparison.OrdinalIgnoreCase)));
            bool hasLon = cols.Any(c => lonKeywords.Any(k => c.Name.Equals(k, StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith($"_{k}", StringComparison.OrdinalIgnoreCase)));

            return hasLat && hasLon;
        }

        private bool IsNumeric(string type) => type != null && (type.Contains("int") || type.Contains("double") || type.Contains("decimal") || type.Contains("number"));

        private List<ExecutedQueryContext> DeserializeContexts(object obj)
        {
            if (obj is List<ExecutedQueryContext> list) return list;
            if (obj is JsonElement json)
                return JsonSerializer.Deserialize<List<ExecutedQueryContext>>(json.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new List<ExecutedQueryContext>();
        }
    }
}