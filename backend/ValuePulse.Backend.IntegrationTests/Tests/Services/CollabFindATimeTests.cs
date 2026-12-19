using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Find a time (A43): the slot search across daylight saving, busy-only availability, working hours and polls.</summary>
public class CollabFindATimeTests
{
    private const long Company = 1, Owner = 2, Ana = 3, Tom = 4, Bea = 5;
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static DateTime U(int y, int mo, int d, int h) => new(y, mo, d, h, 0, 0, DateTimeKind.Unspecified);
    private static DateTime U(int y, int mo, int d) => U(y, mo, d, 0);
    private static AvailPerson P(long id, TimeZoneInfo tz, params (DateTime, DateTime)[] busy) =>
        new(id, "P" + id, tz, CollabAvailabilityEngine.DefaultDays, 9 * 60, 17 * 60, busy);

    private static string Local(TimeZoneInfo tz, DateTime utc) => CollabAvailabilityEngine.Local(tz, utc).ToString("yyyy-MM-dd HH:mm");

    // ---- the engine, across a spring-forward and a fall-back ----

    [Theory]
    [InlineData(2027, 3, 12, "UTC-05:00", "UTC-04:00")] // New York springs forward on Sunday 14 March 2027
    [InlineData(2027, 11, 5, "UTC-04:00", "UTC-05:00")] // and falls back on Sunday 7 November 2027
    public void Local_times_and_offsets_follow_the_zone_on_each_date(int y, int mo, int d, string before, string after)
    {
        var people = new[] { P(1, Utc), P(2, NewYork) };
        var found = CollabAvailabilityEngine.Search(people, U(y, mo, d), U(y, mo, d).AddDays(6), 60, 400);
        found.Slots.Should().NotBeEmpty();
        var seen = new HashSet<string>();
        foreach (var s in found.Slots)
        {
            var ny = s.People.Single(p => p.Id == 2);
            seen.Add(ny.Offset);
            // the local time shown is the instant converted with the offset in force on that date
            ny.Local.Should().Contain(CollabAvailabilityEngine.Local(NewYork, s.Start).ToString("HH:mm"));
            ny.Offset.Should().Be(NewYork.GetUtcOffset(DateTime.SpecifyKind(s.Start, DateTimeKind.Utc)) == TimeSpan.FromHours(-5) ? "UTC-05:00" : "UTC-04:00");
        }
        seen.Should().Contain(new[] { before, after });
    }

    [Fact]
    public void Every_slot_sits_inside_working_hours_on_both_sides_of_a_clock_change()
    {
        foreach (var start in new[] { U(2027, 3, 8), U(2027, 11, 1) })
        {
            var ana = new AvailPerson(1, "Ana", NewYork, 62, 9 * 60, 17 * 60, new List<(DateTime, DateTime)>());
            var found = CollabAvailabilityEngine.Search(new[] { ana }, start, start.AddDays(14), 45, 1000);
            found.InHours.Should().BeGreaterThan(0);
            // every candidate the search would offer, not just the best five
            for (var t = start; t < start.AddDays(14); t = t.AddMinutes(15))
            {
                var inside = CollabAvailabilityEngine.InHours(ana, t, t.AddMinutes(45));
                var l = CollabAvailabilityEngine.Local(NewYork, t);
                var expected = l.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && l.TimeOfDay >= TimeSpan.FromHours(9) && l.TimeOfDay + TimeSpan.FromMinutes(45) <= TimeSpan.FromHours(17);
                inside.Should().Be(expected, $"at {t:u}");
            }
        }
    }

    [Fact]
    public void A_busy_hour_blocks_the_right_instant_after_spring_forward()
    {
        // Monday 15 March 2027, 9:00-10:00 in New York is 13:00-14:00 UTC (EDT), not 14:00-15:00 (the winter offset)
        var ana = P(1, NewYork, (U(2027, 3, 15, 13), U(2027, 3, 15, 14)));
        var found = CollabAvailabilityEngine.Search(new[] { ana }, U(2027, 3, 15, 12), U(2027, 3, 15, 22), 60, 50);
        found.Slots.Should().NotContain(s => s.Start < U(2027, 3, 15, 14) && s.End > U(2027, 3, 15, 13));
        // 10:00 EDT (14:00 UTC) is free: the winter offset would have wrongly blocked it
        CollabAvailabilityEngine.IsBusy(ana, U(2027, 3, 15, 14), U(2027, 3, 15, 15)).Should().BeFalse();
        CollabAvailabilityEngine.IsBusy(ana, U(2027, 3, 15, 13), U(2027, 3, 15, 14)).Should().BeTrue();
    }

