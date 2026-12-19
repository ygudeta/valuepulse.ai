using ValuePulse.Backend.API.Services.DecisionIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>DecisionIQ explain: how a limit is stepped, how trade-off bounds are spread, and that the conflict set is irreducible.</summary>
public class DecisionIqExplainTests
{
    private static ExplainLimit Limit(double value, string? unit = null, double? min = null, double? max = null, bool integer = false) =>
        new() { Id = "param:x", Value = value, Unit = unit, Min = min, Max = max, Integer = integer };

    [Fact]
    public void A_limit_moves_by_the_step_up_and_down()
    {
        Assert.Equal(110, ExplainPlanner.Step(Limit(100), "up", 10).Value);
        Assert.Equal(90, ExplainPlanner.Step(Limit(100), "down", 10).Value);
    }

    [Fact]
    public void A_limit_at_zero_moves_by_the_step_in_its_own_points_when_it_is_a_percentage()
    {
        Assert.Equal(10, ExplainPlanner.Step(Limit(0, "%"), "up", 10).Value);
        Assert.Equal(-10, ExplainPlanner.Step(Limit(0, "%"), "down", 10).Value);
        var (value, why) = ExplainPlanner.Step(Limit(0, "$"), "up", 10);
        Assert.Null(value);
        Assert.Contains("0", why);
    }

    [Fact]
    public void A_step_stays_inside_the_limits_bounds_and_is_skipped_with_a_reason_when_it_cannot_move()
    {
        Assert.Equal(50, ExplainPlanner.Step(Limit(45, "%", -50, 50), "up", 20).Value);   // 54 clamped to 50
        var (value, why) = ExplainPlanner.Step(Limit(50, "%", -50, 50), "up", 10);
        Assert.Null(value);
        Assert.Equal("Already at its upper bound.", why);
        Assert.Null(ExplainPlanner.Step(Limit(3, null, 0, null, integer: true), "up", 10).Value);
        Assert.Equal(5, ExplainPlanner.Step(Limit(4, null, 0, null, integer: true), "up", 30).Value); // 5.2 -> 5
    }

    [Fact]
    public void The_caps_are_clamped_and_default_to_a_small_job()
    {
        Assert.Equal((24, 180), ExplainPlanner.Caps(null, null));
        Assert.Equal((3, 10), ExplainPlanner.Caps(3, 10));
        Assert.Equal((ExplainPlanner.MaxRunsCap, ExplainPlanner.MaxSecondsCap), ExplainPlanner.Caps(10_000, 99_999));
        Assert.Equal((1, 5), ExplainPlanner.Caps(0, 0));
    }

    [Fact]
    public void Trade_off_bounds_spread_evenly_between_the_two_best_plans()
    {
        // goal B is 90 at the cheapest plan and 100 at the best-service plan; five plans
        var bounds = Enumerable.Range(0, 5).Select(i => ExplainPlanner.Bound(90, 100, i, 5)).ToArray();
        Assert.Equal(new[] { 90, 92.5, 95, 97.5, 100 }, bounds);
    }

    [Fact]
    public void A_number_is_written_with_its_unit_the_way_people_write_it()
    {
        Assert.Equal("$50,000", ExplainPlanner.WithUnit(50000, "$"));
        Assert.Equal("85 %", ExplainPlanner.WithUnit(85, "%"));
        Assert.Equal("10,900 units", ExplainPlanner.WithUnit(10900, "units"));
        Assert.Equal("0.8", ExplainPlanner.WithUnit(0.8, null));
    }

    [Fact]
    public void The_same_plan_is_recognised_once_and_a_different_one_is_not()
    {
        Assert.True(ExplainPlanner.SamePlan(1000, 95, 1000.0000001, 95));
        Assert.False(ExplainPlanner.SamePlan(1000, 95, 1100, 95));
        Assert.False(ExplainPlanner.SamePlan(null, 95, null, 95));
    }

    [Fact]
    public void A_relaxed_target_is_rounded_toward_the_looser_side()
    {
        Assert.Equal(1235, ExplainPlanner.RoundOut(1234.56, "<="));   // up: stays reachable for a maximum
        Assert.Equal(1234, ExplainPlanner.RoundOut(1234.56, ">="));   // down: stays reachable for a minimum
        Assert.Equal(350, ExplainPlanner.RoundOut(350, "<="));
        Assert.Equal(0, ExplainPlanner.RoundOut(0, "<="));
    }

    // a fake model: infeasible exactly when it still holds every item of one of the conflicts
    private static Func<IReadOnlyList<string>, Task<bool?>> Oracle(List<string> asked, params string[][] conflicts) => trial =>
    {
        asked.Add(string.Join(",", trial));
        return Task.FromResult<bool?>(!conflicts.Any(c => c.All(trial.Contains)));
    };

    [Fact]
    public async Task The_conflict_is_the_smallest_set_and_every_member_is_needed()
    {
        var asked = new List<string>();
        var items = new[] { "t0", "t1", "t2", "r1", "r2" };
        var (members, minimal) = await ExplainPlanner.SmallestConflictAsync<string>(items, Oracle(asked, new[] { "t1", "r2" }));
        Assert.True(minimal);
        Assert.Equal(new[] { "r2", "t1" }, members.OrderBy(x => x).ToArray());
        Assert.Equal(items.Length, asked.Count); // one solve per item
        // taking away any one member makes it solvable (what A6 asks of the "Try this" runs)
        foreach (var m in members)
            Assert.True(await Oracle(new(), new[] { "t1", "r2" })(items.Where(x => x != m).ToList()) == true);
    }

    [Fact]
    public async Task One_item_alone_that_is_impossible_is_the_whole_conflict()
    {
        var (members, minimal) = await ExplainPlanner.SmallestConflictAsync<string>(new[] { "t0", "t1" }, Oracle(new(), new[] { "t0" }));
        Assert.True(minimal);
        Assert.Equal(new[] { "t0" }, members);
    }

    [Fact]
    public async Task Nothing_is_blamed_when_the_model_has_no_plan_even_without_rules_and_targets()
    {
        var (members, minimal) = await ExplainPlanner.SmallestConflictAsync<string>(new[] { "t0", "t1" }, _ => Task.FromResult<bool?>(false));
        Assert.True(minimal);
        Assert.Empty(members);
    }

    [Fact]
    public async Task A_job_that_runs_out_of_runs_returns_what_it_has_and_says_it_is_not_proven_minimal()
    {
        var calls = 0;
        var (members, minimal) = await ExplainPlanner.SmallestConflictAsync<string>(new[] { "a", "b", "c", "d" }, trial =>
        {
            calls++;
            return Task.FromResult<bool?>(calls > 2 ? null : false);
        });
        Assert.False(minimal);
        Assert.Equal(new[] { "c", "d" }, members); // a and b were shown unnecessary before the cap
    }
}
