using System.Reflection;
using System.Text.Json;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;

namespace GroundTests;

/// Chart data after filtering/refresh, dates from UTC timestamps, time-axis order, share formats.
public class ChartDataFixTests
{
    static readonly Type H = typeof(ViewBuilderHelper);
    static T Call<T>(string name, params object?[] args) =>
        (T)H.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, args)!;

    [Fact]
    public void Utc_midnight_stays_on_its_day()
    {
        Assert.Equal("2024-01-01", ViewBuilderHelper.ParseValue("2024-01-01T00:00:00.000Z"));
        Assert.Equal("2026-04-01", ViewBuilderHelper.ParseValue("2026-04-01T00:00:00Z"));
        Assert.Equal("2024-01-01", ViewBuilderHelper.ParseValue(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToLocalTime()));
    }

    [Fact]
    public void Time_axis_is_sorted_by_date()
    {
        var ds = new ChartDataset
        {
            Dimensions = new() { new ChartDimension { Name = "booking_month", Type = "time" }, new ChartDimension { Name = "revenue", Type = "number" } },
            Source = new() { new() { "2026-04-01", 5.0 }, new() { "2024-01-01", 1.0 }, new() { "2026-03-01", 4.0 } },
        };
        var shaped = Call<ChartDataset>("ShapeForChart", ds, "line");
        Assert.Equal(new[] { "2024-01-01", "2026-03-01", "2026-04-01" }, shaped.Source.Select(r => r[0]!.ToString()));
    }

    [Fact]
    public void A_share_of_revenue_is_a_percentage()
    {
        var rows = new List<List<object>> { new() { 0.1708 } };
        Assert.Equal("percent", Call<string>("ValueFormat", new ColumnInfo { Name = "ancillary_share_of_revenue", Format = "Currency" }, rows, 0, "Ancillary Share of Revenue"));
        Assert.Equal("currency", Call<string>("ValueFormat", new ColumnInfo { Name = "ticket_revenue", Format = "Currency" }, new List<List<object>> { new() { 2.5e8 } }, 0, "Ticket Revenue"));
        // revenue per booking is money even though "per" sounds like a ratio
        Assert.Equal("currency", Call<string>("ValueFormat", new ColumnInfo { Name = "revenue_per_booking", Format = "Currency" }, new List<List<object>> { new() { 298.0 } }, 0, "Revenue per Booking"));
    }

    [Fact]
    public void Live_view_keeps_chart_type_and_markers()
    {
        var stored = JsonSerializer.Deserialize<JsonElement>("{\"type\":\"area\",\"dataset\":{\"source\":[[\"2024-01-01\",1]]},\"annotations\":[{\"x\":\"2026-02-01\",\"label\":\"Data feed change\",\"kind\":\"warning\"}]}");
        var live = new ChartView { Type = ChartType.line, Dataset = new ChartDataset { Source = new() { new() { "2024-01-01", 2.0 } } } };
        var merged = (ChartView)ViewBuilderHelper.MergeLiveView(stored, live)!;
        Assert.Equal(ChartType.area, merged.Type);
        Assert.Equal(2.0, merged.Dataset.Source[0][1]);
        Assert.Equal("Data feed change", merged.Annotations!.Single().Label);
    }

    [Fact]
    public void Months_go_on_the_axis_and_categories_become_series()
    {
        var ds = new ChartDataset
        {
            Dimensions = new() { new ChartDimension { Name = "delay_category", Type = "ordinal" }, new ChartDimension { Name = "flight_month", Type = "time" }, new ChartDimension { Name = "flights", Type = "number" } },
            Source = new()
            {
                new() { "No_Delay", "2024-02-01", 10.0 }, new() { "Severe", "2024-02-01", 2.0 },
                new() { "No_Delay", "2024-01-01", 12.0 }, new() { "Severe", "2024-01-01", 3.0 },
            },
        };
        var shaped = Call<ChartDataset>("ShapeForChart", ds, "line");
        Assert.Equal("flight_month", shaped.Dimensions[0].Name);
        Assert.Equal(new[] { "2024-01-01", "2024-02-01" }, shaped.Source.Select(r => r[0]!.ToString()));
        Assert.Equal(new[] { "No Delay", "Severe" }, shaped.Dimensions.Skip(1).Select(d => d.DisplayName));
        Assert.Equal(12.0, shaped.Source[0][1]);
    }

    [Fact]
    public void Readable_labels()
    {
        Assert.Equal("Call center", ViewBuilderHelper.Readable("call_center"));
        Assert.Equal("Main Cabin", ViewBuilderHelper.Readable("Main_Cabin"));
        Assert.Equal("ATL-JFK", ViewBuilderHelper.Readable("ATL-JFK"));
        Assert.Equal("website", ViewBuilderHelper.Readable("website"));
    }
}