    [Fact]
    public void A_repeating_meeting_counts_in_later_weeks_across_a_clock_change()
    {
        // every Friday 10:00 New York, started 5 March 2027: 15:00 UTC before the change, 14:00 UTC after it
        var rule = CollabRule.Parse("FREQ=WEEKLY;BYDAY=FR;COUNT=4")!;
        var starts = rule.Expand(U(2027, 3, 5, 15), NewYork);
        starts.Should().HaveCount(4);
        Local(NewYork, starts[0]).Should().EndWith("10:00");
        Local(NewYork, starts[3]).Should().EndWith("10:00");
        starts[3].Hour.Should().Be(14); // 26 March is after the change
        var busy = starts.Select(s => (s, s.AddMinutes(60))).ToArray();
        var ana = P(1, NewYork, busy);
        var found = CollabAvailabilityEngine.Search(new[] { ana }, U(2027, 3, 1), U(2027, 4, 2), 60, 200);
        foreach (var s in found.Slots) busy.Any(b => b.Item1 < s.End && b.Item2 > s.Start).Should().BeFalse();
        // and the occurrence a month later is still excluded
        CollabAvailabilityEngine.IsBusy(ana, starts[3], starts[3].AddMinutes(30)).Should().BeTrue();
    }

    [Fact]
    public void Slots_are_free_for_everyone_best_five_at_most_and_in_a_stable_order()
    {
        var busy1 = new[] { (U(2027, 6, 7, 9), U(2027, 6, 7, 12)) };
        var busy2 = new[] { (U(2027, 6, 7, 11), U(2027, 6, 7, 14)) };
        var people = new[] { P(1, Utc, busy1), P(2, Utc, busy2), P(3, Utc) };
        var a = CollabAvailabilityEngine.Search(people, U(2027, 6, 7), U(2027, 6, 14), 45);
        var b = CollabAvailabilityEngine.Search(people, U(2027, 6, 7), U(2027, 6, 14), 45);
        a.Slots.Should().HaveCount(5);
        a.Slots.Select(s => s.Start).Should().Equal(b.Slots.Select(s => s.Start));
        foreach (var s in a.Slots)
        {
            s.Free.Should().Be(3);
            people.Any(p => CollabAvailabilityEngine.IsBusy(p, s.Start, s.End)).Should().BeFalse();
        }
        // best first: earlier days first, and none of the five overlap
        a.Slots.Select(s => s.Start.Date).Should().BeInAscendingOrder();
        a.Slots.Zip(a.Slots.Skip(1)).Should().OnlyContain(x => x.First.End <= x.Second.Start || x.Second.End <= x.First.Start);
    }

    [Fact]
    public void An_eight_hour_meeting_with_a_busy_morning_gives_an_empty_state_that_names_who_blocks()
    {
        var people = new[] { P(1, Utc, (U(2027, 6, 7, 9), U(2027, 6, 7, 10))), P(2, Utc) };
        // 9-17 is exactly 8 hours and Monday is blocked; the next days are free, so use a window of one day
        var found = CollabAvailabilityEngine.Search(people, U(2027, 6, 7), U(2027, 6, 8), 480);
        found.Slots.Should().BeEmpty();
        found.Blockers.Should().ContainSingle(b => b.Id == 1 && b.Text.Contains("busy"));
        found.NearMisses.Should().NotBeEmpty();
        // longer than anybody's working day
        var nine = CollabAvailabilityEngine.Search(people, U(2027, 6, 7), U(2027, 6, 14), 540);
        nine.Slots.Should().BeEmpty();
        nine.Blockers.Should().NotBeEmpty();
        nine.Blockers.Should().OnlyContain(b => b.Text.Contains("working hours"));
    }

