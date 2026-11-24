using ValuePulse.Backend.Models.API.Explorer;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace GroundTests;

public class ChartPickTests
{
    private static QueryModel Q(string[] names, string[] types, params object[][] rows) => new()
    {
        Success = true,
        Output = new OutputModel
        {
            Columns = new ColumnDataModel { Data = names.Select((n, i) => new ColumnInfo { Name = n, Type = types[i] }).ToList() },
            Rows = new RowDataModel { Data = rows.Select(r => r.ToList()).ToList() },
        },
    };

    private static string Pick(QueryModel q) =>
        (string)typeof(IntelligentChartSelectionTool).GetMethod("RecommendChartType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(IntelligentChartSelectionTool)), new object[] { q })!;

    [Fact]
    public void A_rate_by_category_is_a_bar_even_with_its_counts_and_a_name_column()
    {
        var q = Q(new[] { "departure_airport", "airport_name", "total_flights", "cancelled_flights", "cancellation_rate" },
                  new[] { "string", "string", "bigint", "bigint", "double" },
                  new object[] { "LAX", "Los Angeles Intl", "7,935.00", "450.00", "0.06" },
                  new object[] { "BOS", "Boston Logan Intl", "8,986.00", "509.00", "0.06" },
                  new object[] { "DTW", "Detroit Metropolitan", "15,917.00", "821.00", "0.05" },
                  new object[] { "SLC", "Salt Lake City Intl", "13,063.00", "622.00", "0.05" });
        var classified = ColumnClassifier.Classify(q.Output.Columns.Data, q.Output.Rows.Data);
        var info = string.Join(", ", classified.Select(c => $"{c.Name}:{c.Classification}{(c.IsPercent ? "%" : "")}"));
        Assert.True(Pick(q) == "bar", $"picked {Pick(q)} for {info}");
    }
}

public class GeoNameTests
{
    [Theory]
    [InlineData("latitude", true)] [InlineData("lat", true)] [InlineData("dep_lat", true)] [InlineData("pickupLatitude", true)]
    [InlineData("cancellation_rate", false)] [InlineData("relation_type", false)] [InlineData("population", false)] [InlineData("calculated_late_fee", false)]
    public void Latitude_names(string name, bool expected) => Assert.Equal(expected, ColumnClassifier.IsGeoLatitude(name.ToLowerInvariant()) || ColumnClassifier.IsGeoLatitude(name));

    [Theory]
    [InlineData("longitude", true)] [InlineData("lon", true)] [InlineData("arr_lng", true)]
    [InlineData("salon_count", false)] [InlineData("long_haul_flights", false)] [InlineData("colonel", false)] [InlineData("london_sales", false)]
    public void Longitude_names(string name, bool expected) => Assert.Equal(expected, ColumnClassifier.IsGeoLongitude(name.ToLowerInvariant()));
}

public class ComparisonShapeTests
{
    [Fact]
    public void One_row_per_measure_is_a_table()
    {
        var q = new QueryModel
        {
            Success = true,
            Output = new OutputModel
            {
                Columns = new ColumnDataModel { Data = new[] { ("metric", "string"), ("disrupted", "double"), ("undisrupted", "double"), ("difference", "double") }.Select(c => new ColumnInfo { Name = c.Item1, Type = c.Item2 }).ToList() },
                Rows = new RowDataModel { Data = new List<List<object>> {
                    new() { "Average delay minutes", 17.81, 6.27, 11.54 },
                    new() { "Load factor", 0.835, 0.8357, -0.0007 },
                    new() { "Passengers booked", 176.18, 176.52, -0.34 } } },
            },
        };
        var pick = (string)typeof(IntelligentChartSelectionTool).GetMethod("RecommendChartType", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(IntelligentChartSelectionTool)), new object[] { q })!;
        Assert.Equal("table", pick);
    }
}
