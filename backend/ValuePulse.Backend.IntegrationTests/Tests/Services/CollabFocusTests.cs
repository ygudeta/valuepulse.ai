using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Chat focus (A25): status, Do not disturb, levels, stars, sections, the calendar status and the launcher count.</summary>
public class CollabFocusTests
{
    private const long Company = 1, Owner = 2, Ana = 3, RelayId = 11;
    private static readonly Guid Meeting = Guid.NewGuid();

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabFocusTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();
        var db = Open().Db;
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner", Email = "owner@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Ana, CompanyId = Company, Name = "Ana", Email = "ana@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = RelayId, CompanyId = Company, Name = "Relay (AI agent)", Email = "vpc_relay@service.valuepulse.invalid", Kind = "service", Status = "active" });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat, CollabFocusService Svc) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var hub = _services.GetRequiredService<IHubContext<CollabHub>>();
        var chat = new CollabChatService(db, hub, null!, index, _services);
        return (db, chat, new CollabFocusService(db, chat, hub));
    }

    private static T Get<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    private async Task<Guid> ChannelAsync()
    {
        var created = await Open().Chat.CreateChannelAsync(Company, Owner, new CollabChannelInput { Name = "factory-test-" + Guid.NewGuid().ToString("N")[..8], Private = true, Members = new() { Ana } }, default);
        return Get<Guid>(created, "id");
    }

    [Theory]
    [InlineData(false, "all", false, false)]
    [InlineData(false, "all", true, false)]
    [InlineData(false, "mentions", false, true)]
    [InlineData(false, "mentions", true, false)]
    [InlineData(false, "muted", false, true)]
    [InlineData(false, "muted", true, false)]
    [InlineData(true, "all", false, true)]
    [InlineData(true, "all", true, true)]
    [InlineData(true, "muted", true, true)]
    public void One_rule_decides_what_is_silent(bool dnd, string level, bool mention, bool silent) =>
        FocusRules.Silent(dnd, level, mention).Should().Be(silent);

    [Fact]
    public async Task A_status_is_shown_to_others_and_clears_by_itself()
    {
        await Open().Svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Emoji = "🏠", Text = "Working from home", ClearAfterMinutes = 30 }, default);
        var seen = await Open().Svc.StatusesAsync(Company, default);
        seen.Cast<CollabFocusService.FocusView>().Single().Should().Match<CollabFocusService.FocusView>(v => v.UserId == Owner && v.Text == "Working from home" && v.Emoji == "🏠");

        // the time passes: nobody sees it any more
        var db = Open().Db;
        (await db.CollabFocus.SingleAsync()).StatusUntil = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        (await Open().Svc.StatusesAsync(Company, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Do_not_disturb_is_visible_with_its_end_and_ends_by_itself()
    {
        await Open().Svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Dnd = true, DndMinutes = 60 }, default);
        var v = (await Open().Svc.StatusesAsync(Company, default)).Cast<CollabFocusService.FocusView>().Single();
        v.Dnd.Should().BeTrue();
        v.DndUntil.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(60), TimeSpan.FromMinutes(1));

        var db = Open().Db;
        (await db.CollabFocus.SingleAsync()).DndUntil = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        (await Open().Svc.StatusesAsync(Company, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Clearing_the_status_keeps_do_not_disturb_on()
    {
        await Open().Svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Emoji = "🏠", Text = "Home", ClearAfterMinutes = 30, Dnd = true, DndMinutes = 60 }, default);
        await Open().Svc.ClearStatusAsync(Company, Owner, default);
        var row = await Open().Db.CollabFocus.SingleAsync();
        row.Emoji.Should().BeNull();
        row.StatusText.Should().BeNull();
        row.StatusUntil.Should().BeNull();
        row.Dnd.Should().BeTrue();
        row.DndUntil.Should().NotBeNull();
    }

    [Fact]
    public async Task A_status_longer_than_allowed_or_a_bad_time_is_refused()
    {
        var svc = Open().Svc;
        var tooLong = async () => await svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Text = new string('x', 101) }, default);
        (await tooLong.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(400);
        var bad = async () => await svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Text = "x", ClearAfterMinutes = -5 }, default);
        (await bad.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(400);
    }

    [Fact]
    public async Task Levels_stars_and_sections_are_kept_and_belong_only_to_their_person()
    {
        var channel = await ChannelAsync();
        var owner = Open().Svc;
        await owner.SetLevelAsync(Company, Owner, channel, "muted", default);
        await owner.SetStarAsync(Company, Owner, channel, true, default);
        var section = Get<long>(await owner.CreateSectionAsync(Company, Owner, "Projects", default), "Id");
        await owner.MoveAsync(Company, Owner, channel, section, default);
        await owner.CollapseSectionAsync(Owner, section, true, default);

        // a new session (a fresh context) returns the same
        var mine = await Open().Svc.MineAsync(Company, Owner, default);
        Get<Dictionary<Guid, string>>(mine, "levels")[channel].Should().Be("muted");
        Get<List<Guid>>(mine, "stars").Should().Contain(channel);
        var sections = Get<IEnumerable<object>>(mine, "sections").ToList();
        Get<bool>(sections.Single(), "Collapsed").Should().BeTrue();
        Get<List<Guid>>(sections.Single(), "channels").Should().Contain(channel);

        // someone else sees none of it, and cannot touch the owner's section
        var other = await Open().Svc.MineAsync(Company, Ana, default);
        Get<Dictionary<Guid, string>>(other, "levels").Should().BeEmpty();
        Get<List<Guid>>(other, "stars").Should().BeEmpty();
        Get<IEnumerable<object>>(other, "sections").Should().BeEmpty();
        var rename = async () => await Open().Svc.RenameSectionAsync(Ana, section, "mine now", default);
        (await rename.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(404);
        var collapse = async () => await Open().Svc.CollapseSectionAsync(Ana, section, false, default);
        (await collapse.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(404);
    }

    [Fact]
    public async Task A_channel_the_person_cannot_see_cannot_be_given_a_level()
    {
        var channel = await ChannelAsync();
        var db = Open().Db;
        db.Users.Add(new UserDB { Id = 9, CompanyId = Company, Name = "Outsider", Email = "out@acme.test", Kind = "user", Status = "active" });
        await db.SaveChangesAsync();
        var set = async () => await Open().Svc.SetLevelAsync(Company, 9, channel, "muted", default);
        await set.Should().ThrowAsync<CollabException>();
    }

    [Fact]
    public async Task A_level_must_be_one_of_the_three()
    {
        var channel = await ChannelAsync();
        var set = async () => await Open().Svc.SetLevelAsync(Company, Owner, channel, "loud", default);
        (await set.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(400);
    }

    [Fact]
    public async Task In_a_meeting_shows_no_title_and_follows_the_switch()
    {
        var db = Open().Db;
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Ana, Title = "factory-test-secret-title", Agenda = "factory-test-secret-agenda", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-5), EndsAt = DateTime.UtcNow.AddMinutes(25),
            Attendees = new() { new CollabAttendee { Email = "owner@acme.test", Name = "Owner", Status = "accepted" } },
        });
        await db.SaveChangesAsync();

        var on = await Open().Svc.StatusesAsync(Company, default);
        var views = on.Cast<CollabFocusService.FocusView>().ToList();
        views.Select(v => v.UserId).Should().BeEquivalentTo(new[] { Owner, Ana });
        views.Should().OnlyContain(v => v.Text == "In a meeting" && v.Meeting);
        JsonSerializer.Serialize(on).Should().NotContain("secret");
        JsonSerializer.Serialize(await Open().Svc.MineAsync(Company, Owner, default)).Should().NotContain("secret");

        await Open().Svc.SetCalendarStatusAsync(Company, Owner, false, default);
        (await Open().Svc.StatusesAsync(Company, default)).Cast<CollabFocusService.FocusView>().Select(v => v.UserId).Should().BeEquivalentTo(new[] { Ana });
        Get<bool>(await Open().Svc.MineAsync(Company, Owner, default), "calendarStatus").Should().BeFalse();
    }

    [Fact]
    public async Task A_cancelled_or_finished_meeting_gives_no_status()
    {
        var db = Open().Db;
        db.CollabMeetings.AddRange(
            new CollabMeetingDb { Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = Owner, Title = "t", Room = "r", Uid = "u1", Status = "cancelled", StartsAt = DateTime.UtcNow.AddMinutes(-5), EndsAt = DateTime.UtcNow.AddMinutes(25) },
            new CollabMeetingDb { Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = Owner, Title = "t", Room = "r", Uid = "u2", Status = "scheduled", StartsAt = DateTime.UtcNow.AddHours(-2), EndsAt = DateTime.UtcNow.AddHours(-1) });
        await db.SaveChangesAsync();
        (await Open().Svc.StatusesAsync(Company, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_launcher_count_skips_muted_messages_and_Do_not_disturb_but_keeps_mentions()
    {
        var channel = await ChannelAsync();
        await Open().Chat.PostAsync(Company, Ana, channel, new CollabPostInput { Body = "plain one" }, default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(1);

        await Open().Svc.SetLevelAsync(Company, Owner, channel, "muted", default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(0); // muted: plain message adds nothing

        await Open().Chat.PostAsync(Company, Ana, channel, new CollabPostInput { Body = "hey @[Owner](user:2)" }, default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(1); // a mention is still counted
        var row = Open().Chat.ChannelsAsync(Company, Owner, default).Result.Single(c => Get<Guid>(c, "id") == channel);
        Get<int>(row, "mentions").Should().Be(1); // and marked in the sidebar

        await Open().Svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Dnd = true, DndMinutes = 30 }, default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(0); // Do not disturb: no count at all
        Get<int>(Open().Chat.ChannelsAsync(Company, Owner, default).Result.Single(c => Get<Guid>(c, "id") == channel), "mentions").Should().Be(1); // still marked
    }

    [Fact]
    public async Task Mentions_only_counts_a_mention_but_not_a_plain_message()
    {
        var channel = await ChannelAsync();
        await Open().Svc.SetLevelAsync(Company, Owner, channel, "mentions", default);
        await Open().Chat.PostAsync(Company, Ana, channel, new CollabPostInput { Body = "plain" }, default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(0);
        await Open().Chat.PostAsync(Company, Ana, channel, new CollabPostInput { Body = "@[Owner](user:2) ping" }, default);
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(1);
    }

    [Fact]
    public async Task An_agent_is_told_the_same_thing_whoever_is_on_Do_not_disturb()
    {
        var db = Open().Db;
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "Standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddMinutes(30),
            Attendees = new() { new CollabAttendee { Email = "vpc_relay@service.valuepulse.invalid", Name = "Relay (AI agent)", Status = "accepted", Agent = true, AgentUserId = RelayId } },
        });
        await db.SaveChangesAsync();
        var channel = await Open().Chat.MeetingThreadAsync(Company, Meeting, default);

        var before = await Open().Chat.PostAsAgentReportedAsync(Company, channel, RelayId, "status one", default);
        await Open().Svc.SetStatusAsync(Company, Owner, new CollabStatusInput { Dnd = true }, default);
        await Open().Svc.SetLevelAsync(Company, Owner, channel, "muted", default);
        var after = await Open().Chat.PostAsAgentReportedAsync(Company, channel, RelayId, "status two", default);

        Get<string>(before, "note").Should().Be(Get<string>(after, "note")).And.Contain("delivered silently");
        // and the owner's launcher count did not move for either post
        (await Open().Chat.UnreadTotalAsync(Company, Owner, default)).Should().Be(0);
    }
}
