using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Register vs remove, and next run, for the shared schedule model (paused keeps the cron).</summary>
public class ScheduleRulesTests
{
    static Schedule S(string? cron, string? tz = "UTC", bool? paused = null, string? mode = "simple") =>
        new() { Cron = cron, Timezone = tz, Mode = mode, Paused = paused };

    [Fact]
    public void Active_schedule_registers_with_its_cron_and_zone()
    {
        ScheduleRules.ShouldRegister(S("0 6 * * *", "Europe/London"), out var cron, out var zone).Should().BeTrue();
        cron.Should().Be("0 6 * * *");
        zone.Id.Should().Be("Europe/London");
    }

    [Theory]
    [InlineData(true, "0 6 * * *", "simple")]   // paused keeps its cron but registers nothing
    [InlineData(null, "", "simple")]            // no cron
    [InlineData(null, "   ", "syntax")]
    [InlineData(null, null, "simple")]
    [InlineData(null, "0 6 * * *", "off")]      // legacy "off" mode
    public void Paused_or_empty_schedule_is_removed(bool? paused, string? cron, string mode)
    {
        var s = S(cron, paused: paused, mode: mode);
        ScheduleRules.IsInactive(s).Should().BeTrue();
        ScheduleRules.ShouldRegister(s, out _, out _).Should().BeFalse();
        ScheduleRules.NextOccurrence(s, DateTimeOffset.UtcNow).Should().BeNull();
    }

    [Fact]
    public void Missing_schedule_is_inactive_and_never_throws()
    {
        ScheduleRules.IsInactive(null).Should().BeTrue();
        ScheduleRules.ShouldRegister(null, out _, out _).Should().BeFalse();
        ScheduleRules.NextOccurrence((Schedule?)null, DateTimeOffset.UtcNow).Should().BeNull();
        ScheduleRules.NextOccurrence(S("banana"), DateTimeOffset.UtcNow).Should().BeNull();
        ScheduleRules.IsValidCron("").Should().BeFalse();
        ScheduleRules.IsValidCron(null).Should().BeFalse();
    }

    [Fact]
    public void Pausing_keeps_cron_zone_and_mode_and_resuming_clears_the_flag()
    {
        var paused = ScheduleRules.WithPaused(S("30 9 * * 1,4", "America/New_York", mode: "syntax"), true);
        paused.Should().BeEquivalentTo(new Schedule { Cron = "30 9 * * 1,4", Timezone = "America/New_York", Mode = "syntax", Paused = true });
        var resumed = ScheduleRules.WithPaused(paused, false);
        resumed.Paused.Should().BeNull();
        ScheduleRules.ShouldRegister(resumed, out var cron, out _).Should().BeTrue();
        cron.Should().Be("30 9 * * 1,4");
    }

    [Fact]
    public void Next_run_is_in_the_schedule_zone_and_nicknames_are_read()
    {
        var from = new DateTimeOffset(2026, 11, 23, 3, 0, 0, TimeSpan.Zero); // 22:00 Sunday in New York
        ScheduleRules.NextOccurrence(S("0 6 * * *", "America/New_York"), from).Should().Be(new DateTimeOffset(2026, 11, 23, 11, 0, 0, TimeSpan.Zero));
        ScheduleRules.NextOccurrence(S("@daily"), from).Should().Be(new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero));
        ScheduleRules.NormalizeCron(" @hourly ").Should().Be("0 * * * *");
        ScheduleRules.ResolveTimeZone("Not/AZone").Should().Be(TimeZoneInfo.Utc);
        ScheduleRules.TryResolveTimeZone("Not/AZone", out _).Should().BeFalse();
    }

    [Fact]
    public void A_single_older_schedule_reads_as_a_one_item_list_with_the_main_id()
    {
        var list = ScheduleRules.ReadList(S("0 6 * * *"), null);
        list.Should().ContainSingle();
        list[0].Id.Should().Be(ScheduleRules.MainId);
        ScheduleRules.JobId("connection-5-metadata", list[0].Id).Should().Be("connection-5-metadata"); // the existing recurring job
        ScheduleRules.ReadList(S(""), null).Should().BeEmpty();
        ScheduleRules.ReadList(null, null).Should().BeEmpty();
    }

    [Fact]
    public void A_list_wins_over_the_single_schedule_and_gets_unique_ids()
    {
        var list = ScheduleRules.ReadList(S("0 6 * * *"), new[]
        {
            new Schedule { Cron = "0 6 * * *" },
            new Schedule { Id = "mon 9am!", Cron = "0 9 * * 1", Paused = true },
            new Schedule { Id = "mon9am", Cron = "0 12 * * *" },
            null,
        });
        list.Select(s => s.Id).Should().Equal("main", "mon9am", "s3");
        list[1].Paused.Should().BeTrue();
        list.All(s => s.Mode == "simple").Should().BeTrue();
        ScheduleRules.JobId("dashboard-refresh-b1", "mon9am").Should().Be("dashboard-refresh-b1:mon9am");
        ScheduleRules.ReadList(S("0 6 * * *"), Array.Empty<Schedule>()).Should().BeEmpty(); // every schedule deleted
    }

    [Fact]
    public void Next_run_of_a_list_is_the_soonest_active_one_and_primary_prefers_active()
    {
        var from = new DateTimeOffset(2026, 11, 23, 3, 0, 0, TimeSpan.Zero); // Monday
        var list = ScheduleRules.ReadList(null, new[]
        {
            S("0 4 * * *", paused: true),
            S("0 9 * * 1"),
            S("0 6 * * *"),
        });
        ScheduleRules.NextOccurrence(list, from).Should().Be(new DateTimeOffset(2026, 11, 23, 6, 0, 0, TimeSpan.Zero));
        ScheduleRules.Primary(list)!.Cron.Should().Be("0 9 * * 1");
        ScheduleRules.NextOccurrence(ScheduleRules.ReadList(null, new[] { S("0 4 * * *", paused: true) }), from).Should().BeNull();
        ScheduleRules.NextOccurrence((IEnumerable<Schedule>?)null, from).Should().BeNull();
        ScheduleRules.Primary(new List<Schedule>()).Should().BeNull();
    }

    [Fact]
    public void Only_active_schedules_must_have_a_readable_cron_and_zone()
    {
        ScheduleRules.Problem(new[] { S("0 6 * * *"), S("banana", paused: true) }).Should().BeNull();
        ScheduleRules.Problem(new[] { S("banana") }).Should().Contain("Invalid schedule");
        ScheduleRules.Problem(new[] { S("0 6 * * *", "Not/AZone") }).Should().Contain("Unknown timezone");
        ScheduleRules.Problem(null).Should().BeNull();
    }

    [Fact]
    public void Describe_says_simple_schedules_in_words()
    {
        ScheduleRules.Describe(S("0 6 * * *")).Should().Be("Daily at 6:00 AM");
        ScheduleRules.Describe(S("30 9 * * 1")).Should().Be("Every Monday at 9:30 AM");
        ScheduleRules.Describe(S("0 18 * * 1-5")).Should().Be("Weekdays at 6:00 PM");
        ScheduleRules.Describe(S("0 7 15 * *")).Should().Be("Monthly on day 15 at 7:00 AM");
        ScheduleRules.Describe(S("15 * * * *")).Should().Be("Every hour at :15");
        ScheduleRules.Describe(S("*/5 * * * *")).Should().Be("On schedule (*/5 * * * *)");
        ScheduleRules.Describe(null).Should().Be("Not scheduled");
    }
}
