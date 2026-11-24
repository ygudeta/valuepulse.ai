namespace ValuePulse.Backend.API.Hubs.Mapper
{

    public enum ChartType
    {
        Kpi, Table, Bar, Line, Pie, Scatter, Radar, Gauge, Heatmap, Sankey,
        Waterfall, Funnel, Treemap, Bubble, Candlestick, Sunburst, Histogram, Boxplot
    }

    public class VisualizationComponentModel
    {
        public ChartType Type { get; set; }
        public string Title { get; set; }
        public object Data { get; set; }
        public string ExecutedSql { get; set; }
        public long ExecutionTimeMs { get; set; }
    }

    //--- Data Payloads for Each Chart Type ---

    public class KpiData { public object Value { get; set; } }
    public class TableData { public List<string> Columns { get; set; } public List<List<object>> Rows { get; set; } }
    public class SeriesChartData { public List<string> Legend { get; set; } = new(); public List<string> Categories { get; set; } public List<ChartSeries> Series { get; set; } = new(); }
    public class ChartSeries { public string Name { get; set; } public List<object> Data { get; set; } }
    public class PieChartData { public List<PieSlice> Data { get; set; } = new(); }
    public class PieSlice { public string Name { get; set; } public object Value { get; set; } }
    public class ScatterPlotData { public List<List<object>> Data { get; set; } }
    public class RadarChartData { public List<RadarIndicator> Indicators { get; set; } = new(); public List<RadarSeries> Series { get; set; } = new(); }
    public class RadarIndicator { public string Name { get; set; } }
    public class RadarSeries { public string Name { get; set; } public List<object> Value { get; set; } }
    public class GaugeData { public object Value { get; set; } public string Name { get; set; } }
    public class HeatmapData { public List<string> XLabels { get; set; } public List<string> YLabels { get; set; } public List<List<object>> Data { get; set; } public double MaxValue { get; set; } }
    public class SankeyData { public List<SankeyNode> Nodes { get; set; } = new(); public List<SankeyLink> Links { get; set; } = new(); }
    public class SankeyNode { public string Name { get; set; } }
    public class SankeyLink { public string Source { get; set; } public string Target { get; set; } public object Value { get; set; } }
    public class WaterfallData { public List<string> Categories { get; set; } public List<object> Data { get; set; } }
    public class FunnelData { public List<FunnelStep> Data { get; set; } = new(); }
    public class FunnelStep { public string Name { get; set; } public object Value { get; set; } }
    public class TreemapData { public List<TreemapNode> Data { get; set; } = new(); }
    public class TreemapNode { public string Name { get; set; } public object Value { get; set; } }
    public class BubbleChartData { public List<List<object>> Data { get; set; } }
    public class CandlestickData { public List<string> Categories { get; set; } public List<List<object>> Data { get; set; } }
    public class SunburstData { public List<SunburstNode> Data { get; set; } = new(); }
    public class SunburstNode { public string Name { get; set; } public object Value { get; set; } public List<SunburstNode> Children { get; set; } }
    public class HistogramData { public string XAxisName { get; set; } public List<string> Bins { get; set; } public List<double> Counts { get; set; } }
    public class BoxplotData { public string YAxisName { get; set; } public List<string> Categories { get; set; } public List<List<double>> Data { get; set; } }


}
