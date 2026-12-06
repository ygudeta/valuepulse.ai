using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>
/// PulseIQ answer quality: the chart chosen for a ranking (never a radar of 20 airports), and key-figure tiles that
/// agree with the answer's text (same measure, no contradicted number).
/// </summary>
public class AnswerQualityTests
{
    private static QueryModel Result(string[] columns, string[] types, IEnumerable<object[]> rows) => new()
    {
        Success = true,
        Output = new OutputModel
        {
            Columns = new ColumnDataModel { Data = columns.Select((c, i) => new ColumnInfo { Name = c, Type = types[i] }).ToList() },
            Rows = new RowDataModel { Data = rows.Select(r => r.ToList()).ToList() },
        },
    };

    private static async Task<string> Chart(QueryModel q)
    {
        var res = (List<QueryModel>)await new IntelligentChartSelectionTool().ExecuteAsync(
            new Dictionary<string, object> { ["query_results"] = new List<QueryModel> { q } }, null!);
        return res[0].RecommendedChartType;
    }

    private static readonly string[] Airports = { "MSP", "ATL", "DFW", "ORD", "DEN", "LAX", "JFK", "SEA", "SFO", "LAS", "PHX", "IAH", "MCO", "CLT", "EWR", "BOS", "DTW", "PHL", "LGA", "MIA" };

    [Fact]
    public async Task Ranking_of_20_airports_across_three_counts_is_a_bar_not_a_radar()
    {
        var rows = Airports.Select((a, i) => new object[] { a, 10 - i / 3, 2 - i % 2, 12 - i / 3 });
        var q = Result(new[] { "origin_airport", "cancelled_flights", "diverted_flights", "disruptions" },
            new[] { "string", "bigint", "bigint", "bigint" }, rows);
        (await Chart(q)).Should().Be("bar");
    }

    [Fact]
    public async Task Few_items_on_three_measures_of_one_scale_may_be_a_radar()
    {
        var rows = new[] { new object[] { "Team A", 72, 80, 65 }, new object[] { "Team B", 60, 75, 70 }, new object[] { "Team C", 81, 66, 79 }, new object[] { "Team D", 70, 72, 74 } };
        var q = Result(new[] { "team", "quality_score", "speed_score", "service_score" }, new[] { "string", "double", "double", "double" }, rows);
        (await Chart(q)).Should().Be("radar");
    }

    [Fact]
    public async Task Few_items_with_counts_of_very_different_sizes_are_not_a_radar()
    {
        var rows = new[] { new object[] { "MSP", 3000, 12, 4 }, new object[] { "ATL", 4200, 9, 2 }, new object[] { "DFW", 3900, 7, 5 }, new object[] { "ORD", 3500, 11, 3 } };
        var q = Result(new[] { "origin_airport", "flights", "cancelled_flights", "diverted_flights" }, new[] { "string", "bigint", "bigint", "bigint" }, rows);
        (await Chart(q)).Should().NotBe("radar");
    }

    // ------------------------------------------------------------------ tiles vs text

    private static AnswerFigures Fig(string measure, double total, double max, string maxLabel) =>
        new() { Measure = measure, Rows = 20, Total = total, Max = max, MaxLabel = maxLabel, Min = 1, Average = total / 20 };

    [Fact]
    public void Tiles_take_the_measure_the_text_quotes()
    {
        var candidates = new List<AnswerFigures> { Fig("Cancelled flights", 66, 10, "MSP"), Fig("Disruptions", 77, 12, "MSP") };
        var text = "Across the latest flight date there were 77 disruptions. MSP leads with 12 cancelled or diverted flights.";
        var f = AnswerFiguresCheck.Reconcile(candidates, text)!;
        f.Measure.Should().Be("Disruptions");
        f.Total.Should().Be(77);
        f.Max.Should().Be(12);
    }

    [Fact]
    public void A_tile_the_text_contradicts_is_dropped()
    {
        // only the cancelled-flights figures exist; the text says 68 cancellations and MSP with 12: neither tile may stand
        var candidates = new List<AnswerFigures> { Fig("Cancelled flights", 66, 10, "MSP") };
        var text = "Of 77 disruptions, 68 are cancellations. MSP leads with 12 cancelled or diverted.";
        var f = AnswerFiguresCheck.Reconcile(candidates, text)!;
        f.Total.Should().BeNull();
        f.Max.Should().BeNull();
        f.Rows.Should().Be(20);
    }

