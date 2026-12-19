using ValuePulse.Backend.API.Services.WorkTracker;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The burndown and velocity arithmetic (A31), with a table of items and dated events checked by hand.</summary>
public class WorkBurndownTests
{
    private const long Sprint = 1;
    private static readonly DateTime Start = new(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int day, int hour) => new(2026, 12, day, hour, 0, 0, DateTimeKind.Utc);

    private static BurnItem Item(long id, long? sprint, string status, int? points, (DateTime, long?)[]? moves = null, (DateTime, string)[]? statuses = null, (DateTime, int?)[]? pts = null) =>
        new(id, new Timeline<long?>(sprint, moves), new Timeline<string>(status, statuses), new Timeline<int?>(points, pts));

    /// <summary>
    /// A: 5 points, done on the 22nd, reopened on the 23rd, done again on the 24th. B: 3 points, 5 from the 23rd.
    /// C: 8 points, added on the 22nd. D: 2 points, removed on the 23rd. E: no points. F: 1 point, done before the start.
    /// </summary>
    private static List<BurnItem> Table() => new()
    {
        Item(1, Sprint, "InProgress", 5, statuses: new[] { (At(22, 9), "Done"), (At(23, 8), "InProgress"), (At(24, 9), "Done") }),
        Item(2, Sprint, "InProgress", 3, pts: new (DateTime, int?)[] { (At(23, 10), 5) }),
        Item(3, null, "InProgress", 8, moves: new (DateTime, long?)[] { (At(22, 14), Sprint) }),
        Item(4, Sprint, "InProgress", 2, moves: new (DateTime, long?)[] { (At(23, 11), null) }),
        Item(5, Sprint, "InProgress", null),
        Item(6, Sprint, "Done", 1, statuses: new[] { (At(21, 8), "Done") }),
    };

    private static BurnResult Run(DateTime now, DateTime? completed = null) =>
        WorkBurndown.Burndown(Table(), Sprint, Start, new DateTime(2026, 12, 21), new DateTime(2026, 12, 25), completed, now);

    [Fact]
    public void Remaining_matches_the_hand_computed_value_for_every_day()
    {
        var r = Run(At(24, 12));
        Assert.Equal(11, r.StartScope);
        Assert.Equal(new int?[] { 10, 13, 18, 13, null }, r.Days.Select(d => d.Remaining).ToArray());
    }

    [Fact]
    public void The_ideal_line_runs_from_the_starting_scope_to_zero_and_ignores_scope_changes()
    {
        var r = Run(At(24, 12));
        Assert.Equal(new[] { 11d, 8.25, 5.5, 2.75, 0d }, r.Days.Select(d => d.Ideal).ToArray());
    }

    [Fact]
    public void Days_after_today_have_no_line()
    {
        var r = Run(At(24, 12));
        Assert.True(r.Days[3].HasLine);
        Assert.False(r.Days[4].HasLine);
        Assert.Null(r.Days[4].Remaining);
    }

    [Fact]
    public void An_item_added_and_one_removed_after_the_start_are_marked_on_their_day()
    {
        var r = Run(At(24, 12));
        Assert.Equal(new long[] { 3 }, r.Days[1].Added.Select(m => m.ItemId).ToArray());
        Assert.Equal(8, r.Days[1].Added.Sum(m => m.Points ?? 0));
        Assert.Equal(new long[] { 4 }, r.Days[2].Removed.Select(m => m.ItemId).ToArray());
        Assert.Equal(2, r.Days[2].Removed.Sum(m => m.Points ?? 0));
        Assert.Empty(r.Days[0].Added);
    }

    [Fact]
    public void Complete_then_reopen_then_complete_shows_on_the_days_it_happened()
    {
        var r = Run(At(24, 12));
        Assert.Equal(new long[] { 1 }, r.Days[1].Completed.Select(m => m.ItemId).ToArray());
        Assert.Empty(r.Days[2].Completed);
        Assert.Equal(new long[] { 1 }, r.Days[3].Completed.Select(m => m.ItemId).ToArray());
        // the 23rd, after the reopen: A counts again
        Assert.Contains(r.Days[2].RemainingItems, e => e.ItemId == 1 && e.Points == 5);
    }

