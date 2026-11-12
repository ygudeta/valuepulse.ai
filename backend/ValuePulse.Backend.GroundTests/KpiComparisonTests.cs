using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace GroundTests;

public class KpiComparisonTests
{
    private static KpiComparison Cmp(double cur, double prev) => new() { Current = cur, Previous = prev, Days = 30, BetterWhen = "higher" };

    [Fact]
    public void Percent_kpi_queried_as_0_to_100_gets_comparison_on_the_same_scale()
    {
        // the "0.8%" bug: KPI SQL returned 77.9 while the comparison formula returned 0.788
        var a = ViewBuilderHelper.AlignComparison(Cmp(0.788, 0.786), 77.9);
        a.Current.Should().BeApproximately(78.8, 1e-9);
        a.Previous.Should().BeApproximately(78.6, 1e-9);
    }

    [Fact]
    public void Same_scale_is_left_alone() =>
        ViewBuilderHelper.AlignComparison(Cmp(0.788, 0.786), 0.779).Current.Should().Be(0.788);

    [Fact]
    public void Unrelated_magnitudes_are_not_rescaled() =>
        // average delay 7.6 vs last 30 days 7.3: not a power-of-ten mismatch
        ViewBuilderHelper.AlignComparison(Cmp(7.3, 7.29), 7.6).Current.Should().Be(7.3);

    [Theory]
    [InlineData("flight_date", "flight_date")]
    [InlineData("ingestion_timestamp,scheduled_departure,flight_date", "flight_date")]
    [InlineData("ingestion_timestamp,created_at", null)]
    public void Picks_the_business_date_column(string names, string? expected) =>
        KpiComparisonSql.PickDateColumnForTest(names.Split(',').Select(n => (n, n.Contains("date") || n.Contains("time") || n.Contains("departure") || n.Contains("_at") ? "TIMESTAMP" : "STRING")))
            .Should().Be(expected);
}