    [Fact]
    public void Tiles_stay_when_the_text_agrees_or_quotes_no_numbers()
    {
        var agree = AnswerFiguresCheck.Reconcile(new List<AnswerFigures> { Fig("Cancelled flights", 66, 10, "MSP") }, "66 flights were cancelled; MSP had the most (10).")!;
        agree.Total.Should().Be(66);
        agree.Max.Should().Be(10);
        var silent = AnswerFiguresCheck.Reconcile(new List<AnswerFigures> { Fig("Cancelled flights", 66, 10, "MSP") }, "Cancellations cluster at hub airports.")!;
        silent.Total.Should().Be(66);
    }

    [Fact]
    public void The_ranking_measure_comes_first_for_the_tiles()
    {
        var sql = "SELECT origin, SUM(cancelled) AS cancelled_flights, SUM(diverted) AS diverted_flights, SUM(cancelled + diverted) AS disruptions FROM flight GROUP BY origin ORDER BY disruptions DESC LIMIT 20";
        AnswerFiguresCheck.OrderMeasures(new[] { "cancelled_flights", "diverted_flights", "disruptions" }, "Flight disruptions", sql)[0].Should().Be("disruptions");
        // without an ORDER BY, the measure sharing the metric's word stem wins ("disruptions" ~ "disrupted")
        AnswerFiguresCheck.OrderMeasures(new[] { "cancelled_flights", "disrupted_flights" }, "Flight disruptions", null)[0].Should().Be("disrupted_flights");
    }

    // showcase #4: tiles "total delayed arrival count 82 · highest 15 (Sep 2)" beside the text "90 disruptions ... Sept 2 had 16"
    private const string ShowcaseText = "Sept 2 had the most disruptions with 16 (25.81% of 62 flights), but Sept 4 had the highest rate at 25.86% (15 of 58). " +
        "Across all 7 dates, 90 disruptions (82 delayed arrivals and 8 cancelled flights) hit 428 flights, a 21.03% rate. Sept 5 was the calmest day with 9 disruptions (14.52%).";

    [Fact]
    public void Showcase_disruptions_take_the_sum_the_ranking_is_by()
    {
        const string sql = "SELECT a.flight_date, a.cancelled_flight_count, a.delayed_arrival_count, a.flight_count FROM agg a ORDER BY (a.cancelled_flight_count + a.delayed_arrival_count) DESC, a.flight_date LIMIT 20";
        AnswerFiguresCheck.RankedBySum(sql).Should().Equal("cancelled_flight_count", "delayed_arrival_count");
        var perDay = new (string?, double)[] { ("2026-09-01", 13), ("2026-09-02", 16), ("2026-09-03", 11), ("2026-09-04", 15), ("2026-09-05", 9), ("2026-09-06", 13), ("2026-09-07", 13) };
        var sum = AnswerFiguresCheck.Composite("Flight disruptions", null, perDay)!;
        var delayed = new AnswerFigures { Measure = "Delayed arrival count", Rows = 7, Total = 82, Average = 11.71, Max = 15, MaxLabel = "2026-09-02", Min = 9, MinLabel = "2026-09-03" };
        var f = AnswerFiguresCheck.Reconcile(new List<AnswerFigures> { sum, delayed }, ShowcaseText)!;
        f.Measure.Should().Be("Flight disruptions");
        (f.Total, f.Max, f.MaxLabel).Should().Be((90d, 16d, "2026-09-02"));
    }

    [Fact]
    public void Showcase_highest_tile_contradicted_where_the_day_is_named_is_dropped()
    {
        var delayed = new AnswerFigures { Measure = "Delayed arrival count", Rows = 7, Total = 82, Average = 11.71, Max = 15, MaxLabel = "2026-09-02", Min = 9, MinLabel = "2026-09-03" };
        var f = AnswerFiguresCheck.Reconcile(new List<AnswerFigures> { delayed }, ShowcaseText)!;
        f.Max.Should().BeNull("the text says Sept 2 had 16; the 15 it quotes is about Sept 4");
        f.Total.Should().Be(82);
        AnswerFiguresCheck.DefinitionOwner(new[] { "delayed_arrival_count", "cancelled_flight_count" }, "Flight disruptions (cancelled plus delayed arrivals) by flight date").Should().BeNull();
    }
}
