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

/// <summary>Chat follow-ups (A12): reminders, scheduled messages, drafts, saved items, mark unread.</summary>
public class CollabFollowUpTests
{
    private const long Company = 1, Owner = 2, Ana = 3, Bea = 4;

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabFollowUpTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();
        var db = Open().Db;
        foreach (var (id, n) in new[] { (Owner, "Owner"), (Ana, "Ana"), (Bea, "Bea") })
            db.Users.Add(new UserDB { Id = id, CompanyId = Company, Name = n, Email = n.ToLower() + "@acme.test", Kind = "user", Status = "active" });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat, CollabFollowUpService Svc) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var hub = _services.GetRequiredService<IHubContext<CollabHub>>();
        var chat = new CollabChatService(db, hub, null!, index, _services);
        return (db, chat, new CollabFollowUpService(db, chat, hub));
    }

    private async Task DueNowAsync(Action<AppDbContext> change) { var db = Open().Db; change(db); await db.SaveChangesAsync(); }

    private static T Get<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    private async Task<(Guid Channel, long MessageId)> PrivateChannelWithMessageAsync()
    {
        var (db, chat, _) = Open();
        var created = await chat.CreateChannelAsync(Company, Owner, new CollabChannelInput { Name = "factory-test-" + Guid.NewGuid().ToString("N")[..8], Private = true, Members = new() { Ana, Bea } }, default);
        var channel = Get<Guid>(created, "id");
        await chat.PostAsync(Company, Ana, channel, new CollabPostInput { Body = "please review the plan" }, default);
        return (channel, (await db.CollabMessages.FirstAsync(m => m.ChannelId == channel)).Id);
    }

    [Fact]
    public void Tomorrow_nine_is_nine_on_the_persons_own_clock_in_two_zones()
    {
        var now = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
        var berlin = CollabFollowUpService.Resolve("tomorrow", null, "Europe/Berlin", now);
        var tokyo = CollabFollowUpService.Resolve("tomorrow", null, "Asia/Tokyo", now);
        berlin.Should().Be(new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc)); // 09:00 CET
        tokyo.Should().Be(new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));  // 09:00 JST
        CollabFollowUpService.Label(berlin, "Europe/Berlin").Should().Contain("09:00").And.Contain("Europe/Berlin");
        CollabFollowUpService.Resolve("nextweek", null, "Europe/Berlin", now).Should().Be(new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc)); // Monday
        CollabFollowUpService.Resolve("1h", null, "Asia/Tokyo", now).Should().Be(now.AddHours(1));
    }

    [Fact]
    public async Task A_reminder_fires_once_even_if_its_job_runs_twice()
    {
        var (channel, message) = await PrivateChannelWithMessageAsync();
        var (db, _, svc) = Open();
        var made = await svc.RemindAsync(Company, Bea, message, new CollabRemindInput { Preset = "custom", At = DateTime.UtcNow.AddMinutes(5), TimeZone = "Europe/Berlin" }, default);
        var id = Get<long>(made, "id");
        await svc.FireReminderAsync(id); // not due yet: nothing
        (await Open().Db.CollabFollowUps.FirstAsync(f => f.Id == id)).Status.Should().Be("pending");
        await DueNowAsync(db => db.CollabFollowUps.Where(f => f.Id == id).ToList().ForEach(f => f.DueAt = DateTime.UtcNow.AddSeconds(-1)));
        await Open().Svc.FireReminderAsync(id);
        var fired = await Open().Db.CollabFollowUps.FirstAsync(f => f.Id == id);
        fired.Status.Should().Be("fired");
        var firedAt = fired.FiredAt;
        await Open().Svc.FireReminderAsync(id); // a second run does nothing
        (await Open().Db.CollabFollowUps.FirstAsync(f => f.Id == id)).FiredAt.Should().Be(firedAt);
    }

    [Fact]
    public async Task A_scheduled_message_posts_once_as_the_person_and_a_second_run_posts_nothing()
    {
        var (channel, _) = await PrivateChannelWithMessageAsync();
        var (db, _, svc) = Open();
        var made = await svc.ScheduleAsync(Company, Ana, channel, new CollabScheduleInput { Body = "see you at 3", Preset = "custom", At = DateTime.UtcNow.AddMinutes(5), TimeZone = "Asia/Tokyo" }, default);
        var id = Get<long>(made, "id");
        await svc.FireScheduledAsync(id);
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "see you at 3")).Should().Be(0); // not due
        await DueNowAsync(db => db.CollabScheduledMessages.Where(s => s.Id == id).ToList().ForEach(s => s.SendAt = DateTime.UtcNow.AddSeconds(-1)));
        await Open().Svc.FireScheduledAsync(id);
        await Open().Svc.FireScheduledAsync(id);
        await Open().Svc.SweepAsync(Company, Ana, default); // the restart sweep uses the same claim
        var posted = await Open().Db.CollabMessages.Where(m => m.Body == "see you at 3").ToListAsync();
        posted.Should().ContainSingle().Which.UserId.Should().Be(Ana);
        (await Open().Db.CollabScheduledMessages.FirstAsync(s => s.Id == id)).Status.Should().Be("sent");
    }

    [Fact]
    public async Task The_sweep_delivers_a_message_whose_job_was_lost_while_the_service_was_down()
    {
        var (channel, _) = await PrivateChannelWithMessageAsync();
        var (db, _, _) = Open();
        db.CollabScheduledMessages.Add(new CollabScheduledMessageDb { CompanyId = Company, UserId = Ana, ChannelId = channel, Body = "missed while down", SendAt = DateTime.UtcNow.AddMinutes(-3), TimeZone = "UTC" });
        await db.SaveChangesAsync();
        await Open().Svc.SweepAsync(Company, Ana, default);
        await Open().Svc.SweepAsync(Company, Ana, default);
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "missed while down")).Should().Be(1);
    }

    [Fact]
    public async Task A_person_removed_from_the_channel_posts_nothing_and_the_text_becomes_a_draft_with_the_reason()
    {
        var (channel, _) = await PrivateChannelWithMessageAsync();
        var (_, _, svc) = Open();
        var id = Get<long>(await svc.ScheduleAsync(Company, Ana, channel, new CollabScheduleInput { Body = "late note", Preset = "custom", At = DateTime.UtcNow.AddSeconds(1) }, default), "id");
        await Open().Chat.LeaveAsync(Company, Ana, channel, default);
        await Task.Delay(1500);
        await Open().Svc.FireScheduledAsync(id);
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "late note")).Should().Be(0);
        var draft = await Open().Db.CollabDrafts.FirstAsync(d => d.UserId == Ana && d.ChannelId == channel);
        draft.Body.Should().Be("late note");
        draft.Reason.Should().Contain("no longer in this conversation");
        (await Open().Db.CollabScheduledMessages.FirstAsync(s => s.Id == id)).Status.Should().Be("draft");
    }

    [Fact]
    public async Task Edit_changes_what_is_sent_send_now_posts_and_cancel_posts_nothing()
    {
        var (channel, _) = await PrivateChannelWithMessageAsync();
        var (_, _, svc) = Open();
        var a = Get<long>(await svc.ScheduleAsync(Company, Ana, channel, new CollabScheduleInput { Body = "first", Preset = "1h" }, default), "id");
        await Open().Svc.EditScheduledAsync(Company, Ana, a, new CollabScheduleInput { Body = "edited text", Preset = "tomorrow", TimeZone = "Europe/Berlin" }, default);
        await Open().Svc.SendNowAsync(Company, Ana, a, default);
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "edited text")).Should().Be(1);
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "first")).Should().Be(0);
        var b = Get<long>(await Open().Svc.ScheduleAsync(Company, Ana, channel, new CollabScheduleInput { Body = "never sent", Preset = "1h" }, default), "id");
        await Open().Svc.CancelScheduledAsync(Company, Ana, b, default);
        await NotFound(() => Open().Svc.SendNowAsync(Company, Ana, b, default));
        (await Open().Db.CollabMessages.CountAsync(m => m.Body == "never sent")).Should().Be(0);
    }

    [Fact]
    public async Task A_saved_message_from_a_channel_the_person_left_shows_the_channel_name_and_no_content()
    {
        var (channel, message) = await PrivateChannelWithMessageAsync();
        var (_, chat, svc) = Open();
        await svc.SaveAsync(Company, Bea, message, default);
        var before = JsonSerializer.Serialize(await Open().Svc.LaterAsync(Company, Bea, default));
        before.Should().Contain("please review the plan");
        await Open().Chat.LeaveAsync(Company, Bea, channel, default);
        var after = JsonSerializer.Serialize(await Open().Svc.LaterAsync(Company, Bea, default));
        after.Should().NotContain("please review the plan").And.NotContain("Ana").And.Contain("You no longer have access to this channel").And.Contain("factory-test-");
    }

    [Fact]
    public async Task Other_people_cannot_see_or_change_a_persons_follow_ups()
    {
        var (channel, message) = await PrivateChannelWithMessageAsync();
        var (_, _, svc) = Open();
        var saved = Get<long>(await svc.SaveAsync(Company, Bea, message, default), "id");
        var sched = Get<long>(await svc.ScheduleAsync(Company, Bea, channel, new CollabScheduleInput { Body = "mine", Preset = "1h" }, default), "id");
        await svc.SaveDraftAsync(Company, Bea, channel, "my draft", default);
        JsonSerializer.Serialize(await Open().Svc.LaterAsync(Company, Ana, default)).Should().NotContain("please review");
        JsonSerializer.Serialize(await Open().Svc.ScheduledAsync(Company, Ana, default)).Should().NotContain("mine");
        JsonSerializer.Serialize(await Open().Svc.DraftsAsync(Company, Ana, default)).Should().NotContain("my draft");
        await NotFound(() => Open().Svc.DoneAsync(Company, Ana, saved, default));
        await NotFound(() => Open().Svc.CancelScheduledAsync(Company, Ana, sched, default));
        await NotFound(() => Open().Svc.EditScheduledAsync(Company, Ana, sched, new CollabScheduleInput { Body = "x" }, default));
    }

    private static async Task NotFound(Func<Task> act) => (await act.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(404);

    [Fact]
    public async Task Drafts_are_kept_per_person_and_channel_marked_and_cleared_when_emptied()
    {
        var (channel, _) = await PrivateChannelWithMessageAsync();
        await Open().Svc.SaveDraftAsync(Company, Ana, channel, "half a thought", default);
        await Open().Svc.SaveDraftAsync(Company, Ana, channel, "half a thought, finished", default);
        var drafts = await Open().Svc.DraftsAsync(Company, Ana, default);
        JsonSerializer.Serialize(drafts).Should().Contain("half a thought, finished");
        (await Open().Db.CollabDrafts.CountAsync(d => d.UserId == Ana)).Should().Be(1);
        await Open().Svc.SaveDraftAsync(Company, Ana, channel, "  ", default);
        (await Open().Db.CollabDrafts.CountAsync(d => d.UserId == Ana)).Should().Be(0);
        JsonSerializer.Serialize(await Open().Svc.DraftsAsync(Company, Ana, default)).Should().Contain("\"marks\":[]");
    }

    [Fact]
    public async Task Mark_unread_brings_the_unread_count_back_and_opening_the_channel_clears_it()
    {
        var (channel, message) = await PrivateChannelWithMessageAsync();
        await Open().Chat.ReadAsync(Company, Bea, channel, default);
        var res = await Open().Svc.MarkUnreadAsync(Company, Bea, message, default);
        Get<int>(res, "unread").Should().Be(1);
        var row = (await Open().Chat.ChannelsAsync(Company, Bea, default)).First(c => Get<Guid>(c, "id") == channel);
        Get<int>(row, "unread").Should().Be(1);
        await Open().Chat.ReadAsync(Company, Bea, channel, default);
        Get<int>((await Open().Chat.ChannelsAsync(Company, Bea, default)).First(c => Get<Guid>(c, "id") == channel), "unread").Should().Be(0);
    }
}
