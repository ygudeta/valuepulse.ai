using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// Enriches widget <see cref="Models.API.BI.Metrics"/> for BI board responses: first from the widget's own
    /// <c>measures</c>/<c>dimensions</c> arrays, then (when available) from orchestration semantics as fallback.
    /// </summary>
    public static class WidgetBoardMetricsEnrichmentHelper
    {
        public static void EnrichBoardWidgets(BoardVertex? board, OrchestrationContext? context)
        {
            if (board?.Widgets == null) return;

            foreach (var widget in board.Widgets)
            {
                if (widget?.Metrics == null) continue;

                WidgetMetricsCatalogMergeHelper.MergeFromWidgetMeasuresAndDimensions(widget);

                if (context == null) continue;

                ChartMetricsHydrationHelper.Hydrate(widget.Metrics, component: null, context);
                WidgetDatasetFriendlyLabelsHelper.ApplyDatasetFriendlyLabels(
                    widget,
                    component: null,
                    context,
                    usedTableIds: null,
                    fallbackToAllDatasetsWhenUnscoped: true);
            }
        }
    }
}