    [Fact]
    public void Points_changed_during_the_sprint_count_with_the_points_at_the_end_of_each_day()
    {
        var r = Run(At(24, 12));
        Assert.Equal(3, r.Days[1].RemainingItems.Single(e => e.ItemId == 2).Points);
        Assert.Equal(5, r.Days[2].RemainingItems.Single(e => e.ItemId == 2).Points);
    }

    [Fact]
    public void An_item_without_points_counts_zero_and_is_counted_as_not_estimated()
    {
        var r = Run(At(24, 12));
        Assert.Contains(r.Days[0].RemainingItems, e => e.ItemId == 5 && e.Points == null);
        Assert.Equal(1, r.NotEstimated);
    }

    [Fact]
    public void An_item_done_before_the_start_is_in_the_starting_scope_and_never_remaining()
    {
        var r = Run(At(24, 12));
        Assert.Contains(r.StartItems, e => e.ItemId == 6);
        Assert.All(r.Days.Where(d => d.HasLine), d => Assert.DoesNotContain(d.RemainingItems, e => e.ItemId == 6));
    }

    [Fact]
    public void Past_days_keep_their_figure_when_read_later()
    {
        var early = Run(At(24, 12));
        var later = Run(At(26, 20));
        Assert.Equal(early.Days.Take(3).Select(d => d.Remaining), later.Days.Take(3).Select(d => d.Remaining));
        Assert.Equal(early.Days.Take(3).Select(d => d.Added.Count), later.Days.Take(3).Select(d => d.Added.Count));
    }

    [Fact]
    public void An_item_reopened_today_changes_today_and_never_an_earlier_day()
    {
        var items = Table();
        var reopened = Item(1, Sprint, "InProgress", 5, statuses: new[] { (At(22, 9), "Done"), (At(23, 8), "InProgress"), (At(24, 9), "Done"), (At(24, 11), "InProgress") });
        items[0] = reopened;
        var r = WorkBurndown.Burndown(items, Sprint, Start, new DateTime(2026, 12, 21), new DateTime(2026, 12, 25), null, At(24, 12));
        Assert.Equal(new int?[] { 10, 13, 18, 18, null }, r.Days.Select(d => d.Remaining).ToArray());
    }

    [Fact]
    public void Nothing_after_completion_counts()
    {
        var r = Run(At(26, 12), completed: At(23, 18));
        Assert.Equal(new int?[] { 10, 13, 18, null, null }, r.Days.Select(d => d.Remaining).ToArray());
    }

    [Fact]
    public void A_sprint_of_one_day_has_one_point_and_an_ideal_of_zero()
    {
        var r = WorkBurndown.Burndown(Table(), Sprint, Start, new DateTime(2026, 12, 21), new DateTime(2026, 12, 21), null, At(21, 15));
        Assert.Single(r.Days);
        Assert.Equal(0, r.Days[0].Ideal);
        Assert.Equal(10, r.Days[0].Remaining);
    }

    [Fact]
    public void Velocity_committed_is_the_scope_at_the_start_and_does_not_move_with_later_additions()
    {
        var v = WorkBurndown.Velocity(Table(), Sprint, Start, At(24, 18));
        Assert.Equal(11, v.Committed);
        // A (5) and F (1) are Done at completion, whatever was added later
        Assert.Equal(6, v.Completed);
        Assert.Equal(8, v.Added.Sum(m => m.Points ?? 0));
        Assert.Equal(2, v.Removed.Sum(m => m.Points ?? 0));
    }

    [Fact]
    public void Velocity_ignores_what_happens_after_completion()
    {
        var items = Table();
        items[0] = Item(1, Sprint, "InProgress", 5, statuses: new[] { (At(22, 9), "Done"), (At(23, 8), "InProgress"), (At(24, 9), "Done"), (At(26, 9), "InProgress") });
        Assert.Equal(6, WorkBurndown.Velocity(items, Sprint, Start, At(24, 18)).Completed);
    }

    [Fact]
    public void Timeline_reads_the_value_as_of_an_instant()
    {
        var t = new Timeline<string>("a", new[] { (At(22, 9), "b"), (At(23, 9), "c") });
        Assert.Equal("a", t.At(At(22, 8)));
        Assert.Equal("b", t.At(At(22, 9)));
        Assert.Equal("c", t.At(At(30, 0)));
    }
}
