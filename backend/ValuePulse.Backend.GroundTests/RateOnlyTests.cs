using System.Reflection;
using ValuePulse.Backend.Models.API.Explorer;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Agents.Dashboard;

namespace GroundTests;

public class RateOnlyTests
{
    [Fact]
    public void Profile_and_rule()
    {
        var q = new QueryModel
        {
            Success = true,
            Output = new OutputModel
            {
                Columns = new ColumnDataModel { Data = new[] { ("departure_airport", "string"), ("airport_name", "string"), ("total_flights", "bigint"), ("cancelled_flights", "bigint"), ("cancellation_rate", "double") }.Select(c => new ColumnInfo { Name = c.Item1, Type = c.Item2 }).ToList() },
                Rows = new RowDataModel { Data = new List<List<object>> {
                    new() { "LAX", "Los Angeles Intl", "7,935.00", "450.00", "0.06" },
                    new() { "BOS", "Boston Logan Intl", "8,986.00", "509.00", "0.06" },
                    new() { "DTW", "Detroit Metro", "15,917.00", "821.00", "0.05" } } },
            },
        };
        var t = typeof(VisualIntelligenceTool);
        var profile = t.GetMethod("BuildDataPhysicsProfile", BindingFlags.Public | BindingFlags.Instance)!
            .Invoke(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t), new object[] { q })!;
        var cols = (System.Collections.IEnumerable)profile.GetType().GetProperty("Columns")!.GetValue(profile)!;
        var info = string.Join("; ", cols.Cast<object>().Select(c => $"{c.GetType().GetProperty("Name")!.GetValue(c)} metric={c.GetType().GetProperty("IsMetric")!.GetValue(c)} pct={c.GetType().GetProperty("IsPercent")!.GetValue(c)}"));
        var d = new VisualDirective { ChartType = "bar", AxisMapping = new AxisMapping { XAxisColumn = "departure_airport", YAxisColumns = new() { "total_flights", "cancelled_flights" } } };
        t.GetMethod("KeepRateOnly", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { d, profile, "what share of flights were cancelled by departure airport" });
        Assert.True(d.PlotOnly?.SequenceEqual(new[] { "cancellation_rate" }) == true, $"PlotOnly={string.Join(",", d.PlotOnly ?? new())} | {info}");
    }
}
