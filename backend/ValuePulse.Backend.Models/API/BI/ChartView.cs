using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.API.BI
{
    public class ChartView
    {
        [JsonPropertyName("type")]
        public ChartType Type { get; set; }
        [JsonPropertyName("dataset")]
        public ChartDataset Dataset { get; set; } = new();
        [JsonPropertyName("tree")]
        public List<ChartTreeItem>? Tree { get; set; }
        [JsonPropertyName("graph")]
        public ChartGraph? Graph { get; set; }
        [JsonPropertyName("encode")]
        public ChartEncode? Encode { get; set; }

        /// <summary>Points the analyst marks on the chart (e.g. where the data feed changed).</summary>
        [JsonPropertyName("annotations")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ChartAnnotation>? Annotations { get; set; }

        /// <summary>Emphasis: the first N rows are the answer (the worst / best / top ones) and are drawn in colour, the rest in grey.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("emphasis")]
        public int? Emphasis { get; set; }
    }

    public class ChartAnnotation
    {
        /// <summary>The x (category/time) value to mark.</summary>
        [JsonPropertyName("x")]
        public string X { get; set; } = "";

        [JsonPropertyName("label")]
        public string Label { get; set; } = "";

        /// <summary>"warning" | "note"</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "note";
    }

    public class ChartDataset
    {
        [JsonPropertyName("dimensions")]
        public List<ChartDimension> Dimensions { get; set; } = new();
        // Represents Array<Array<string | number>>. 
        // Using object to allow both string and numeric types.
        [JsonPropertyName("source")]
        public List<List<object>> Source { get; set; } = new();
    }

    public class ChartDimension
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
        // Fallback is "number"
        [JsonPropertyName("type")]
        public string Type { get; set; } = "number";

        /// <summary>Business name for legends and tooltips (the column name is a SQL alias).</summary>
        [JsonPropertyName("displayName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DisplayName { get; set; }

        /// <summary>"percent" (0-1 values), "percent100" (already 0-100), "currency" or "number".</summary>
        [JsonPropertyName("format")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Format { get; set; }
    }


    public class Basic // Placeholder for VPTypeEntities.Basic
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }
        [JsonPropertyName("name")]
        public string Name { get; set; }
    }

    public enum ColorNamed
    {
        Red, Blue, Green, Yellow, Black, White // Add values as per VPTypeEnums.ColorNamed
    }

    // --- MapView ---

    public class MapView
    {
        [JsonPropertyName("static")]
        public List<StaticMapItem>? Static { get; set; }

        [JsonPropertyName("moving")]
        public List<MovingMapItem>? Moving { get; set; }
    }

    public class StaticMapItem : Basic
    {
        [JsonPropertyName("color")]
        public string? Color { get; set; }
        [JsonPropertyName("symbol")]
        public string? Symbol { get; set; }
        [JsonPropertyName("scale")]
        public double? Scale { get; set; }

        // TS Tuples [lat, lon] are best represented as an array or a custom LatLon object
        [JsonPropertyName("latlon")]
        public string[] LatLon { get; set; } = new string[2];

        [JsonPropertyName("extra")]
        public List<string>? Extra { get; set; } // HTMLMarkup is string
    }

    public class MovingMapItem : Basic
    {
        [JsonPropertyName("color")]
        public ColorNamed? Color { get; set; }
        [JsonPropertyName("symbol")]
        public string? Symbol { get; set; }
        [JsonPropertyName("positions")]
        public List<MovingPosition> Positions { get; set; } = new();
    }

    public class MovingPosition
    {
        [JsonPropertyName("latlon")]
        public string[] LatLon { get; set; } = new string[2];
        [JsonPropertyName("time")]
        public DateTime Time { get; set; }
        [JsonPropertyName("extra")]
        public List<string>? Extra { get; set; }
    }

    // --- TreeView ---

    public class TreeView
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
        [JsonPropertyName("value")]
        public double? Value { get; set; }
        // children was untyped in TS, but context suggests it's recursive
        [JsonPropertyName("children")]
        public List<TreeView>? Children { get; set; }
    }

    // --- ChartView & Enums ---

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ChartType
    {
        bar, line, area, combo, pie, donut, gauge, radar, scatter,
        tree, sankey, funnel, candle, graph, chord, heatmap,
        boxplot, treemap, sunburst, bubble
    }


    public class ChartTreeItem
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("value")]
        public double? Value { get; set; }

        [JsonPropertyName("children")]
        public List<ChartTreeItem>? Children { get; set; }

        [JsonPropertyName("collapsed")]
        public bool? Collapsed { get; set; }
    }

    public class ChartGraph
    {
        [JsonPropertyName("categories")]
        public List<GraphCategory> Categories { get; set; } = new();

        [JsonPropertyName("links")]
        public List<GraphLink> Links { get; set; } = new();

        [JsonPropertyName("nodes")]
        public List<GraphNode> Nodes { get; set; } = new();
    }

    public class GraphCategory
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    public class GraphLink
    {
        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        [JsonPropertyName("target")]
        public string Target { get; set; } = string.Empty;
    }

    public class GraphNode
    {
        [JsonPropertyName("category")]
        public object Category { get; set; } = default!; // Can be string or int

        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("value")]
        public double Value { get; set; }
    }

    public class ChartEncode
    {
        [JsonPropertyName("tooltip")]
        public List<object>? Tooltip { get; set; }

        [JsonPropertyName("x")]
        public List<object>? X { get; set; }

        [JsonPropertyName("y")]
        public List<object>? Y { get; set; }

        [JsonPropertyName("single")]
        public List<object>? Single { get; set; }

        [JsonPropertyName("radius")]
        public List<object>? Radius { get; set; }

        [JsonPropertyName("angle")]
        public List<object>? Angle { get; set; }

        [JsonPropertyName("lng")]
        public List<object>? Lng { get; set; }

        [JsonPropertyName("lat")]
        public List<object>? Lat { get; set; }

        [JsonPropertyName("value")]
        public object? Value { get; set; } // Can be List<object> or single number

        [JsonPropertyName("itemName")]
        public List<object>? ItemName { get; set; }

        [JsonPropertyName("source")]
        public int? Source { get; set; }

        [JsonPropertyName("target")]
        public int? Target { get; set; }
    }

    // --- TableView ---
    public class TableView
    {
        [JsonPropertyName("columns")]
        public List<string> Columns { get; set; } = new();

        [JsonPropertyName("rows")]
        public List<List<string>> Rows { get; set; } = new();

        [JsonPropertyName("limit")]
        public int? Limit { get; set; }
    }
}
