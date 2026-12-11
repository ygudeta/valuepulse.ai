using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.Explorer;

namespace GroundTests;

/// The diversity pass swaps excess bars for other types; it must not pick a misleading one
/// (a funnel for a ranking, a treemap/donut for a rate).
public class DiversityPassTests
{
    static ExecutedQueryContext Bar(string title, string dim, string metric, int rows = 6, string type = "bar") => new()
    {
        Directive = new VisualDirective { ChartType = type },
        Metrics = new() { new MetricInfo { Name = metric, SqlAlias = metric } },
        QueryResult = new QueryModel
        {
            Title = title,
            Output = new OutputModel
            {
                Columns = new ColumnDataModel { Data = new() { new ColumnInfo { Name = dim, Type = "string" }, new ColumnInfo { Name = metric, Type = "double" } } },
                Rows = new RowDataModel { Data = Enumerable.Range(0, rows).Select(i => new List<object> { $"A{i}", 100.0 - i * 7 }).ToList() },
            },
        },
    };

    [Fact]
    public void Rates_never_become_funnels_treemaps_or_donuts()
    {
        var ctxs = Enumerable.Range(0, 6).Select(i => Bar($"Airports Ranked by On-Time Rate {i}", "departure_airport", "on_time_rate")).ToList();
        DashboardDiversityPass.Apply(ctxs);
        Assert.All(ctxs, c => Assert.DoesNotContain(c.Directive.ChartType, new[] { "funnel", "treemap", "donut", "pie", "sunburst" }));
    }

    [Fact]
    public void Additive_counts_may_still_be_varied()
    {
        var ctxs = Enumerable.Range(0, 6).Select(i => Bar($"Bookings by Channel {i}", "booking_channel", "bookings", rows: 4)).ToList();
        DashboardDiversityPass.Apply(ctxs);
        Assert.Contains(ctxs, c => c.Directive.ChartType != "bar");
        Assert.DoesNotContain(ctxs, c => c.Directive.ChartType == "funnel");
    }

    [Fact]
    public void A_few_named_points_never_become_a_scatter()
    {
        var ctxs = Enumerable.Range(0, 6).Select(i => Bar($"Flights and Delay by Hub {i}", "hub_type", "flights", rows: 3)).ToList();
        foreach (var c in ctxs) c.QueryResult.Output.Columns.Data.Add(new ColumnInfo { Name = "delay_minutes", Type = "double" });
        foreach (var c in ctxs) foreach (var r in c.QueryResult.Output.Rows.Data) r.Add(5.0);
        DashboardDiversityPass.Apply(ctxs);
        Assert.DoesNotContain(ctxs, c => c.Directive.ChartType is "scatter" or "bubble");
    }
}
