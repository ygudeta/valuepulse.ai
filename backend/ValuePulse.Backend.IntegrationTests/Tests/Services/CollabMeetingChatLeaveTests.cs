using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The organizer of a meeting cannot leave its chat (and so cannot lock themselves out); attendees and normal channels still can (S12182).</summary>
public class CollabMeetingChatLeaveTests
{
    private const long Company = 1, Organizer = 2, Attendee = 3;
    private static readonly Guid Meeting = Guid.NewGuid();

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabMeetingChatLeaveTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();
        var db = Open().Db;
        db.Users.AddRange(
            new UserDB { Id = Organizer, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Attendee, CompanyId = Company, Name = "Ana Analyst", Email = "ana@acme.test", Kind = "user", Status = "active" });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Organizer, Title = "factory-test standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(10), EndsAt = DateTime.UtcNow.AddMinutes(40),
            Attendees = new() { new CollabAttendee { Email = "ana@acme.test", Name = "Ana Analyst", Status = "accepted" } },
        });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        return (db, new CollabChatService(db, _services.GetRequiredService<IHubContext<CollabHub>>(), null!, index, _services));
    }

    private Task<bool> IsMemberAsync(Guid channel, long user) => Open().Db.CollabChannelMembers.AnyAsync(m => m.ChannelId == channel && m.UserId == user);

    [Fact]
    public async Task The_organizer_cannot_leave_their_meeting_chat_and_stays_a_member()
    {
        var (_, chat) = Open();
        var channel = await chat.MeetingThreadAsync(Company, Meeting, default);

        var ex = await Open().Chat.Invoking(c => c.LeaveAsync(Company, Organizer, channel, default)).Should().ThrowAsync<CollabException>();
        ex.Which.Status.Should().Be(400);
        ex.Which.Message.Should().Be("You can't leave the chat of a meeting you organize.");
        (await IsMemberAsync(channel, Organizer)).Should().BeTrue();
        // and can still open it
        await Open().Chat.Invoking(c => c.MeetingThreadAsync(Company, Meeting, default)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task An_attendee_can_leave_the_meeting_chat_and_the_organizer_keeps_it()
    {
        var (_, chat) = Open();
        var channel = await chat.MeetingThreadAsync(Company, Meeting, default);
        (await IsMemberAsync(channel, Attendee)).Should().BeTrue();

        await Open().Chat.LeaveAsync(Company, Attendee, channel, default);

        (await IsMemberAsync(channel, Attendee)).Should().BeFalse();
        (await IsMemberAsync(channel, Organizer)).Should().BeTrue();
    }

    [Fact]
    public async Task A_private_channel_can_still_be_left_by_a_member_and_by_its_creator()
    {
        var (_, chat) = Open();
        var created = await chat.CreateChannelAsync(Company, Organizer, new CollabChannelInput { Name = "factory-test-private", Private = true, Members = new() { Attendee } }, default);
        var channel = (Guid)created.GetType().GetProperty("id")!.GetValue(created)!;

        await Open().Chat.LeaveAsync(Company, Attendee, channel, default);
        await Open().Chat.LeaveAsync(Company, Organizer, channel, default);

        (await IsMemberAsync(channel, Attendee)).Should().BeFalse();
        (await IsMemberAsync(channel, Organizer)).Should().BeFalse();
    }

    [Fact]
    public async Task Leaving_a_direct_message_is_still_refused()
    {
        var (_, chat) = Open();
        var created = await chat.DirectAsync(Company, Organizer, new List<long> { Attendee }, default);
        var channel = (Guid)created.GetType().GetProperty("id")!.GetValue(created)!;

        var ex = await Open().Chat.Invoking(c => c.LeaveAsync(Company, Organizer, channel, default)).Should().ThrowAsync<CollabException>();
        ex.Which.Status.Should().Be(400);
        ex.Which.Message.Should().Be("You can't leave a direct message.");
    }
}
