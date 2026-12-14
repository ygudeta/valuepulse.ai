using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// AI agents in a meeting's chat, with the real chat service on an in-memory database: joining once however many
/// callers ask, and agent posts that can't mention (and so add) anyone.
/// </summary>
public class CollabAgentMeetingChatTests
{
    private const long Company = 1, Owner = 2, Uninvited = 3, RelayId = 11, RoleId = 5;
    private static readonly Guid Meeting = Guid.NewGuid();

    /// <summary>Keeps the audit rows: the real log writes them with SQL, which the in-memory database has no use for.</summary>
    private sealed class Audit : AccessEventLog
    {
        private readonly List<string> _rows;
        public Audit(AppDbContext db, List<string> rows) : base(db, null!, null!, NullLogger<AccessEventLog>.Instance) => _rows = rows;

        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            lock (_rows) _rows.Add(action);
            return Task.CompletedTask;
        }
    }

    private sealed record Scope(AppDbContext Db, CollabChatService Chat, CollabAgentService Agents);

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly List<string> _audit = new();
    private readonly ServiceProvider _services;

    public CollabAgentMeetingChatTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();

        var db = Open().Db;
        db.Roles.Add(new RoleDB { Id = RoleId, CompanyId = Company, Name = "Agent · Comms", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } });
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = Uninvited, CompanyId = Company, Name = "Uma Uninvited", Email = "uma@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = RelayId, CompanyId = Company, Name = "Relay (AI agent)", Email = "vpc_relay@service.valuepulse.invalid", Kind = "service", Status = "active", RoleId = RoleId });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "Standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddMinutes(30),
            Attendees = new() { new CollabAttendee { Email = "vpc_relay@service.valuepulse.invalid", Name = "Relay (AI agent)", Status = "accepted", Agent = true, AgentUserId = RelayId } },
        });
        db.SaveChanges();
    }

    /// <summary>What one request (or the background worker) gets: its own context on the same database.</summary>
    private Scope Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var chat = new CollabChatService(db, _services.GetRequiredService<IHubContext<CollabHub>>(), null!, index, _services);
        return new Scope(db, chat, new CollabAgentService(db, chat, new Audit(db, _audit), _services, NullLogger<CollabAgentService>.Instance));
    }

    [Fact]
    public async Task Callers_that_loaded_the_meeting_before_the_join_do_not_join_the_agent_again()
    {
        var first = Open();
        var second = Open();
        // as the join endpoint and the worker do: the meeting is already tracked when the join starts
        await first.Db.CollabMeetings.FirstAsync(m => m.Id == Meeting);
        await second.Db.CollabMeetings.FirstAsync(m => m.Id == Meeting);

        await first.Agents.JoinDueAsync(Company, Meeting, default);
        await second.Agents.JoinDueAsync(Company, Meeting, default);

        (await Open().Db.CollabMessages.CountAsync(x => x.UserId == RelayId)).Should().Be(1);
        _audit.Count(a => a == "meeting.agent.join").Should().Be(1);
        _audit.Count(a => a == "meeting.agent.status").Should().Be(1);
    }

    [Theory]
    [InlineData("Ask @[Uma Uninvited](user:3) about it")]
    [InlineData("@channel the build is done")]
    [InlineData("done @everyone and @here")]
    [InlineData("@@[Uma Uninvited](user:3) @@channel")]
    [InlineData("@[@[Uma Uninvited](user:3)](user:3)")]
    public async Task An_agent_post_in_a_meeting_chat_mentions_and_adds_nobody(string body)
    {
        var s = Open();
        var channel = await s.Chat.MeetingThreadAsync(Company, Meeting, default);

        await s.Chat.PostAsAgentAsync(Company, channel, RelayId, body, default);

        var db = Open().Db;
        var msg = await db.CollabMessages.SingleAsync(x => x.ChannelId == channel);
        msg.MentionIds.Should().BeNull();
        msg.MentionsAll.Should().BeFalse();
        msg.Body.Should().NotContain("@[").And.NotContain("@channel").And.NotContain("@everyone").And.NotContain("@here");
        (await db.CollabChannelMembers.AnyAsync(x => x.ChannelId == channel && x.UserId == Uninvited)).Should().BeFalse();
    }

    [Fact]
    public async Task An_agent_cannot_add_someone_through_the_ordinary_post_or_an_edit_either()
    {
        var s = Open();
        var channel = await s.Chat.MeetingThreadAsync(Company, Meeting, default);
        await s.Chat.PostAsAgentAsync(Company, channel, RelayId, "Relay here.", default); // the agent is now in the chat

        await s.Chat.PostAsync(Company, RelayId, channel, new CollabPostInput { Body = "hi @[Uma Uninvited](user:3)" }, default);
        var first = await s.Db.CollabMessages.OrderBy(x => x.Id).FirstAsync(x => x.ChannelId == channel);
        await s.Chat.EditAsync(Company, RelayId, first.Id, "@channel hi @[Uma Uninvited](user:3)", false, default);

        var db = Open().Db;
        (await db.CollabMessages.Where(x => x.ChannelId == channel).ToListAsync()).Should().OnlyContain(x => x.MentionIds == null && !x.MentionsAll);
        (await db.CollabChannelMembers.AnyAsync(x => x.ChannelId == channel && x.UserId == Uninvited)).Should().BeFalse();
    }

    [Fact]
    public async Task A_persons_mention_in_the_meeting_chat_still_works()
    {
        var s = Open();
        var channel = await s.Chat.MeetingThreadAsync(Company, Meeting, default);

        await s.Chat.PostAsync(Company, Owner, channel, new CollabPostInput { Body = "@[Uma Uninvited](user:3) join us" }, default);

        var db = Open().Db;
        (await db.CollabMessages.SingleAsync(x => x.ChannelId == channel)).MentionIds.Should().Be(",3,");
        (await db.CollabChannelMembers.AnyAsync(x => x.ChannelId == channel && x.UserId == Uninvited)).Should().BeTrue();
    }
}
