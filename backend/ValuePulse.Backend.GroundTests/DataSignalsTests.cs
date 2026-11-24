using Valuepulse.Backend.Agents.Agents.Dashboard;

namespace GroundTests;

public class DataSignalsTests
{
    [Fact]
    public void Finds_the_feed_jump_in_a_monthly_rate()
    {
        // delay rate ~24% for 26 months, then ~85% (the Feb '26 feed change)
        var y = Enumerable.Range(0, 26).Select(i => 0.24 + (i % 3) * 0.005).Concat(new[] { 0.67, 0.88, 0.86, 0.90, 0.87 }).ToList();
        var shift = DataSignals.LevelShift(y, "percent");
        shift.Should().NotBeNull();
        shift!.Value.Index.Should().BeInRange(26, 27);
        shift.Value.After.Should().BeGreaterThan(0.8);
    }

    [Fact]
    public void Ignores_normal_month_to_month_noise()
    {
        var y = new[] { 0.77, 0.78, 0.76, 0.75, 0.77, 0.79, 0.76, 0.77, 0.78, 0.76, 0.75, 0.77 };
        DataSignals.LevelShift(y, "percent").Should().BeNull();
    }

    [Fact]
    public void A_statistically_clear_but_tiny_rate_move_is_not_a_warning()
    {
        // 2 points up, very steady: real but immaterial for a rate (< 10 pts)
        var y = Enumerable.Repeat(0.50, 10).Concat(Enumerable.Repeat(0.52, 10)).ToList();
        DataSignals.LevelShift(y, "percent").Should().BeNull();
    }
}
