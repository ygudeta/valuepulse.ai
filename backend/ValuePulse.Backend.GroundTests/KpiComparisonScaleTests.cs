using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace GroundTests;

public class KpiComparisonScaleTests
{
    private static KpiComparison Cmp(double cur, double prev) => new() { Current = cur, Previous = prev, Days = 30, BetterWhen = "higher" };

    [Fact]
    public void Large_all_time_total_is_not_rescaled_for_number_formats()
    {
        // an all-time total about 100x a 30-day window is normal for a count or sum
        var a = ViewBuilderHelper.AlignComparison(Cmp(4500, 4400), 450000, "number");
        a.Current.Should().Be(4500);
        a.Previous.Should().Be(4400);
    }

    [Fact]
    public void Percent_formats_are_still_aligned() =>
        ViewBuilderHelper.AlignComparison(Cmp(0.788, 0.786), 77.9, "percent100").Current.Should().BeApproximately(78.8, 1e-9);
}
