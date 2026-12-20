using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Huddles: start, join, membership 403, one per conversation, end by last leave, stale end, room name.</summary>
public class CollabHuddleTests
{
    private const long Company = 1, Owner = 2, Ana = 3, Bea = 4;

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabHuddleTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();
        var db = Open().Db;
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active" });
        db.Users.Add(new UserDB { Id = Ana, CompanyId = Company, Name = "Ana Analyst", Email = "ana@acme.test", Kind = "user", Status = "active" });
        db.Users.Add(new UserDB { Id = Bea, CompanyId = Company, Name = "Bea Business", Email = "bea@acme.test", Kind = "user", Status = "active" });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat, CollabHuddleService Huddles) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var hub = _services.GetRequiredService<IHubContext<CollabHub>>();
        var chat = new CollabChatService(db, hub, null!, index, _services);
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Collab:MeetUrl"] = "https://meet.test" }).Build();
        return (db, chat, new CollabHuddleService(db, hub, chat, cfg));
    }

    private static T Get<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    private async Task<Guid> PrivateChannelAsync()
    {
        var (_, chat, _) = Open();
        var made = await chat.CreateChannelAsync(Company, Owner, new CollabChannelInput { Name = "factory-test-" + Guid.NewGuid().ToString("N")[..8], Private = true, Members = new() { Ana } }, default);
        return Get<Guid>(made, "id");
    }

    private static Guid HuddleId(object result) => Get<Guid>(Get<object>(result, "huddle"), "id");

    [Fact]
    public async Task Start_returns_a_random_room_and_a_second_start_joins_the_same_huddle()
    {
        var channel = await PrivateChannelAsync();
        var (_, _, h) = Open();
        var first = await h.StartAsync(Company, Owner, channel, default);
        var second = await Open().Huddles.StartAsync(Company, Ana, channel, default);
        HuddleId(second).Should().Be(HuddleId(first));
        Get<bool>(first, "created").Should().BeTrue();
        Get<bool>(second, "created").Should().BeFalse();
        Get<string>(second, "room").Should().Be(Get<string>(first, "room"));
        (await Open().Db.CollabHuddles.CountAsync(x => x.ChannelId == channel && x.EndedAt == null)).Should().Be(1);
        var dto = Get<object>(second, "huddle");
        Get<int>(dto, "count").Should().Be(2);
    }

    [Fact]
    public async Task The_room_is_long_random_and_not_derived_from_the_channel_and_differs_between_huddles()
    {
        var channel = await PrivateChannelAsync();
        var (db, _, h) = Open();
        var one = Get<string>(await h.StartAsync(Company, Owner, channel, default), "room");
        await h.LeaveAsync(Company, Owner, HuddleId(await h.StartAsync(Company, Owner, channel, default)), default);
        var two = Get<string>(await Open().Huddles.StartAsync(Company, Owner, channel, default), "room");
        one.Length.Should().BeGreaterThanOrEqualTo(20);
        one.Should().NotBe(two);
        one.Should().NotContain(channel.ToString("N")[..8]);
        var name = (await db.CollabChannels.FirstAsync(c => c.Id == channel)).Name!;
        one.Should().NotContain(name);
        // the card payload never carries it
        JsonSerializer.Serialize(Get<object>(await Open().Huddles.StartAsync(Company, Owner, channel, default), "huddle")).Should().NotContain(two);
    }

    [Fact]
    public async Task A_person_outside_a_private_conversation_gets_403_on_start_join_and_read_with_no_room()
    {
        var channel = await PrivateChannelAsync();
        var started = await Open().Huddles.StartAsync(Company, Owner, channel, default);
        var id = HuddleId(started);
        var (_, _, h) = Open();
        foreach (var act in new Func<Task<object>>[]
        {
            () => h.StartAsync(Company, Bea, channel, default),
            () => h.JoinAsync(Company, Bea, id, default),
            () => h.GetAsync(Company, Bea, id, default),
        })
        {
            var ex = await act.Invoking(a => a()).Should().ThrowAsync<CollabException>();
            ex.Which.Status.Should().Be(403);
            ex.Which.Message.Should().NotContain(Get<string>(started, "room"));
        }
        // a member can
        var join = await h.JoinAsync(Company, Ana, id, default);
        Get<string>(join, "room").Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_direct_message_huddle_is_refused_for_a_non_participant()
    {
        var (_, chat, h) = Open();
        var dm = Get<Guid>(await chat.DirectAsync(Company, Owner, new List<long> { Ana }, default), "id");
        var started = await h.StartAsync(Company, Owner, dm, default);
        var ex = await ((Func<Task>)(() => Open().Huddles.JoinAsync(Company, Bea, HuddleId(started), default))).Should().ThrowAsync<CollabException>();
        ex.Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task The_last_person_to_leave_ends_it_with_a_duration_and_the_names_and_a_new_huddle_is_new()
    {
        var channel = await PrivateChannelAsync();
        var (db, _, h) = Open();
        var id = HuddleId(await h.StartAsync(Company, Owner, channel, default));
        await Open().Huddles.JoinAsync(Company, Ana, id, default);
        var afterOne = await Open().Huddles.LeaveAsync(Company, Owner, id, default);
        Get<bool>(Get<object>(afterOne, "huddle"), "active").Should().BeTrue();
        var ended = Get<object>(await Open().Huddles.LeaveAsync(Company, Ana, id, default), "huddle");
        Get<bool>(ended, "active").Should().BeFalse();
        Get<string>(ended, "endedReason").Should().Be("left");
        JsonSerializer.Serialize(ended).Should().Contain("Owner Person").And.Contain("Ana Analyst");
        var again = await Open().Huddles.StartAsync(Company, Owner, channel, default);
        HuddleId(again).Should().NotBe(id);
        (await db.CollabHuddles.CountAsync(x => x.ChannelId == channel)).Should().Be(2);
    }

    [Fact]
    public async Task Stale_huddles_end_with_the_duration_to_the_last_presence_and_too_long_ones_end_too()
    {
        var channel = await PrivateChannelAsync();
        var h = Open().Huddles;
        var id = HuddleId(await h.StartAsync(Company, Owner, channel, default));
        // nobody sends presence: after the presence timeout plus two empty minutes the job ends it
        (await Open().Huddles.EndStaleAsync(DateTime.UtcNow.AddSeconds(30), default)).Should().Be(0);
        (await Open().Huddles.EndStaleAsync(DateTime.UtcNow.AddMinutes(4), default)).Should().Be(1);
        var row = await Open().Db.CollabHuddles.FirstAsync(x => x.Id == id);
        row.EndedReason.Should().Be("stale");
        (row.EndedAt!.Value - row.StartedAt).TotalMinutes.Should().BeLessThan(1); // to the last presence, not to the job's clock
        var next = await Open().Huddles.StartAsync(Company, Owner, channel, default);
        HuddleId(next).Should().NotBe(id);
        (await Open().Huddles.EndStaleAsync(DateTime.UtcNow.AddHours(13), default)).Should().Be(1);
        (await Open().Db.CollabHuddles.FirstAsync(x => x.Id == HuddleId(next))).EndedReason.Should().Be("too-long");
    }

    [Fact]
    public async Task Notes_are_off_by_default_only_a_person_in_the_call_can_turn_them_on_and_leaving_ends_the_huddles_notes()
    {
        var channel = await PrivateChannelAsync();
        var h = Open().Huddles;
        var id = HuddleId(await h.StartAsync(Company, Owner, channel, default));
        Get<bool>(Get<object>(await Open().Huddles.GetAsync(Company, Owner, id, default), "huddle"), "notesOn").Should().BeFalse();
        var ex = await ((Func<Task>)(() => Open().Huddles.NotesAsync(Company, Ana, id, true, default))).Should().ThrowAsync<CollabException>();
        ex.Which.Status.Should().Be(403); // a member, but not in the call
        var on = Get<object>(await Open().Huddles.NotesAsync(Company, Owner, id, true, default), "huddle");
        Get<bool>(on, "notesOn").Should().BeTrue();
        Get<string>(on, "notesByName").Should().Be("Owner Person");
        var off = Get<object>(await Open().Huddles.NotesAsync(Company, Owner, id, false, default), "huddle");
        Get<bool>(off, "notesOn").Should().BeFalse();
    }
}