    [Fact]
    public void Edited_working_hours_limit_the_slots()
    {
        var ana = new AvailPerson(1, "Ana", Utc, 62, 10 * 60, 14 * 60, new List<(DateTime, DateTime)>());
        var found = CollabAvailabilityEngine.Search(new[] { ana }, U(2027, 6, 7), U(2027, 6, 14), 30, 50);
        found.Slots.Should().NotBeEmpty();
        found.Slots.Should().OnlyContain(s => s.Start.TimeOfDay >= TimeSpan.FromHours(10) && s.End.TimeOfDay <= TimeSpan.FromHours(14));
    }

    // ---- the service: busy only, working hours, polls ----

    private readonly string _name = Guid.NewGuid().ToString();

    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);

    private (CollabAvailabilityService Svc, AppDbContext Db) Service()
    {
        var db = Open();
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var meetings = new CollabService(db, new ConfigurationBuilder().Build(), null!, NullLogger<CollabService>.Instance, services);
        return (new CollabAvailabilityService(db, meetings, services), db);
    }

    private void Seed()
    {
        var db = Open();
        if (db.Users.Any()) return;
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner", Email = "owner@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Ana, CompanyId = Company, Name = "Ana", Email = "ana@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Tom, CompanyId = Company, Name = "Tom", Email = "tom@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Bea, CompanyId = Company, Name = "Bea", Email = "bea@acme.test", Kind = "user", Status = "active" });
        // factory-test meetings the next Monday: Owner 9-11, Ana 10-12 (and weekly), Tom invited 13-15 (declined one at 15-16)
        var monday = Next(DayOfWeek.Monday);
        Meeting(db, "factory-test secret planning", Owner, monday.AddHours(9), monday.AddHours(11));
        Meeting(db, "factory-test salary talk", Ana, monday.AddHours(10), monday.AddHours(12), series: true);
        Meeting(db, "factory-test one to one", Owner, monday.AddHours(13), monday.AddHours(15), new CollabAttendee { Email = "tom@acme.test", Status = "accepted" });
        Meeting(db, "factory-test declined", Owner, monday.AddHours(15), monday.AddHours(16), new CollabAttendee { Email = "tom@acme.test", Status = "declined" });
        db.SaveChanges();
    }

    private static DateTime Next(DayOfWeek d)
    {
        var t = DateTime.UtcNow.Date.AddDays(7);
        while (t.DayOfWeek != d) t = t.AddDays(1);
        return DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
    }

    private static void Meeting(AppDbContext db, string title, long organizer, DateTime start, DateTime end, CollabAttendee? guest = null, bool series = false)
    {
        var uid = Guid.NewGuid().ToString("N");
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = organizer, Title = title, StartsAt = start, EndsAt = end, TimeZone = "UTC", Room = "r" + uid, Uid = uid + "@x",
            Attendees = guest == null ? new() : new() { guest },
        });
        if (series)
            for (var i = 1; i <= 3; i++)
                db.CollabMeetings.Add(new CollabMeetingDb
                {
                    Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = organizer, Title = title, StartsAt = start.AddDays(7 * i), EndsAt = end.AddDays(7 * i), TimeZone = "UTC", Room = "r" + uid, Uid = $"{uid}-{i}@x",
                    SeriesId = Guid.NewGuid(), Attendees = new(),
                });
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    [Fact]
    public async Task No_suggested_slot_overlaps_anybodys_busy_time_including_later_repeats()
    {
        Seed();
        var (svc, _) = Service();
        var monday = Next(DayOfWeek.Monday);
        var res = Json(await svc.FindAsync(Company, Owner, new CollabFindInput { Attendees = new() { "ana@acme.test", "tom@acme.test" }, Minutes = 60, From = DateTime.SpecifyKind(monday, DateTimeKind.Utc), Days = 21, TimeZone = "UTC" }, default));
        var slots = res.GetProperty("slots").EnumerateArray().ToList();
        slots.Should().HaveCount(5);
        var busy = new List<(DateTime, DateTime)> { (monday.AddHours(9), monday.AddHours(12)), (monday.AddHours(13), monday.AddHours(16)) }; // 15-16 is the owner's own meeting (Tom declined it)
        busy.AddRange(Enumerable.Range(1, 3).Select(i => (monday.AddDays(7 * i).AddHours(10), monday.AddDays(7 * i).AddHours(12))));
        foreach (var s in slots)
        {
            var a = s.GetProperty("start").GetDateTime().ToUniversalTime();
            var b = s.GetProperty("end").GetDateTime().ToUniversalTime();
            busy.Any(x => DateTime.SpecifyKind(x.Item1, DateTimeKind.Utc) < b && DateTime.SpecifyKind(x.Item2, DateTimeKind.Utc) > a).Should().BeFalse();
            s.GetProperty("free").GetInt32().Should().Be(3);
            s.GetProperty("people").GetArrayLength().Should().Be(3);
        }
        res.GetRawText().Should().NotContain("factory-test");
    }

    [Fact]
    public async Task Availability_returns_start_and_end_only_never_titles()
    {
        Seed();
        var (svc, _) = Service();
        var monday = Next(DayOfWeek.Monday);
        var res = Json(await svc.BusyForAsync(Company, new[] { "ana@acme.test", "tom@acme.test" }, DateTime.SpecifyKind(monday, DateTimeKind.Utc), DateTime.SpecifyKind(monday.AddDays(1), DateTimeKind.Utc), default));
        var text = res.GetRawText();
        text.Should().NotContain("factory-test").And.NotContain("title").And.NotContain("attendees").And.NotContain("room");
        var ana = res.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Ana");
        ana.GetProperty("busy").GetArrayLength().Should().Be(1);
        // Tom's declined meeting does not block him
        var tom = res.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Tom");
        tom.GetProperty("busy").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Working_hours_default_then_persist_and_limit_suggestions()
    {
        Seed();
        var (svc, _) = Service();
        var first = Json(await svc.HoursAsync(Company, Ana, "UTC", default));
        first.GetProperty("start").GetInt32().Should().Be(540);
        first.GetProperty("end").GetInt32().Should().Be(1020);
        first.GetProperty("days").EnumerateArray().Select(x => x.GetInt32()).Should().Equal(1, 2, 3, 4, 5);
        first.GetProperty("isDefault").GetBoolean().Should().BeTrue();

        await svc.SaveHoursAsync(Company, Ana, new CollabWorkingHoursInput { TimeZone = "UTC", Days = new() { 1, 2, 3, 4, 5 }, Start = 600, End = 840 }, default);
        var again = Json(await Service().Svc.HoursAsync(Company, Ana, "UTC", default));
        again.GetProperty("start").GetInt32().Should().Be(600);
        again.GetProperty("isDefault").GetBoolean().Should().BeFalse();

        var monday = Next(DayOfWeek.Monday);
        var res = Json(await Service().Svc.FindAsync(Company, Owner, new CollabFindInput { Attendees = new() { "ana@acme.test" }, Minutes = 30, From = DateTime.SpecifyKind(monday, DateTimeKind.Utc), TimeZone = "UTC" }, default));
        foreach (var s in res.GetProperty("slots").EnumerateArray())
        {
            var a = s.GetProperty("start").GetDateTime().ToUniversalTime().TimeOfDay;
            var b = s.GetProperty("end").GetDateTime().ToUniversalTime().TimeOfDay;
            a.Should().BeGreaterThanOrEqualTo(TimeSpan.FromHours(10));
            b.Should().BeLessThanOrEqualTo(TimeSpan.FromHours(14));
        }
        await Assert.ThrowsAsync<CollabException>(() => svc.SaveHoursAsync(Company, Ana, new CollabWorkingHoursInput { Days = new(), Start = 540, End = 1020 }, default));
        await Assert.ThrowsAsync<CollabException>(() => svc.SaveHoursAsync(Company, Ana, new CollabWorkingHoursInput { Days = new() { 1 }, Start = 900, End = 600 }, default));
    }

    [Fact]
    public async Task Polls_are_for_the_people_on_them_and_only_the_organizer_decides()
    {
        Seed();
        var monday = Next(DayOfWeek.Monday);
        var slots = new List<DateTime> { DateTime.SpecifyKind(monday.AddHours(16), DateTimeKind.Utc), DateTime.SpecifyKind(monday.AddDays(1).AddHours(9), DateTimeKind.Utc), DateTime.SpecifyKind(monday.AddDays(2).AddHours(9), DateTimeKind.Utc) };
        var (svc, _) = Service();
        var made = Json(await svc.CreatePollAsync(Company, Owner, new CollabPollInput { Title = "factory-test sync", Minutes = 30, Attendees = new() { "ana@acme.test", "tom@acme.test" }, Slots = slots }, default));
        var id = made.GetProperty("id").GetGuid();
        var slotIds = made.GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("id").GetGuid()).ToList();
        slotIds.Should().HaveCount(3);

        // Ana answers, reopens and changes one answer
        await svc.VoteAsync(Company, Ana, id, new CollabPollVotesInput { Answers = new() { [slotIds[0]] = "yes", [slotIds[1]] = "maybe", [slotIds[2]] = "no" } }, default);
        await svc.VoteAsync(Company, Ana, id, new CollabPollVotesInput { Answers = new() { [slotIds[2]] = "yes" } }, default);
        var anaView = Json(await svc.GetPollAsync(Company, Ana, id, default));
        anaView.GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("mine").GetString()).Should().Equal("yes", "maybe", "yes");
        anaView.GetProperty("slots")[0].GetProperty("answers").ValueKind.Should().Be(JsonValueKind.Null); // the grid is the organizer's

        await svc.VoteAsync(Company, Tom, id, new CollabPollVotesInput { Answers = new() { [slotIds[0]] = "maybe" } }, default);
        var org = Json(await svc.GetPollAsync(Company, Owner, id, default));
        org.GetProperty("slots")[0].GetProperty("score").GetInt32().Should().Be(3); // yes 2 + maybe 1
        org.GetProperty("slots")[0].GetProperty("answers").GetArrayLength().Should().Be(3);

        // somebody not on the poll sees nothing, as for a poll that doesn't exist
        var outsider = await Assert.ThrowsAsync<CollabException>(() => svc.GetPollAsync(Company, Bea, id, default));
        outsider.Status.Should().Be(404);
        (await Assert.ThrowsAsync<CollabException>(() => svc.VoteAsync(Company, Bea, id, new CollabPollVotesInput { Answers = new() { [slotIds[0]] = "yes" } }, default))).Status.Should().Be(404);
        (await svc.ListPollsAsync(Company, Bea, default)).Should().BeEmpty();
        (await svc.ListPollsAsync(Company, Ana, default)).Should().HaveCount(1);

        // a participant can't pick or close
        (await Assert.ThrowsAsync<CollabException>(() => svc.PickAsync(Company, Ana, id, slotIds[0], default))).Status.Should().Be(403);
        (await Assert.ThrowsAsync<CollabException>(() => svc.ClosePollAsync(Company, Ana, id, default))).Status.Should().Be(403);

        // a closed poll takes no more answers
        await svc.ClosePollAsync(Company, Owner, id, default);
        (await Assert.ThrowsAsync<CollabException>(() => svc.VoteAsync(Company, Ana, id, new CollabPollVotesInput { Answers = new() { [slotIds[0]] = "no" } }, default))).Status.Should().Be(409);
    }

    [Fact]
    public async Task A_poll_reaches_company_members_only()
    {
        Seed();
        var (svc, _) = Service();
        var slot = DateTime.SpecifyKind(Next(DayOfWeek.Tuesday).AddHours(9), DateTimeKind.Utc);
        var ex = await Assert.ThrowsAsync<CollabException>(() => svc.CreatePollAsync(Company, Owner, new CollabPollInput { Title = "factory-test", Attendees = new() { "ana@acme.test", "someone@elsewhere.example" }, Slots = new() { slot } }, default));
        ex.Status.Should().Be(400);
        ex.Message.Should().Contain("company members only");
        // an outside address is ignored by Find a time (it has no calendar here) and listed as skipped
        var res = Json(await svc.FindAsync(Company, Owner, new CollabFindInput { Attendees = new() { "ana@acme.test", "someone@elsewhere.example" }, Minutes = 30, TimeZone = "UTC" }, default));
        res.GetProperty("skipped").EnumerateArray().Select(x => x.GetString()).Should().Equal("someone@elsewhere.example");
    }
}
