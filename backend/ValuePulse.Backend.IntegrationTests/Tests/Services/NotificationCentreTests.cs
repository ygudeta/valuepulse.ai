using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The notification centre: who sees what, read state, preferences, duplicates, and the live push.</summary>
public class NotificationCentreTests
{
    private const long Co = 1, OtherCo = 2, Owner = 1, Bea = 13, Ana = 15, Agent = 100;

    private sealed class People : IApprovalPeople
    {
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null)
        {
            var all = new[]
            {
                new ApprovalPerson(Owner, "Owner", "person", true, false, true, Array.Empty<long>()),
                new ApprovalPerson(Bea, "Bea", "person", true, false, false, Array.Empty<long>()),
                new ApprovalPerson(Ana, "Ana", "person", true, false, false, Array.Empty<long>()),
                new ApprovalPerson(Agent, "Report agent", "service", true, true, false, Array.Empty<long>()),
            };
            return Task.FromResult(companyId == Co ? all.Where(x => only == null || only.Contains(x.Id)).ToDictionary(x => x.Id) : new());
        }
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Evidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) => Task.FromResult(true);
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) =>
            Task.FromResult(new EvidenceState(true, "/open/" + reference, "name"));
    }

    private sealed class Proxy(List<(string User, string Method, object?[] Args)> sent, string user) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) { sent.Add((user, method, args)); return Task.CompletedTask; }
    }

    private sealed class HubClients(List<(string User, string Method, object?[] Args)> sent) : IHubClients
    {
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Client(string connectionId) => throw new NotSupportedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
        public IClientProxy Group(string groupName) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
        public IClientProxy User(string userId) => new Proxy(sent, userId);
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class FakeHub : IHubContext<CollabHub>
    {
        public readonly List<(string User, string Method, object?[] Args)> Sent = new();
        public IHubClients Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();
        public FakeHub() { Clients = new HubClients(Sent); }
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeHub _hub = new();
    private readonly NotificationCentre _centre;
    private readonly Guid _public = Guid.NewGuid(), _private = Guid.NewGuid();

    public NotificationCentreTests()
    {
        foreach (var (id, name, kind) in new[] { (Owner, "Owner", "person"), (Bea, "Bea Business", "person"), (Ana, "Ana Analyst", "person"), (Agent, "Report agent", "service") })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Kind = kind, Email = $"user{id}@example.test", Status = "active" });
        _db.Users.Add(new UserDB { Id = 50, CompanyId = OtherCo, Name = "Other", Kind = "person", Email = "other@example.test", Status = "active" });
        _db.CollabChannels.Add(new CollabChannelDb { Id = _public, CompanyId = Co, Kind = "channel", Name = "general", Private = false });
        _db.CollabChannels.Add(new CollabChannelDb { Id = _private, CompanyId = Co, Kind = "channel", Name = "secret", Private = true });
        _db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = _private, UserId = Owner });
        _db.SaveChanges();
        var services = new ServiceCollection();
        services.AddSingleton(_db);
        services.AddSingleton(new ApprovalService(_db, new People(), new Notifier(), new Evidence(),
            new AccessEventLog(_db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance), new ConfigurationBuilder().Build()));
        _centre = new NotificationCentre(_db, services.BuildServiceProvider(), _hub);
    }

    private static NotifyEvent Event(string type, string kind, string id, long? actor = Ana, long[]? to = null, string key = "e1", long company = Co) =>
        new(company, type, kind, id, key, actor, "factory-test title", "detail", to ?? new[] { Owner });

    private Task<NotificationPage> List(long user = Owner, string? type = null, bool unread = false, int page = 1, int size = 20) =>
        _centre.ListAsync(Co, user, null, type, unread, page, size, default);

    /// <summary>One source of every kind, each visible to the owner; returns the event that points at it.</summary>
    private async Task<Dictionary<string, NotifyEvent>> SourcesAsync()
    {
        var approval = await _db.ApprovalRequests.AddAsync(new ApprovalRequestDb
        {
            CompanyId = Co, RequesterUserId = Agent, Title = "factory-test", Why = "w", Kind = "merge", Risk = "low", Action = "a", EvidenceJson = "[]",
            ExpiresAt = DateTime.UtcNow.AddHours(1), ApproverUserIds = new List<long> { Owner },
        });
        var message = await _db.CollabMessages.AddAsync(new CollabMessageDb { ChannelId = _public, UserId = Ana, Body = "hi" });
        var item = await _db.WorkItems.AddAsync(new WorkItemDb { CompanyId = Co, ProjectId = 1, Number = 1, Title = "factory-test item", AssigneeId = Owner });
        var run = await _db.AgentEvents.AddAsync(new AgentEventDb { CompanyId = Co, AgentId = Agent, Source = "message", RequesterId = Owner, Summary = "s", State = "done" });
        var product = await _db.Products.AddAsync(new ProductDB { OwnerId = Owner, CompanyId = Co, Name = "factory-test product", Kit = "asset", Status = "active" });
        await _db.SaveChangesAsync();
        var job = await _db.JobExecutions.AddAsync(new JobExecution { CompanyId = Co, ProductId = product.Entity.Id, HangfireJobId = "x", JobName = "j", Status = JobStatus.Failed });
        await _db.SaveChangesAsync();
        return new()
        {
            ["approval"] = Event("approval", "approval", approval.Entity.Id.ToString(), Agent),
            ["message"] = Event("mention", "message", message.Entity.Id.ToString()),
            ["work_item"] = Event("assigned", "work_item", item.Entity.Id.ToString()),
            ["agent_event"] = Event("agent_finished", "agent_event", run.Entity.Id.ToString(), Agent),
            ["job"] = Event("job_failed", "job", job.Entity.Id.ToString(), null),
        };
    }

    private async Task HideAsync(string kind, NotifyEvent e)
    {
        var id = long.Parse(e.SourceId);
        switch (kind)
        {
            case "approval": _db.ApprovalRequests.Remove(await _db.ApprovalRequests.FirstAsync(r => r.Id == id)); break;
            case "message": _db.CollabMessages.Remove(await _db.CollabMessages.FirstAsync(m => m.Id == id)); break;
            case "work_item": (await _db.WorkItems.FirstAsync(i => i.Id == id)).AssigneeId = Bea; break;   // given to someone else
            case "agent_event": _db.AgentEvents.Remove(await _db.AgentEvents.FirstAsync(x => x.Id == id)); break;
            case "job": _db.JobExecutions.Remove(await _db.JobExecutions.FirstAsync(j => j.Id == id)); break;
        }
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task EveryKindOfItem_IsListedCountedAndPushed_WhileItsSourceIsVisible()
    {
        var sources = await SourcesAsync();
        foreach (var e in sources.Values) await _centre.WriteAsync(e);
        var page = await List();
        Assert.Equal(5, page.Items.Count);
        Assert.Equal(5, page.Unread);
        Assert.Equal(5, await _centre.CountAsync(Co, Owner, null, default));
        Assert.Equal(5, _hub.Sent.Count(s => s.User == Owner.ToString() && s.Method == "notification"));
    }

    [Theory]
    [InlineData("approval")]
    [InlineData("message")]
    [InlineData("work_item")]
    [InlineData("agent_event")]
    [InlineData("job")]
    public async Task AnItem_WhoseSourceTheyCanNoLongerSee_IsNotListedCountedOrOpened(string kind)
    {
        var e = (await SourcesAsync())[kind];
        await _centre.WriteAsync(e);
        var id = (await _db.Notifications.SingleAsync()).Id;
        Assert.Single((await List()).Items);

        await HideAsync(kind, e);

        var page = await List();
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Unread);
        Assert.Equal(0, await _centre.CountAsync(Co, Owner, null, default));
        Assert.Equal(404, (await Assert.ThrowsAsync<NotificationException>(() => _centre.SetReadAsync(Co, Owner, null, id, true, default))).Status);
        Assert.Equal(0, await _centre.ReadAllAsync(Co, Owner, null, default));
        // read-all leaves what it could not see untouched
        Assert.Null((await _db.Notifications.SingleAsync()).ReadAt);
    }

    [Theory]
    [InlineData("approval")]
    [InlineData("message")]
    [InlineData("work_item")]
    [InlineData("agent_event")]
    [InlineData("job")]
    public async Task ALiveUpdate_IsNotSent_WhenTheSourceIsNotVisible(string kind)
    {
        var e = (await SourcesAsync())[kind];
        await HideAsync(kind, e);
        await _centre.WriteAsync(e);
        Assert.Empty(_hub.Sent);
        Assert.Empty((await List()).Items);
    }

    [Fact]
    public async Task APrivateChannelMessage_IsHiddenFromSomeoneWhoIsNotAMember()
    {
        var m = await _db.CollabMessages.AddAsync(new CollabMessageDb { ChannelId = _private, UserId = Owner, Body = "secret" });
        await _db.SaveChangesAsync();
        await _centre.WriteAsync(Event("mention", "message", m.Entity.Id.ToString(), Owner, new[] { Bea }));
        Assert.Empty((await List(Bea)).Items);
        Assert.Empty(_hub.Sent);
    }

    [Fact]
    public async Task OnePersonCannotListReadOrChangeAnotherPersonsItems()
    {
        var e = (await SourcesAsync())["message"];
        await _centre.WriteAsync(e);
        await _centre.WriteAsync(Event("mention", "message", e.SourceId, Ana, new[] { Bea }));
        var owners = await _db.Notifications.SingleAsync(n => n.UserId == Owner);

        Assert.Single((await List(Bea)).Items);
        Assert.DoesNotContain((await List(Bea)).Items, i => i.Id == owners.Id);
        Assert.Equal(404, (await Assert.ThrowsAsync<NotificationException>(() => _centre.SetReadAsync(Co, Bea, null, owners.Id, true, default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<NotificationException>(() => _centre.SetReadAsync(Co, Bea, null, owners.Id, false, default))).Status);

        await _centre.ReadAllAsync(Co, Bea, null, default);
        Assert.Null((await _db.Notifications.SingleAsync(n => n.UserId == Owner)).ReadAt);
        Assert.NotNull((await _db.Notifications.SingleAsync(n => n.UserId == Bea)).ReadAt);
    }

    [Fact]
    public async Task AnotherCompanysItems_AreNeverReturned()
    {
        var e = (await SourcesAsync())["message"];
        await _centre.WriteAsync(e);
        // the same person id asked for in another company sees nothing
        Assert.Empty((await _centre.ListAsync(OtherCo, Owner, null, null, false, 1, 20, default)).Items);
        Assert.Equal(0, await _centre.CountAsync(OtherCo, Owner, null, default));
        // and a person of another company is never a recipient
        await _centre.WriteAsync(Event("mention", "message", e.SourceId, Ana, new[] { 50L }));
        Assert.Empty(await _db.Notifications.Where(n => n.UserId == 50).ToListAsync());
    }

    [Fact]
    public async Task ReadUnreadAndReadAll_KeepOneCount()
    {
        var sources = await SourcesAsync();
        foreach (var e in sources.Values) await _centre.WriteAsync(e);
        var first = (await List()).Items[0];
        Assert.Equal(4, await _centre.SetReadAsync(Co, Owner, null, first.Id, true, default));
        Assert.Equal(4, (await List()).Unread);
        Assert.Equal(4, (await List(unread: true)).Items.Count);
        Assert.Equal(5, await _centre.SetReadAsync(Co, Owner, null, first.Id, false, default));
        Assert.Equal(0, await _centre.ReadAllAsync(Co, Owner, null, default));
        Assert.Equal(0, await _centre.CountAsync(Co, Owner, null, default));
        Assert.Empty((await List(unread: true)).Items);
    }

    [Fact]
    public async Task TheSameSourceEventTwice_GivesOneItem_AndOwnActionsGiveNone()
    {
        var e = (await SourcesAsync())["message"];
        await _centre.WriteAsync(e);
        await _centre.WriteAsync(e);
        Assert.Single(await _db.Notifications.ToListAsync());
        Assert.Single(_hub.Sent);
        // a new event on the same source is a new item
        await _centre.WriteAsync(e with { EventKey = "e2" });
        Assert.Equal(2, await _db.Notifications.CountAsync());
        // nobody is notified about their own action
        await _centre.WriteAsync(Event("mention", "message", e.SourceId, Owner, new[] { Owner }, "self"));
        Assert.Equal(2, await _db.Notifications.CountAsync());
    }

    [Fact]
    public async Task AnAgentsAction_IsAttributedToTheAgent()
    {
        var e = (await SourcesAsync())["agent_event"];
        await _centre.WriteAsync(e);
        var item = (await List()).Items.Single();
        Assert.Equal(Agent, item.ActorId);
        Assert.Equal("Report agent", item.Actor);
        Assert.True(item.ActorIsAgent);
        // an agent can never be the one notified
        await _centre.WriteAsync(Event("assigned", "work_item", e.SourceId, Ana, new[] { Agent }));
        Assert.Empty(await _db.Notifications.Where(n => n.UserId == Agent).ToListAsync());
    }

    [Fact]
    public async Task ATypeSwitchedOff_CreatesNothing_AndOthersStillDo_AndTheChoiceIsKept()
    {
        await _centre.SetPreferencesAsync(Co, Owner, new[] { ("mention", false) }, default);
        Assert.False((await _centre.PreferencesAsync(Co, Owner, default)).Single(p => p.Type == "mention").Enabled);
        var sources = await SourcesAsync();
        await _centre.WriteAsync(sources["message"]);
        await _centre.WriteAsync(sources["work_item"]);
        Assert.Equal("assigned", (await _db.Notifications.SingleAsync()).Type);
        await _centre.SetPreferencesAsync(Co, Owner, new[] { ("mention", true) }, default);
        Assert.All(await _centre.PreferencesAsync(Co, Owner, default), p => Assert.True(p.Enabled));
        Assert.Equal(400, (await Assert.ThrowsAsync<NotificationException>(() => _centre.SetPreferencesAsync(Co, Owner, new[] { ("bogus", false) }, default))).Status);
    }

    [Fact]
    public async Task PagesAreFilledFromVisibleItemsOnly_AndFiltersByType()
    {
        var message = await _db.CollabMessages.AddAsync(new CollabMessageDb { ChannelId = _public, UserId = Ana, Body = "hi" });
        await _db.SaveChangesAsync();
        for (var i = 0; i < 25; i++) await _centre.WriteAsync(Event("mention", "message", message.Entity.Id.ToString(), Ana, null, "k" + i));
        var sources = await SourcesAsync();
        await _centre.WriteAsync(sources["work_item"]);
        var first = await List(size: 20);
        Assert.Equal(20, first.Items.Count);
        Assert.True(first.HasMore);
        Assert.Equal("assigned", first.Items[0].Type);
        Assert.Equal(6, (await List(page: 2, size: 20)).Items.Count);
        Assert.Single((await List(type: "assigned")).Items);
        Assert.Equal(25, (await List(type: "mention", size: 50)).Items.Count);
    }

    [Fact]
    public async Task UnreadItemsAreKeptAtMost200_OldestDropped()
    {
        var message = await _db.CollabMessages.AddAsync(new CollabMessageDb { ChannelId = _public, UserId = Ana, Body = "hi" });
        await _db.SaveChangesAsync();
        for (var i = 0; i < NotificationCentre.UnreadCap + 3; i++) await _centre.WriteAsync(Event("mention", "message", message.Entity.Id.ToString(), Ana, null, "k" + i));
        var rows = await _db.Notifications.OrderBy(n => n.Id).ToListAsync();
        Assert.Equal(NotificationCentre.UnreadCap, rows.Count);
        Assert.Equal("k3", rows[0].EventKey);
    }

    [Fact]
    public async Task AFailedJobScan_NotifiesTheProductOwnerOnce()
    {
        var sources = await SourcesAsync();
        var services = new ServiceCollection();
        services.AddSingleton(_db);
        services.AddSingleton(_centre);
        services.AddScoped<NotificationCentre>(_ => _centre);
        services.AddLogging();
        var emit = new NotificationEmitter(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<NotificationEmitter>.Instance);
        var job = await _db.JobExecutions.SingleAsync();
        job.FinishedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        Assert.Equal(1, await FailedJobNotifier.ScanAsync(_db, emit, DateTime.UtcNow));
        await FailedJobNotifier.ScanAsync(_db, emit, DateTime.UtcNow);
        var item = (await List()).Items.Single();
        Assert.Equal("job_failed", item.Type);
        Assert.Equal($"/jobs/{job.Id}", item.Link);
    }

    [Fact]
    public async Task AnApprovalItem_OpensTheRequestPage_AndTheRequestStaysPending()
    {
        var e = (await SourcesAsync())["approval"];
        await _centre.WriteAsync(e);
        var item = (await List()).Items.Single();
        Assert.Equal($"/approvals/{e.SourceId}", item.Link);
        await _centre.SetReadAsync(Co, Owner, null, item.Id, true, default);
        Assert.Equal("pending", (await _db.ApprovalRequests.SingleAsync()).Status);
    }
}
