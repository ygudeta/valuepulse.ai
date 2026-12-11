using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>
/// The chart and tiles of a data answer tell one story: the chart plots the measure the headline and tiles count (the
/// disruptions sum, not flight_count), tiles that say nothing are dropped (at most four), and the tiles name the
/// result's real grouping (routes, not the previous answer's flight dates).
/// </summary>
public class AnswerTilesChartTests
{
    private static AnswerFigures Disruptions() => new()
    {
        Measure = "Flight disruptions", Rows = 7, Total = 90, Average = 12.86, Max = 16, MaxLabel = "2026-09-02", Min = 9, MinLabel = "2026-09-05",
        Top5Share = 0.789, Columns = new() { "cancelled_flight_count", "delayed_arrival_count" },
    };

    [Fact]
    public void A_ranking_by_a_sum_charts_that_sum_not_another_column()
    {
        var d = new VisualDirective { ChartType = "bar", AxisMapping = new AxisMapping { XAxisColumn = "flight_date", YAxisColumns = new() { "flight_count" } }, PlotOnly = new() { "flight_count" } };
        var cols = new[] { "flight_date", "flight_count", "cancelled_flight_count", "delayed_arrival_count" };

        AnswerFiguresCheck.AlignChart(d, Disruptions(), cols).Should().BeTrue();

        d.PlotSum.Should().NotBeNull();
        d.PlotSum!.Value.Name.Should().Be("Flight disruptions");
        d.PlotSum.Value.Columns.Should().Equal("cancelled_flight_count", "delayed_arrival_count");
        d.PlotOnly.Should().Equal("Flight disruptions");
    }

    [Fact]
    public void The_chart_dataset_gets_the_sum_as_its_own_measure()
    {
        var ds = new ChartDataset();
        ds.Dimensions.AddRange(new[]
        {
            new ChartDimension { Name = "flight_date", Type = "time" },
            new ChartDimension { Name = "flight_count", Type = "number" },
            new ChartDimension { Name = "cancelled_flight_count", Type = "number" },
            new ChartDimension { Name = "delayed_arrival_count", Type = "number" },
        });
        ds.Source.Add(new List<object> { "2026-09-02", 62L, 1L, 15L });
        ds.Source.Add(new List<object> { "2026-09-05", 58L, 0L, 9L });

        var shaped = ViewBuilderHelper.WithSum(ds, ("Flight disruptions", new List<string> { "cancelled_flight_count", "delayed_arrival_count" }));

        shaped.Dimensions.Last().Name.Should().Be("Flight disruptions");
        shaped.Source.Select(r => Convert.ToDouble(r.Last())).Should().Equal(16, 9);
    }

    [Fact]
    public void A_single_measure_chart_follows_the_tiles_measure()
    {
        var d = new VisualDirective { ChartType = "bar", AxisMapping = new AxisMapping { YAxisColumns = new() { "flight_count" } } };
        var f = new AnswerFigures { Measure = "Cancelled flights", Columns = new() { "cancelled_flight_count" } };
        AnswerFiguresCheck.AlignChart(d, f, new[] { "airport", "flight_count", "cancelled_flight_count" }).Should().BeTrue();
        d.PlotOnly.Should().Equal("cancelled_flight_count");
        // a KPI or a split chart is left alone
        var kpi = new VisualDirective { ChartType = "kpi" };
        AnswerFiguresCheck.AlignChart(kpi, f, new[] { "cancelled_flight_count" }).Should().BeFalse();
    }

    [Fact]
    public void Pointless_tiles_are_dropped_and_at_most_four_remain()
    {
        var f = AnswerFiguresCheck.Trim(Disruptions())!;
        // "Flight dates 7" is just the grouping's size
        f.HideRows.Should().BeTrue();
        new[] { f.Total, f.Average, f.Max, f.Min, f.Top5Share }.Count(v => v != null).Should().BeLessThanOrEqualTo(4);
        f.Top5Share.Should().BeNull();
        f.Total.Should().Be(90);
        f.Max.Should().Be(16);
    }

    [Fact]
    public void Top_five_share_is_dropped_for_five_rows_or_when_it_is_everything()
    {
        AnswerFiguresCheck.Trim(new AnswerFigures { Measure = "x", Rows = 6, Total = 19, Top5Share = 1.0 })!.Top5Share.Should().BeNull();
        AnswerFiguresCheck.Trim(new AnswerFigures { Measure = "x", Rows = 5, Total = 19, Top5Share = 0.7 })!.Top5Share.Should().BeNull();
        // a few tiles: the rows tile stays
        AnswerFiguresCheck.Trim(new AnswerFigures { Measure = "x", Rows = 12, Total = 19 })!.HideRows.Should().BeFalse();
    }

    [Fact]
    public void Tiles_use_the_results_real_grouping()
    {
        // "and what about Denver?" grouped by route while the basis still said "flight date"
        AnswerFiguresCheck.GroupingEntity("flight date", "route").Should().Be("route");
        AnswerFiguresCheck.GroupingEntity("flight date", "flight_date").Should().BeNull();
        AnswerFiguresCheck.GroupingEntity("airport", "origin_airport").Should().BeNull();
        AnswerFiguresCheck.GroupingEntity(null, "route").Should().BeNull();
    }
}
