using System.Reflection;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using G = ValuePulse.Backend.Models.Graph.Semantic;

namespace GroundTests;

public class AnalysisOpportunityTests
{
    [Fact]
    public void Flows_keep_the_twelve_busiest_nodes_and_drop_self_links()
    {
        // a hub with 20 spokes of falling weight, plus one link between two small spokes
        var rows = Enumerable.Range(0, 20).Select(i => new List<object> { "HUB", $"S{i}", 100.0 - i }).ToList();
        rows.Add(new() { "S18", "S19", 5.0 }); // both fold into Other: a self-link, dropped
        var folded = (List<List<object>>)typeof(ViewBuilderHelper).GetMethod("FoldFlows", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { rows, 0, 1, 2, 12 })!;
        var nodes = folded.SelectMany(r => new[] { r[0]!.ToString(), r[1]!.ToString() }).Distinct().ToList();
        Assert.Equal(13, nodes.Count);                       // HUB + 11 spokes + Other
        var other = folded.Single(r => r[1]!.ToString() == "Other");
        Assert.Equal(Enumerable.Range(11, 9).Sum(i => 100.0 - i), (double)other[2]!); // spokes 11..19 summed
        Assert.DoesNotContain(folded, r => r[0]!.ToString() == r[1]!.ToString());
    }

    [Fact]
    public void A_weekday_widget_gets_its_hour_and_becomes_a_heatmap_pattern()
    {
        var ctx = new OrchestrationContext();
        var col = "industry.airlines.maintenance_event.start_time";
        var (wd, _) = AnalysisOpportunities.PatternExpressions(ctx, col);
        var w = new DashboardSuggestion
        {
            Title = "Maintenance Events by Start Weekday", LayoutRole = "Driver", VisualPattern = "Ranking",
            Dimensions = new() { new DimensionInfo { Id = "weekday", Name = "Weekday", SqlAlias = "weekday", Expression = wd, SourceTableId = "M" } },
        };
        AnalysisOpportunities.CompletePatterns(ctx, w);
        Assert.Equal("lpad(cast(hour(industry.airlines.maintenance_event.start_time) as string), 2, '0')", w.Dimensions[1].Expression);
        Assert.Equal("Composition", w.VisualPattern);
        Assert.Equal("Maintenance Events by Start Weekday and Hour", w.Title);
    }

    [Fact]
    public void Two_lookups_of_one_table_are_a_flow()
    {
        G.Dimension D(string n) => new() { Name = n, Label = n, Expression = n, DataType = "string" };
        var ctx = new OrchestrationContext
        {
            SemanticViews = new()
            {
                new G.SemanticViewVertex
                {
                    TableId = "F", Measures = new() { new G.Measure { Name = "total_flights", Expression = "COUNT(*)" } },
                    Relationships = new()
                    {
                        new G.Relationship { TargetTableId = "A", JoinExpression = "LEFT JOIN db.s.airport ON db.s.flight.departure_airport = db.s.airport.airport_code" },
                        new G.Relationship { TargetTableId = "A", JoinExpression = "LEFT JOIN db.s.airport ON db.s.flight.arrival_airport = db.s.airport.airport_code" },
                    },
                },
                new G.SemanticViewVertex { TableId = "A", Dimensions = new() { D("airport_code"), D("city") } },
            },
        };
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => true);
        var flow = Assert.Single(AnalysisOpportunities.Find(ctx), o => o.Kind == "Flow");
        Assert.Contains("\"j_departure_airport|city\"", flow.Text);
        Assert.Contains("\"j_arrival_airport|city\"", flow.Text);
        Assert.Contains("`total_flights`", flow.Text);
    }

    [Fact]
    public void A_semantic_weekday_field_on_a_timestamp_gets_the_hour_and_one_on_a_date_does_not()
    {
        G.Dimension D(string n, string e) => new() { Name = n, Label = n, Expression = e, DataType = "string" };
        var ctx = new OrchestrationContext
        {
            SemanticViews = new() { new G.SemanticViewVertex { TableId = "M", Dimensions = new() { D("start_day_of_week", "date_format(start_time, 'E')"), D("booking_day_of_week", "date_format(booking_date, 'E')") } } },
            ScopedMetadata = new() { new ValuePulse.Backend.Models.AI.TableEmbeddingDto
            {
                TableVertex = new ValuePulse.Backend.Models.Graph.TableVertex { Key = "M" },
                ColumnsWithProfiles = new()
                {
                    new() { Column = new ValuePulse.Backend.Models.Graph.ColumnVertex { Name = "start_time", DataType = "TIMESTAMP" } },
                    new() { Column = new ValuePulse.Backend.Models.Graph.ColumnVertex { Name = "booking_date", DataType = "DATE" } },
                },
            } },
        };
        DashboardSuggestion W(string id) => new() { Title = "Events by Weekday", LayoutRole = "Driver", Dimensions = new() { new DimensionInfo { Id = id, Name = "Weekday", SourceTableId = "M" } } };
        var ts = W("start_day_of_week"); AnalysisOpportunities.CompletePatterns(ctx, ts);
        Assert.Equal("lpad(cast(hour(start_time) as string), 2, '0')", ts.Dimensions[1].Expression);
        var date = W("booking_day_of_week"); AnalysisOpportunities.CompletePatterns(ctx, date);
        Assert.Single(date.Dimensions);
    }

    [Fact]
    public void Weekdays_sort_monday_first_and_hours_are_categories()
    {
        var rank = typeof(ViewBuilderHelper).GetMethod("WeekdayRank", BindingFlags.Static | BindingFlags.NonPublic)!;
        int R(string v) => (int)rank.Invoke(null, new object[] { v })!;
        Assert.Equal(0, R("Monday")); Assert.Equal(6, R("Sun")); Assert.Equal(4, R("5 Fri")); Assert.Equal(-1, R("Montreal")); Assert.Equal(-1, R("SEA"));
        var ds = new ValuePulse.Backend.Models.API.BI.ChartDataset
        {
            Dimensions = new() { new() { Name = "weekday", Type = "ordinal" }, new() { Name = "hour_of_day", Type = "ordinal" }, new() { Name = "events", Type = "number" } },
            Source = new() { new() { "Friday", "00", 1.0 }, new() { "Monday", "01", 2.0 }, new() { "Monday", "00", 3.0 } },
        };
        var shaped = (ValuePulse.Backend.Models.API.BI.ChartDataset)typeof(ViewBuilderHelper).GetMethod("ShapeForChart", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { ds, "heatmap" })!;
        Assert.Equal(new[] { "Monday", "Monday", "Friday" }, shaped.Source.Select(r => r[0]!.ToString()));
        Assert.Matches(ColumnClassifierRegex(), "hour_of_day");
    }

    static System.Text.RegularExpressions.Regex ColumnClassifierRegex() =>
        (System.Text.RegularExpressions.Regex)typeof(ColumnClassifier).GetField("OrdinalName", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}
