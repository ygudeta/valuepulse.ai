using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// An agent joins and posts its status once, also when something fails part way: the status message and the
/// "joined" mark are saved together, so the next pass of the worker finds both or neither.
/// </summary>
public class CollabAgentJoinOnceTests
{
    private const long Company = 1, Owner = 2, RelayId = 11, RoleId = 5;
    private static readonly Guid Meeting = Guid.NewGuid();

    private sealed class Audit : AccessEventLog
    {
        private readonly List<string> _rows;
        public Audit(AppDbContext db, List<string> rows) : base(db, null!, null!, NullLogger<AccessEventLog>.Instance) => _rows = rows;

        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            _rows.Add(action);
            return Task.CompletedTask;
        }
    }

    /// <summary>A live-update channel that can be made to fail, which happens after the message has been saved.</summary>
    private sealed class Hub : IHubContext<CollabHub>, IHubClients, IClientProxy
    {
        public bool Fail;
        public IHubClients Clients => this;
        public IGroupManager Groups => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => this;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) =>
            Fail ? Task.FromException(new IOException("live updates are down")) : Task.CompletedTask;
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Client(string connectionId) => this;
        public IClientProxy Clients_(IReadOnlyList<string> connectionIds) => this;
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> connectionIds) => this;
        public IClientProxy Group(string groupName) => this;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Groups_(IReadOnlyList<string> groupNames) => this;
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groupNames) => this;
        public IClientProxy User(string userId) => this;
    }

    /// <summary>Makes the save that carries a chat message fail, as a lost database connection would.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        public bool Fail;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Fail && eventData.Context!.ChangeTracker.Entries<CollabMessageDb>().Any(e => e.State == EntityState.Added)
                ? throw new IOException("the database went away")
                : ValueTask.FromResult(result);
    }

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly List<string> _audit = new();
    private readonly Hub _hub = new();
    private readonly FailingSave _save = new();
    private readonly ServiceProvider _services;

    public CollabAgentJoinOnceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        _services = services.BuildServiceProvider();

        var db = Db();
        db.Roles.Add(new RoleDB { Id = RoleId, CompanyId = Company, Name = "Agent · Comms", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } });
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active" },
            new UserDB { Id = RelayId, CompanyId = Company, Name = "Relay (AI agent)", Email = "vpc_relay@service.valuepulse.invalid", Kind = "service", Status = "active", RoleId = RoleId });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "Standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddMinutes(30),
            Attendees = new() { new CollabAttendee { Email = "vpc_relay@service.valuepulse.invalid", Name = "Relay (AI agent)", Status = "accepted", Agent = true, AgentUserId = RelayId } },
        });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).AddInterceptors(_save).Options);

    /// <summary>What one pass of the worker (or one request) gets: its own context on the same database.</summary>
    private CollabAgentService Agents(AppDbContext db)
    {
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var chat = new CollabChatService(db, _hub, null!, index, _services);
        return new CollabAgentService(db, chat, new Audit(db, _audit), _services, NullLogger<CollabAgentService>.Instance);
    }

    private async Task ShouldHaveJoinedOnce()
    {
        var db = Db();
        (await db.CollabMessages.CountAsync(x => x.UserId == RelayId)).Should().Be(1);
        (await db.CollabMeetings.SingleAsync(x => x.Id == Meeting)).Attendees.Single().JoinedAt.Should().NotBeNull();
        _audit.Count(a => a == "meeting.agent.join").Should().Be(1);
        _audit.Count(a => a == "meeting.agent.status").Should().Be(1);
    }

    [Fact]
    public async Task A_failure_after_the_status_is_posted_does_not_post_it_again()
    {
        _hub.Fail = true;
        await Agents(Db()).Invoking(a => a.JoinDueAsync(Company, Meeting, default)).Should().ThrowAsync<IOException>();
        _hub.Fail = false;

        await Agents(Db()).JoinDueAsync(Company, Meeting, default);

        await ShouldHaveJoinedOnce();
    }

    [Fact]
    public async Task A_status_that_could_not_be_saved_leaves_no_trace_and_is_posted_on_the_next_pass()
    {
        var db = Db();
        var agents = Agents(db);
        _save.Fail = true;
        // the meeting chat is made first (it holds no message), so only the status save fails
        await agents.Invoking(a => a.JoinDueAsync(Company, Meeting, default)).Should().ThrowAsync<IOException>();

        var after = Db();
        (await after.CollabMessages.CountAsync()).Should().Be(0);
        (await after.CollabMeetings.SingleAsync(x => x.Id == Meeting)).Attendees.Single().JoinedAt.Should().BeNull();
        _audit.Should().NotContain("meeting.agent.join").And.NotContain("meeting.agent.status");
        // nothing half-done stays behind in the context, which the worker reuses for its next meeting
        db.ChangeTracker.HasChanges().Should().BeFalse();

        _save.Fail = false;
        await agents.JoinDueAsync(Company, Meeting, default);

        await ShouldHaveJoinedOnce();
    }
}
