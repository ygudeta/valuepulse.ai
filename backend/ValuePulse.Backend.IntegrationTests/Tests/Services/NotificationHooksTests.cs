using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The places that already handle these events hand them to the notification centre.</summary>
public class NotificationHooksTests
{
    private const long Company = 10, Pat = 1, Ada = 2, Cam = 5;

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IServiceProvider _sp;
    private AgentEventService Events => _sp.GetRequiredService<AgentEventService>();

    public NotificationHooksTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddSingleton(_db);
        services.AddSingleton<AccessEventLog>(new Audit(_db));
        services.AddSingleton<CollabChatIndexer>();
        services.AddSingleton<AgentEventService>();
        services.AddSingleton(sp => new CollabChatService(_db, sp.GetRequiredService<IHubContext<CollabHub>>(), null!, sp.GetRequiredService<CollabChatIndexer>(), sp));
        services.AddScoped<NotificationCentre>();
        services.AddSingleton<NotificationEmitter>();
        _db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind) =>
            _db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        User(Pat, "Pat", "person");
        User(Ada, "Ada (AI agent)", "service");
        User(Cam, "Cam", "person");
        _db.AgentProfiles.Add(new AgentProfileDb { UserId = Ada, CompanyId = Company, MentionOn = true, EmailOn = true, InviteOn = true, AssignOn = true, ScheduleOn = true, WebhookOn = true, RatePerHour = 100 });
        _db.SaveChanges();
        _sp = services.BuildServiceProvider();
    }

    private async Task<Guid> ChannelAsync(params long[] members)
    {
        var channel = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "factory-test", Private = false };
        _db.CollabChannels.Add(channel);
        foreach (var m in members) _db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = channel.Id, UserId = m });
        await _db.SaveChangesAsync();
        return channel.Id;
    }

    private async Task<AgentEventDb> RunningAsync()
    {
        var e = (await Events.EnqueueAsync(Company, Ada, new AgentTrigger("mention", Pat, "factory-test ask", "please")))!;
        await Events.ClaimAsync(Ada, e.Id, null, default);
        return e;
    }

    private Task<List<NotificationDb>> ItemsAsync(long user) => _db.Notifications.AsNoTracking().Where(n => n.UserId == user).OrderBy(n => n.Id).ToListAsync();

    [Fact]
    public async Task AChatMention_NotifiesTheMentionedPerson_NamingTheSender_AndNotTheSender()
    {
        var channel = await ChannelAsync(Pat, Cam);
        await _sp.GetRequiredService<CollabChatService>().PostAsync(Company, Cam, channel, new CollabPostInput { Body = $"hello @[Pat](user:{Pat}) and @[Cam](user:{Cam})" }, default);
        var item = Assert.Single(await ItemsAsync(Pat));
        Assert.Equal("mention", item.Type);
        Assert.Equal("Cam mentioned you", item.Title);
        Assert.Equal(Cam, item.ActorId);
        Assert.Empty(await ItemsAsync(Cam));
    }

    [Fact]
    public async Task MentioningAnAgent_NotifiesNoOne()
    {
        var channel = await ChannelAsync(Pat, Ada);
        await _sp.GetRequiredService<CollabChatService>().PostAsync(Company, Pat, channel, new CollabPostInput { Body = $"@[Ada](user:{Ada}) please" }, default);
        Assert.Empty(await _db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task AnAgentThatFinishes_TellsTheRequester_NamingTheAgent()
    {
        var e = await RunningAsync();
        await Events.DoneAsync(Ada, e.Id, default);
        var item = Assert.Single(await ItemsAsync(Pat));
        Assert.Equal("agent_finished", item.Type);
        Assert.Equal("Ada (AI agent) finished", item.Title);
        Assert.Equal(Ada, item.ActorId);
        Assert.Equal(e.Id.ToString(), item.SourceId);
    }

    [Fact]
    public async Task AnAgentThatFails_GivesOneShortLine_NeverTheRestOfTheError()
    {
        var e = await RunningAsync();
        await Events.FailAsync(Ada, e.Id, "Could not read the file\n   at Some.Stack.Trace() in /secret/path.cs:line 9", default);
        var item = Assert.Single(await ItemsAsync(Pat));
        Assert.Equal("agent_failed", item.Type);
        Assert.Equal("Could not read the file", item.Detail);
        Assert.DoesNotContain("Stack", item.Detail);
    }

    [Fact]
    public async Task AWorkItemAssignedToSomeone_NotifiesThem_AfterItIsSaved_AndNotTheAssigner()
    {
        var work = new WorkTrackerService(_db, _sp.GetRequiredService<AccessEventLog>(), null!, _sp.GetRequiredService<NotificationEmitter>());
        _db.WorkProjects.Add(new WorkProjectDb { CompanyId = Company, Name = "factory-test", Key = "FT", CreatedBy = Cam });
        await _db.SaveChangesAsync();
        var project = await _db.WorkProjects.SingleAsync();
        var actor = new WorkActor(Company, Cam, "Cam", "person", "person-credential", false, true, true, true, new System.Security.Claims.ClaimsPrincipal());
        await work.CreateAsync(actor, new ItemInput(ProjectId: project.Id, Title: "factory-test task", AssigneeId: Pat));
        var item = Assert.Single(await ItemsAsync(Pat));
        Assert.Equal("assigned", item.Type);
        Assert.Equal("Cam assigned you a work item", item.Title);
        Assert.Equal("work_item", item.SourceKind);
        Assert.Empty(await ItemsAsync(Cam));
    }
}
