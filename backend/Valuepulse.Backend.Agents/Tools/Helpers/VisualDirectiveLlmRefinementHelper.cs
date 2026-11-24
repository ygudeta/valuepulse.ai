using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tools.Helpers
{
    /// <summary>
    /// Optional LLM pass to refine <see cref="AxisMapping"/> (and short headline) for non-KPI dashboard widgets,
    /// with bounded concurrency and staggered starts to reduce OpenAI rate-limit pressure.
    /// </summary>
    public sealed class VisualDirectiveLlmRefinementHelper
    {
        /// <summary>Max concurrent OpenAI calls across this refinement batch.</summary>
        private const int MaxConcurrentLlmCalls = 4;

        /// <summary>Delay before each task attempts the semaphore (spreads request starts).</summary>

        private readonly OpenAIService _openAIService;
        private readonly ILogger<VisualDirectiveLlmRefinementHelper> _logger;


        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public VisualDirectiveLlmRefinementHelper(
            OpenAIService openAIService,
            ILogger<VisualDirectiveLlmRefinementHelper> logger)
        {
            _openAIService = openAIService;
            _logger = logger;
        }

        /// <summary>
        /// Refines directives in-place for contexts that pass <see cref="ShouldRefine"/>.
        /// </summary>
        public async Task RefineNonKpiDirectivesAsync(IReadOnlyList<ExecutedQueryContext> contexts, AiModelRequestContext aiContext = null)
        {
            if (contexts == null || contexts.Count == 0)
                return;

            // Per-request gate: a static one made every user's dashboard queue behind everyone else's.
            using var gate = new SemaphoreSlim(MaxConcurrentLlmCalls, MaxConcurrentLlmCalls);
            await Task.WhenAll(contexts.Select(ctx => RefineOneWithGateAsync(ctx, gate, aiContext)));
        }

        private async Task RefineOneWithGateAsync(ExecutedQueryContext ctx, SemaphoreSlim gate, AiModelRequestContext aiContext)
        {
            if (!ShouldRefine(ctx))
                return;

            try
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await RefineDirectiveAsync(ctx, aiContext).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Visual directive LLM refinement skipped for widget '{Title}'.", ctx.QueryResult?.Title);
            }
        }

        internal static bool ShouldRefine(ExecutedQueryContext ctx)
        {
            if (ctx?.Directive == null || ctx.QueryResult?.Output?.Columns?.Data == null)
                return false;

            var t = ctx.Directive.ChartType?.Trim();
            if (string.IsNullOrEmpty(t))
                return false;

            // Scalar / geo / empty-table paths: keep deterministic directive only.
            if (string.Equals(t, "kpi", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "gauge", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "map", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "table", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        private async Task RefineDirectiveAsync(ExecutedQueryContext ctx, AiModelRequestContext aiContext)
        {
            var cols = ctx.QueryResult.Output.Columns.Data;
            var rows = ctx.QueryResult.Output.Rows?.Data;
            if (cols == null || !cols.Any())
                return;

            var classified = ColumnClassifier.Classify(cols, rows ?? new List<List<object>>());
            var baseline = ctx.Directive;
            var columnNames = new HashSet<string>(cols.Select(c => c.Name), StringComparer.OrdinalIgnoreCase);

            var prompt = BuildPrompt(ctx, baseline, classified, cols);
            var raw = await _openAIService.GetChatCompletionAsync(prompt, aiContext ?? new AiModelRequestContext { ComponentId = "chart-directive-refinement" }).ConfigureAwait(false);
            var json = LlmJsonHelper.ExtractJsonBlock(raw);
            if (string.IsNullOrWhiteSpace(json))
            {
                _logger.LogDebug("LLM returned no JSON for directive refinement: {Title}", ctx.QueryResult.Title);
                return;
            }

            LlmAxisRefinementDto parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<LlmAxisRefinementDto>(json, JsonOpts);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse LLM axis refinement JSON for {Title}", ctx.QueryResult.Title);
                return;
            }

            if (parsed == null)
                return;

            baseline.AxisMapping ??= new AxisMapping();

            if (!string.IsNullOrWhiteSpace(parsed.XAxisColumn) && columnNames.Contains(parsed.XAxisColumn))
                baseline.AxisMapping.XAxisColumn = parsed.XAxisColumn;

            if (parsed.YAxisColumns != null && parsed.YAxisColumns.Count > 0)
            {
                var ys = parsed.YAxisColumns.Where(n => !string.IsNullOrWhiteSpace(n) && columnNames.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (ys.Count > 0)
                    baseline.AxisMapping.YAxisColumns = ys;
            }

            if (!string.IsNullOrWhiteSpace(parsed.SeriesColumn) && columnNames.Contains(parsed.SeriesColumn))
                baseline.AxisMapping.SeriesColumn = parsed.SeriesColumn;

            if (!string.IsNullOrWhiteSpace(parsed.SizeColumn) && columnNames.Contains(parsed.SizeColumn))
                baseline.AxisMapping.SizeColumn = parsed.SizeColumn;

            if (!string.IsNullOrWhiteSpace(parsed.HeadlineInsight))
                baseline.HeadlineInsight = parsed.HeadlineInsight.Trim();
        }

        private static string BuildPrompt(
            ExecutedQueryContext ctx,
            VisualDirective baseline,
            List<ClassifiedColumn> classified,
            List<ColumnInfo> cols)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You refine chart axis mapping for a BI widget. Output ONLY valid JSON, no markdown.");
            sb.AppendLine("Rules:");
            sb.AppendLine("- Use ONLY column names from the provided list (exact spelling).");
            sb.AppendLine("- Do not invent columns.");
            sb.AppendLine("- Prefer filling X with a time or category dimension when the chart is line/area/bar.");
            sb.AppendLine("- Y holds numeric measures.");
            sb.AppendLine("- seriesColumn: optional breakdown dimension (e.g. second dimension for grouped bars).");
            sb.AppendLine("- sizeColumn: only for scatter/bubble when a third metric encodes bubble size.");
            sb.AppendLine();
            sb.AppendLine("JSON schema:");
            sb.AppendLine("{\"xAxisColumn\": string|null,\"yAxisColumns\": string[],\"seriesColumn\": string|null,\"sizeColumn\": string|null,\"headlineInsight\": string|null}");
            sb.AppendLine();
            sb.AppendLine($"Widget title: {ctx.QueryResult?.Title}");
            sb.AppendLine($"Visual pattern: {ctx.VisualPattern}");
            sb.AppendLine($"Layout role: {ctx.LayoutRole}");
            sb.AppendLine($"Baseline chartType: {baseline.ChartType}");
            sb.AppendLine("Baseline axis mapping:");
            sb.AppendLine(JsonSerializer.Serialize(baseline.AxisMapping, JsonOpts));
            sb.AppendLine();
            sb.AppendLine("Columns (name | sql type | classifier role):");
            foreach (var c in cols)
            {
                var cc = classified.FirstOrDefault(x => x.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
                var role = cc?.Classification.ToString() ?? "?";
                sb.AppendLine($"  - {c.Name} | {c.Type} | {role}");
            }

            return sb.ToString();
        }

        private sealed class LlmAxisRefinementDto
        {
            public string XAxisColumn { get; set; }
            public List<string> YAxisColumns { get; set; }
            public string SeriesColumn { get; set; }
            public string SizeColumn { get; set; }
            public string HeadlineInsight { get; set; }
        }
    }
}
