using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using ValuePulse.Backend.API.Services.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Agent triggers: who is woken, the queue's rules, and what must not change for people. In-memory database.</summary>
public class AgentTriggerTests
{
    private const long Company = 10, Person = 1, Agent = 2, OtherAgent = 3, Integration = 4, Colleague = 5;

    private sealed class Db : AppDbContext
    {
        public Db(DbContextOptions<AppDbContext> options) : base(options) { }
        public bool FailAgentEvents { get; set; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            FailAgentEvents && ChangeTracker.Entries<AgentEventDb>().Any(e => e.State == EntityState.Added)
                ? throw new InvalidOperationException("queue down")
                : base.SaveChangesAsync(cancellationToken);
    }

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public List<string> Actions { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Actions.Add(action);
            Details.Add(detail);
            return Task.CompletedTask;
        }
        public List<string?> Details { get; } = new();
    }

    private sealed class World
    {
        public required Db Db { get; init; }
        public required Audit Audit { get; init; }
        public required IServiceProvider Services { get; init; }
        public AgentEventService Events => Services.GetRequiredService<AgentEventService>();
        public CollabChatService Chat => Services.GetRequiredService<CollabChatService>();
    }

    private static async Task<World> MakeAsync()
    {
        var db = new Db(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audit = new Audit(db);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddSingleton<AppDbContext>(db);
        services.AddSingleton<AccessEventLog>(audit);
        services.AddSingleton<CollabChatIndexer>();
        services.AddSingleton<AgentEventService>();
        services.AddSingleton(sp => new CollabChatService(db, sp.GetRequiredService<IHubContext<CollabHub>>(), null!, sp.GetRequiredService<CollabChatIndexer>(), sp));
        services.AddSingleton(_ => new WorkIqService(db, null!, null!, null!));
        services.AddSingleton(sp => new WorkIqComments(db, sp.GetRequiredService<WorkIqService>(),
            new WorkIqNotify(db, null!, new ConfigurationBuilder().Build(), NullLogger<WorkIqNotify>.Instance), sp));
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind, long company = Company) =>
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        User(Person, "Pat", "person");
        User(Agent, "Ada (AI agent)", "service");
        User(OtherAgent, "Bo (AI agent)", "service");
        User(Integration, "Plain integration", "service");
        User(Colleague, "Cam", "person");
        foreach (var id in new[] { Agent, OtherAgent })
            db.AgentProfiles.Add(new AgentProfileDb { UserId = id, CompanyId = Company, MentionOn = true, EmailOn = true, InviteOn = true, AssignOn = true, ScheduleOn = true, WebhookOn = true, RatePerHour = 100 });
        await db.SaveChangesAsync();
        return new World { Db = db, Audit = audit, Services = services.BuildServiceProvider() };
    }

    private static async Task<Guid> ChannelAsync(World w, string kind, params long[] members)
    {
        var channel = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = kind, Name = "factory-test", Private = false };
        w.Db.CollabChannels.Add(channel);
        foreach (var m in members) w.Db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = channel.Id, UserId = m });
        await w.Db.SaveChangesAsync();
        return channel.Id;
    }

    private static Task Say(World w, Guid channel, long who, string body) =>
        w.Chat.PostAsync(Company, who, channel, new CollabPostInput { Body = body }, default);

    private static string At(long id) => $"@[x](user:{id})";

    private static Task<AgentEventDb?> Ask(World w, long agent, long? requester = Person, string source = "mention", string? delivery = null) =>
        w.Events.EnqueueAsync(Company, agent, new AgentTrigger(source, requester, "factory-test ask", "please", DeliveryId: delivery));

    // ---- the six sources, and what does not wake

    [Theory]
    [InlineData("mention")]
    [InlineData("message")]
    [InlineData("email")]
    [InlineData("invite")]
    [InlineData("assignment")]
    [InlineData("schedule")]
    [InlineData("webhook")]
    public async Task Each_source_queues_one_event_and_nothing_when_it_is_off(string source)
    {
        var w = await MakeAsync();
        (await Ask(w, Agent, source: source))!.State.Should().Be("pending");
        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == OtherAgent);
        p.MentionOn = p.EmailOn = p.InviteOn = p.AssignOn = p.ScheduleOn = p.WebhookOn = false;
        await w.Db.SaveChangesAsync();
        (await Ask(w, OtherAgent, source: source)).Should().BeNull();
    }

    [Fact]
    public async Task Mail_to_the_agents_mailbox_wakes_it_and_mail_to_others_does_not()
    {
        var w = await MakeAsync();
        w.Db.CollabMailboxes.Add(new CollabMailboxDb { CompanyId = Company, UserId = Agent, Address = "ada@factory-test.local" });
        await w.Db.SaveChangesAsync();
        await w.Events.OnMailAsync(Company, Person, new[] { "someone@outside.example" }, "<m0>", "hi", "body");
        // a sender who is not someone in this company never wakes it
        await w.Events.OnMailAsync(Company, 999, new[] { "ada@factory-test.local" }, "<m9>", "hi", "body");
        w.Db.AgentEvents.Should().BeEmpty();
        await w.Events.OnMailAsync(Company, Person, new[] { "ADA@factory-test.local" }, "<m1>", "hi", "body");
        w.Db.AgentEvents.Single().Source.Should().Be("email");
    }

    [Fact]
    public async Task A_meeting_invite_is_queued_once()
    {
        var w = await MakeAsync();
        var m = new CollabMeetingDb { Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = Person, Title = "factory-test sync", StartsAt = DateTime.UtcNow, EndsAt = DateTime.UtcNow.AddHours(1) };
        m.Attendees = new() { new() { Email = $"u{Agent}@factory-test.local" } };
        w.Db.CollabMeetings.Add(m);
        await w.Db.SaveChangesAsync();
        await w.Events.OnMeetingAsync(m);
        m.Title = "factory-test sync, moved";
        await w.Events.OnMeetingAsync(m);
        w.Db.AgentEvents.Single().Summary.Should().Be("factory-test sync, moved");
    }

    [Fact]
    public async Task A_mention_wakes_a_member_agent_but_never_adds_one_and_channel_wakes_nobody()
    {
        var w = await MakeAsync();
        var channel = await ChannelAsync(w, "channel", Person, Agent);
        await Say(w, channel, Person, "@channel @here standup");
        w.Db.AgentEvents.Should().BeEmpty();
        await Say(w, channel, Person, $"{At(Agent)} {At(OtherAgent)} {At(Colleague)} look");
        w.Db.AgentEvents.Single().AgentId.Should().Be(Agent);
        var members = w.Db.CollabChannelMembers.Where(m => m.ChannelId == channel).Select(m => m.UserId).ToList();
        members.Should().Contain(Colleague, "people mentioned still join").And.NotContain(OtherAgent);
    }

    [Fact]
    public async Task An_agents_mention_never_adds_anyone_to_a_conversation()
    {
        var w = await MakeAsync();
        var dm = await ChannelAsync(w, "dm", Person, Agent);
        await Say(w, dm, Agent, $"{At(Colleague)} read this");
        w.Db.CollabChannelMembers.Where(m => m.ChannelId == dm).Select(m => m.UserId).Should().BeEquivalentTo(new[] { Person, Agent });
    }

    [Fact]
    public async Task A_failing_queue_does_not_fail_the_post()
    {
        var w = await MakeAsync();
        var channel = await ChannelAsync(w, "channel", Person, Agent);
        w.Db.FailAgentEvents = true;
        await Say(w, channel, Person, $"{At(Agent)} hello");
        w.Db.CollabMessages.Should().ContainSingle();
        w.Db.ChangeTracker.Entries<AgentEventDb>().Should().BeEmpty();
    }

    [Fact]
    public async Task People_lists_offer_agents_but_no_other_integration()
    {
        var w = await MakeAsync();
        var documents = await new WorkIqService(w.Db, null!, null!, null!).PeopleAsync(Company, Person, null, default);
        documents.Select(p => p.Id).Should().BeEquivalentTo(new[] { Agent, OtherAgent, Colleague });
        var chat = await w.Chat.PeopleAsync(Company, default);
        chat.Select(p => (long)p.GetType().GetProperty("id")!.GetValue(p)!).Should().BeEquivalentTo(new[] { Person, Agent, OtherAgent, Colleague });
    }

    // ---- deleted and old sources

    [Fact]
    public async Task Deleting_the_message_removes_the_copy_and_dismisses_the_request()
    {
        var w = await MakeAsync();
        var dm = await ChannelAsync(w, "dm", Person, Agent);
        await Say(w, dm, Person, "factory-test secret text");
        var message = w.Db.CollabMessages.Single().Id;
        await w.Chat.EditAsync(Company, Person, message, null, true, default);
        var e = w.Db.AgentEvents.Single();
        (e.State, e.Payload, e.Summary).Should().Be(("dismissed", (string?)null, AgentEventService.SourceRemoved));
    }

    [Fact]
    public async Task A_source_that_vanished_is_not_handed_out()
    {
        var w = await MakeAsync();
        var dm = await ChannelAsync(w, "dm", Person, Agent);
        await Say(w, dm, Person, "factory-test");
        w.Db.CollabMessages.Single().Deleted = true;
        await w.Db.SaveChangesAsync();
        (await w.Events.ReadyAsync(Agent, default)).Should().BeEmpty();
        w.Db.AgentEvents.Single().State.Should().Be("dismissed");
    }

    [Fact]
    public async Task After_30_days_no_copy_of_the_text_is_left()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        e.CreatedAt = DateTime.UtcNow.AddDays(-31);
        e.State = "failed";
        e.Reply = "what the agent wrote";
        e.Error = "quoting the request";
        await w.Db.SaveChangesAsync();
        await w.Events.TickAsync(default);
        (e.Payload, e.Summary, e.Reply, e.Error).Should().Be(((string?)null, AgentEventService.Purged, AgentEventService.Purged, AgentEventService.Purged));
    }

    [Fact]
    public async Task A_redacted_event_is_purged_once_and_does_not_count_as_recent_work()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        var longAgo = DateTime.UtcNow.AddDays(-31);
        (e.CreatedAt, e.UpdatedAt, e.ClaimedAt) = (longAgo, longAgo, longAgo);
        (e.State, e.Step, e.Reply) = ("done", 4, "what the agent wrote");
        await w.Db.SaveChangesAsync();
        await w.Events.TickAsync(default);
        var version = e.Version;
        await w.Events.TickAsync(default);
        (e.Version, e.UpdatedAt).Should().Be((version, longAgo));
        // the purge is not the agent working on it: what the agent asks next starts from step 1, not a stopped loop
        (await Ask(w, OtherAgent, Agent))!.Step.Should().Be(1);
    }

    // ---- assignment and schedule, where they create events

    [Fact]
    public async Task A_comment_assigned_to_an_agent_wakes_it_only_if_it_can_open_the_file()
    {
        var w = await MakeAsync();
        var file = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = Company, OwnerUserId = Person, Name = "factory-test.docx", Kind = "document" };
        w.Db.WorkIqFiles.Add(file);
        w.Db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = Company, FileId = file.Id, UserId = Agent, Role = "commenter", CreatedBy = Person });
        await w.Db.SaveChangesAsync();
        var files = new WorkIqService(w.Db, null!, null!, null!);
        var notify = new WorkIqNotify(w.Db, null!, new ConfigurationBuilder().Build(), NullLogger<WorkIqNotify>.Instance);
        var comments = new WorkIqComments(w.Db, files, notify, w.Services);

        await comments.CreateAsync(Company, Person, file.Id, new WorkIqComments.CreateInput { Text = "factory-test check this", AssigneeId = OtherAgent }, default);
        w.Db.AgentEvents.Should().BeEmpty("that agent cannot open the file");
        var made = await comments.CreateAsync(Company, Person, file.Id, new WorkIqComments.CreateInput { Text = "factory-test check this", AssigneeId = Agent }, default);

        var e = w.Db.AgentEvents.Single();
        (e.AgentId, e.Source, e.RequesterId, e.RefKind, e.RefId).Should().Be((Agent, "assignment", (long?)Person, "comment", made.Thread.Id.ToString()));
    }

    [Fact]
    public async Task A_due_schedule_queues_one_run_and_moves_on()
    {
        var w = await MakeAsync();
        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent);
        (p.Cron, p.TimeZone, p.NextRunAt) = ("0 9 * * *", "UTC", DateTime.UtcNow.AddMinutes(-1));
        var off = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == OtherAgent);
        (off.ScheduleOn, off.Cron, off.NextRunAt) = (false, "0 9 * * *", DateTime.UtcNow.AddMinutes(-1));
        await w.Db.SaveChangesAsync();

        await w.Events.TickAsync(default);
        await w.Events.TickAsync(default);

        var e = w.Db.AgentEvents.Single();
        (e.AgentId, e.Source, e.RequesterName).Should().Be((Agent, "schedule", "Schedule"));
        p.NextRunAt.Should().BeAfter(DateTime.UtcNow);
    }

    // ---- access that changes after the request

    /// <summary>A file of Colleague's, shared with Person and the agent; Person has assigned the agent a comment.</summary>
    private static async Task<(AgentEventDb Event, Guid File)> AssignedAsync(World w)
    {
        var file = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = Company, OwnerUserId = Colleague, Name = "factory-test.docx", Kind = "document" };
        w.Db.WorkIqFiles.Add(file);
        foreach (var user in new[] { Person, Agent })
            w.Db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = Company, FileId = file.Id, UserId = user, Role = "commenter", CreatedBy = Colleague });
        await w.Db.SaveChangesAsync();
        await w.Services.GetRequiredService<WorkIqComments>().CreateAsync(Company, Person, file.Id,
            new WorkIqComments.CreateInput { Text = "factory-test check this", AssigneeId = Agent }, default);
        return (w.Db.AgentEvents.Single(), file.Id);
    }

    private static async Task<AgentEventDb> InvitedAsync(World w)
    {
        var m = new CollabMeetingDb { Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = Person, Title = "factory-test sync", StartsAt = DateTime.UtcNow, EndsAt = DateTime.UtcNow.AddHours(1) };
        m.Attendees = new() { new() { Email = $"u{Agent}@factory-test.local" } };
        w.Db.CollabMeetings.Add(m);
        await w.Db.SaveChangesAsync();
        await w.Events.OnMeetingAsync(m);
        return w.Db.AgentEvents.Single();
    }

    private static async Task<AgentEventDb> MentionedInPrivateAsync(World w)
    {
        var channel = await ChannelAsync(w, "dm", Person, Agent);
        await Say(w, channel, Person, "factory-test private words");
        return w.Db.AgentEvents.Single();
    }

    private static async Task LeaveChatAsync(World w, long user)
    {
        w.Db.CollabChannelMembers.RemoveRange(w.Db.CollabChannelMembers.Where(m => m.UserId == user));
        await w.Db.SaveChangesAsync();
    }

    private static async Task UnshareAsync(World w, long user)
    {
        w.Db.WorkIqShares.RemoveRange(w.Db.WorkIqShares.Where(s => s.UserId == user));
        await w.Db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("chat", false)]
    [InlineData("chat", true)]
    [InlineData("comment", false)]
    [InlineData("comment", true)]
    [InlineData("meeting", false)]
    [InlineData("meeting", true)]
    public async Task A_waiting_event_is_not_handed_out_once_the_agent_loses_access(string kind, bool byClaim)
    {
        var w = await MakeAsync();
        var e = kind switch { "chat" => await MentionedInPrivateAsync(w), "comment" => (await AssignedAsync(w)).Event, _ => await InvitedAsync(w) };
        (await w.Events.ReadyAsync(Agent, default)).Should().ContainSingle("the agent can see it at first");

        if (kind == "chat") await LeaveChatAsync(w, Agent);
        else if (kind == "comment") await UnshareAsync(w, Agent);
        else
        {
            w.Db.CollabMeetings.Single().Attendees = new();
            await w.Db.SaveChangesAsync();
        }

        if (byClaim) await RefusedAsync(() => w.Events.ClaimAsync(Agent, e.Id, null, default), 409);
        else (await w.Events.ReadyAsync(Agent, default)).Should().BeEmpty();
        (e.State, e.Payload, e.Summary).Should().Be(("dismissed", (string?)null, AgentEventService.AccessLost));
        w.Audit.Actions.Should().Contain("agent.dismissed");
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("comment")]
    public async Task A_reply_is_refused_when_the_requester_can_no_longer_see_the_place(string kind)
    {
        var w = await MakeAsync();
        var e = kind == "chat" ? await MentionedInPrivateAsync(w) : (await AssignedAsync(w)).Event;
        await w.Events.ClaimAsync(Agent, e.Id, null, default);
        if (kind == "chat") await LeaveChatAsync(w, Person);
        else await UnshareAsync(w, Person);
        var before = (w.Db.CollabMessages.Count(), w.Db.WorkIqComments.Count());

        await RefusedAsync(() => w.Events.ReplyAsync(Agent, e.Id, "factory-test answer", null, default), 403);

        e.State.Should().Be("failed");
        e.Error.Should().StartWith("Reply refused");
        e.Reply.Should().BeNull();
        (w.Db.CollabMessages.Count(), w.Db.WorkIqComments.Count()).Should().Be(before, "nothing is posted");
    }

    // ---- pause

    [Fact]
    public async Task A_paused_agent_is_handed_nothing_and_cannot_claim_until_resumed()
    {
        var w = await MakeAsync();
        var channel = await ChannelAsync(w, "channel", Person, Agent);
        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent);
        p.Paused = true;
        await w.Db.SaveChangesAsync();
        await Say(w, channel, Person, $"{At(Agent)} factory-test");
        var e = w.Db.AgentEvents.Single(); // kept, not dropped

        (await w.Events.ReadyAsync(Agent, default)).Should().BeEmpty();
        var claim = () => w.Events.ClaimAsync(Agent, e.Id, null, default);
        (await claim.Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(409);
        AgentEventService.Receipt(e, true).Should().Be("Paused by an admin");

        p.Paused = false;
        await w.Db.SaveChangesAsync();
        (await w.Events.ReadyAsync(Agent, default)).Should().ContainSingle();
        (await claim()).State.Should().Be("in_progress");
    }

    // ---- who may use the agent page and the agent's queue

    private sealed record Caller(long UserId, long CompanyId) : ICurrentUserContext
    {
        public long RoleId => 1;
    }

    private static ControllerContext SignedIn(params Claim[] claims) => new()
    {
        HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) },
    };

    private static readonly Claim Manages = new("scope", "roles:roleUpdate"), IsService = new("principal_type", "service");

    private static AgentAdminController Page(World w, long user, long company = Company, params Claim[] claims) =>
        new(w.Db, new Caller(user, company), w.Events, new EphemeralDataProtectionProvider(), w.Services) { ControllerContext = SignedIn(claims) };

    /// <summary>The agent has a person as owner (Colleague); Person is neither owner nor manager unless claims say so.</summary>
    private static async Task<World> WithOwnerAsync()
    {
        var w = await MakeAsync();
        w.Db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Company, ClientId = "factory-test", OwnerUserId = Colleague });
        await w.Db.SaveChangesAsync();
        return w;
    }

    private static async Task RefusedAsync(Func<Task> act, int status) =>
        (await act.Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(status);

    [Fact]
    public async Task Only_a_manager_or_the_owner_may_open_the_agent_page_or_change_it()
    {
        var w = await WithOwnerAsync();
        var e = (await Ask(w, Agent))!;
        var off = new AgentAdminController.SettingsPayload(null, false, null, null, null, null, null, null, null, null);

        foreach (var outsider in new[] { Page(w, Person), Page(w, OtherAgent, Company, Manages, IsService) })
        {
            await RefusedAsync(() => outsider.Get(Agent, default), 403);
            await RefusedAsync(() => outsider.Event(Agent, e.Id, default), 403);
            await RefusedAsync(() => outsider.Put(Agent, off, default), 403);
            await RefusedAsync(() => outsider.Pause(Agent, default), 403);
            await RefusedAsync(() => outsider.Resume(Agent, new(null), default), 403);
            await RefusedAsync(() => outsider.Change(Agent, e.Id, "dismiss", default), 403);
            await RefusedAsync(() => outsider.Secret(Agent, default), 403);
            await RefusedAsync(() => outsider.Run(Agent, default), 403);
        }
        // a manager of another company is told there is no such agent
        await RefusedAsync(() => Page(w, 999, 99, Manages).Pause(Agent, default), 404);
        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent);
        (p.Paused, p.MentionOn, e.State).Should().Be((false, true, "pending"));

        (await Page(w, Colleague).Get(Agent, default)).Should().BeOfType<OkObjectResult>();
        (await Page(w, Person, Company, Manages).Put(Agent, off, default)).Should().BeOfType<OkObjectResult>();
        (await Page(w, Person, Company, Manages).Pause(Agent, default)).Should().BeOfType<OkObjectResult>();
        (p.Paused, p.MentionOn).Should().Be((true, false));
        w.Audit.Actions.Should().Contain("agent.trigger_changed").And.Contain("agent.paused");
    }

    [Fact]
    public async Task A_requests_trail_shows_what_the_agents_own_token_did()
    {
        var w = await WithOwnerAsync();
        var log = new AccessEventLog(w.Db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var events = new AgentEventService(w.Db, log, w.Services);
        var request = new ServiceCollection().AddLogging().AddSingleton<AppDbContext>(w.Db).AddSingleton(log).BuildServiceProvider();
        var token = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            IsService, new Claim(ClaimTypes.NameIdentifier, Agent.ToString()), new Claim("company_id", Company.ToString()),
        }, "test"));
        // each call goes through the recorder every agent request goes through
        async Task AsAgent(Func<AgentEventsController, Task<IActionResult>> call)
        {
            var http = new DefaultHttpContext { User = token, RequestServices = request };
            http.Request.Method = "POST";
            var api = new AgentEventsController(events, new Caller(Agent, Company)) { ControllerContext = new ControllerContext { HttpContext = http } };
            await AgentAudit.InvokeAsync(http, async _ => (await call(api)).Should().BeOfType<OkObjectResult>());
        }
        Task<AgentEventDb?> Queue() => events.EnqueueAsync(Company, Agent, new AgentTrigger("mention", Person, "factory-test ask", "please"));
        async Task<List<(string Action, string Detail)>> Trail(long id)
        {
            var page = new AgentAdminController(w.Db, new Caller(Person, Company), events, new EphemeralDataProtectionProvider(), w.Services) { ControllerContext = SignedIn(Manages) };
            var shown = System.Text.Json.JsonSerializer.SerializeToElement(((OkObjectResult)await page.Event(Agent, id, default)).Value);
            return shown.GetProperty("trail").EnumerateArray()
                .Select(t => (t.GetProperty("action").GetString()!, t.GetProperty("detail").GetString()!)).ToList();
        }

        var answered = (await Queue())!.Id;
        await AsAgent(api => api.Ack(answered, null, default));
        await AsAgent(api => api.Reply(answered, new("factory-test private answer", null), default));
        var failed = (await Queue())!.Id;
        await AsAgent(api => api.Ack(failed, null, default));
        await AsAgent(api => api.Fail(failed, new("factory-test private reason"), default));

        var first = await Trail(answered);
        first.Select(t => t.Action).Should().Contain(new[] { "agent.received", "agent.claimed", "agent.replied", "agent.done" });
        var second = await Trail(failed);
        second.Select(t => t.Action).Should().Contain(new[] { "agent.received", "agent.claimed", "agent.failed" });
        // the reference only: what was asked, answered or given as a reason never reaches the audit log
        first.Concat(second).Where(t => t.Action is "agent.claimed" or "agent.replied" or "agent.done" or "agent.failed")
            .Should().OnlyContain(t => t.Detail == $"event {answered}" || t.Detail == $"event {failed}");
        w.Db.AccessEvents.AsEnumerable().Should().NotContain(a => a.Detail != null && a.Detail.Contains("private"));
    }

    [Theory]
    [InlineData("agent.claimed", "event 12", "event 12")]
    [InlineData("agent.failed", "event 12: Loop stopped at step 5", "event 12")]
    [InlineData("agent.received", "event 12: mention from Bo (AI agent)", "event 12")]
    [InlineData("agent.claimed", "event 12 and the text of a message", null)]
    [InlineData("collab.message", "event 12", null)]
    public void An_agents_audit_detail_keeps_the_request_reference_and_no_free_text(string action, string detail, string? kept) =>
        AgentActionScope.SafeDetail(action, "agent", detail).Should().Be(kept);

    [Fact]
    public async Task Resume_dismisses_only_the_chosen_waiting_events_and_retry_and_dismiss_follow_the_state()
    {
        var w = await WithOwnerAsync();
        var page = Page(w, Person, Company, Manages);
        var chosen = (await Ask(w, Agent))!;
        var kept = (await Ask(w, Agent))!;
        var running = (await Ask(w, Agent))!;
        var others = (await Ask(w, OtherAgent))!;
        await w.Events.ClaimAsync(Agent, running.Id, null, default);
        await page.Pause(Agent, default);

        await page.Resume(Agent, new(new() { chosen.Id, running.Id, others.Id }), default);

        (chosen.State, kept.State, running.State, others.State).Should().Be(("dismissed", "pending", "in_progress", "pending"));
        (await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent)).Paused.Should().BeFalse();

        await RefusedAsync(() => page.Change(Agent, kept.Id, "retry", default), 409);
        await RefusedAsync(() => page.Change(Agent, running.Id, "dismiss", default), 409);
        await RefusedAsync(() => page.Change(Agent, others.Id, "dismiss", default), 404);

        await w.Events.FailAsync(Agent, running.Id, "factory-test failure", default);
        await page.Change(Agent, running.Id, "retry", default);
        (running.State, running.Error, running.Expiries).Should().Be(("pending", (string?)null, 0));
        await page.Change(Agent, running.Id, "dismiss", default);
        running.State.Should().Be("dismissed");

        (kept.State, kept.Error) = ("failed", "Loop stopped");
        await w.Db.SaveChangesAsync();
        await RefusedAsync(() => page.Change(Agent, kept.Id, "retry", default), 409);
        w.Audit.Actions.Should().Contain("agent.resumed").And.Contain("agent.retried").And.Contain("agent.dismissed");
    }

    [Fact]
    public async Task A_persons_token_is_refused_on_the_agents_queue()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        var person = new AgentEventsController(w.Events, new Caller(Agent, Company)) { ControllerContext = SignedIn(Manages) };
        await RefusedAsync(() => person.Poll(), 403);
        await RefusedAsync(() => person.Ack(e.Id, null, default), 403);
        await RefusedAsync(() => person.Reply(e.Id, new("factory-test", null), default), 403);
        await RefusedAsync(() => person.Done(e.Id, default), 403);
        await RefusedAsync(() => person.Fail(e.Id, new("no"), default), 403);
        e.State.Should().Be("pending");

        var agent = new AgentEventsController(w.Events, new Caller(Agent, Company)) { ControllerContext = SignedIn(IsService) };
        (await agent.Ack(e.Id, null, default)).Should().BeOfType<OkObjectResult>();
        e.State.Should().Be("in_progress");
    }

    // ---- queue rules

    [Fact]
    public async Task A_lease_that_runs_out_twice_returns_to_pending_and_the_third_fails()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        foreach (var expected in new[] { "pending", "pending", "failed" })
        {
            await w.Events.ClaimAsync(Agent, e.Id, 10, default);
            e.LeaseUntil = DateTime.UtcNow.AddSeconds(-1);
            await w.Db.SaveChangesAsync();
            await w.Events.ExpireAsync(Agent, default);
            e.State.Should().Be(expected);
        }
    }

    [Fact]
    public async Task Over_the_rate_limit_events_wait()
    {
        var w = await MakeAsync();
        (await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent)).RatePerHour = 1;
        var first = (await Ask(w, Agent))!;
        var second = (await Ask(w, Agent))!;
        (await w.Events.ReadyAsync(Agent, default)).Should().ContainSingle();
        await w.Events.ClaimAsync(Agent, first.Id, null, default);
        var act = () => w.Events.ClaimAsync(Agent, second.Id, null, default);
        (await act.Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(429);
        second.State.Should().Be("pending");
    }

    [Fact]
    public async Task Agents_asking_each_other_stop_at_step_5()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        var (from, to) = (Agent, OtherAgent);
        for (var step = 1; step <= 5; step++)
        {
            await w.Events.ClaimAsync(from, e.Id, null, default);
            e = (await Ask(w, to, from))!;
            e.Step.Should().Be(step);
            (from, to) = (to, from);
        }
        (e.State, e.Error).Should().Be(("failed", "Loop stopped"));
        (await w.Events.ReadyAsync(e.AgentId, default)).Should().NotContain(x => x.Id == e.Id);
    }

    [Fact]
    public async Task What_a_reply_causes_follows_the_event_replied_to_not_the_latest_claim()
    {
        var w = await MakeAsync();
        var channel = await ChannelAsync(w, "channel", Person, Agent, OtherAgent);
        await Say(w, channel, Person, $"{At(Agent)} first");
        var first = w.Db.AgentEvents.Single();
        await w.Events.ClaimAsync(Agent, first.Id, null, default);
        var later = (await Ask(w, Agent))!;
        await w.Events.ClaimAsync(Agent, later.Id, null, default);
        await w.Events.ReplyAsync(Agent, first.Id, $"{At(OtherAgent)} over to you", null, default);
        var caused = w.Db.AgentEvents.Single(x => x.AgentId == OtherAgent);
        (caused.ParentEventId, caused.ChainId, caused.Step).Should().Be(((long?)first.Id, first.ChainId, 1));
    }

    // ---- tenant and agent isolation

    [Fact]
    public async Task Another_company_or_agent_cannot_queue_read_or_claim()
    {
        var w = await MakeAsync();
        (await w.Events.EnqueueAsync(99, Agent, new AgentTrigger("mention", Person, "x"))).Should().BeNull();
        var e = (await Ask(w, Agent))!;
        var act = () => w.Events.ClaimAsync(OtherAgent, e.Id, null, default);
        (await act.Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(404);
    }

    [Fact]
    public async Task Receipts_are_only_given_inside_the_company_and_to_people_who_see_the_item()
    {
        var w = await MakeAsync();
        var dm = await ChannelAsync(w, "dm", Person, Agent);
        await Say(w, dm, Person, "factory-test");
        var message = w.Db.CollabMessages.Single().Id.ToString();
        await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("email", Person, "factory-test", RefKind: "mail", RefId: "<m1>"));

        (await w.Events.ReceiptsAsync(Company, Person, "chat", new() { message }, default)).Should().ContainKey(message);
        (await w.Events.ReceiptsAsync(99, Person, "chat", new() { message }, default)).Should().BeEmpty();
        (await w.Events.ReceiptsAsync(Company, Colleague, "chat", new() { message }, default)).Should().BeEmpty();
        // mail is matched on the requester alone, so only the company filter keeps it inside the company
        (await w.Events.ReceiptsAsync(Company, Person, "mail", new() { "<m1>" }, default)).Should().ContainKey("<m1>");
        (await w.Events.ReceiptsAsync(99, Person, "mail", new() { "<m1>" }, default)).Should().BeEmpty();
    }

    // ---- switched off, owners and other agents

    [Fact]
    public async Task A_switched_off_agent_cannot_claim_answer_or_close_its_events()
    {
        var w = await MakeAsync();
        var claimed = (await Ask(w, Agent))!;
        var waiting = (await Ask(w, Agent))!;
        await w.Events.ClaimAsync(Agent, claimed.Id, null, default);
        (await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent)).Enabled = false;
        await w.Db.SaveChangesAsync();

        await RefusedAsync(() => w.Events.ClaimAsync(Agent, waiting.Id, null, default), 403);
        await RefusedAsync(() => w.Events.ReplyAsync(Agent, claimed.Id, "factory-test", null, default), 403);
        await RefusedAsync(() => w.Events.DoneAsync(Agent, claimed.Id, default), 403);
        await RefusedAsync(() => w.Events.FailAsync(Agent, claimed.Id, "no", default), 403);
        (claimed.State, waiting.State).Should().Be(("in_progress", "pending"));
    }

    [Fact]
    public async Task The_owner_may_look_but_not_undo_an_admins_pause_or_change_anything()
    {
        var w = await WithOwnerAsync();
        var e = (await Ask(w, Agent))!;
        await Page(w, Person, Company, Manages).Pause(Agent, default);
        var owner = Page(w, Colleague);
        var on = new AgentAdminController.SettingsPayload(true, null, null, null, null, null, null, 1000, null, null);

        (await owner.Get(Agent, default)).Should().BeOfType<OkObjectResult>();
        await RefusedAsync(() => owner.Put(Agent, on, default), 403);
        await RefusedAsync(() => owner.Resume(Agent, new(null), default), 403);
        await RefusedAsync(() => owner.Pause(Agent, default), 403);
        await RefusedAsync(() => owner.Mailbox(Agent, default), 403);
        await RefusedAsync(() => owner.Secret(Agent, default), 403);
        await RefusedAsync(() => owner.Run(Agent, default), 403);
        await RefusedAsync(() => owner.Change(Agent, e.Id, "dismiss", default), 403);

        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent);
        (p.Paused, p.RatePerHour, e.State).Should().Be((true, 100, "pending"));
    }

    [Fact]
    public async Task The_chain_shows_another_agents_text_only_to_someone_who_may_open_that_agent()
    {
        var w = await WithOwnerAsync();
        var mine = (await Ask(w, Agent))!;
        await w.Events.ClaimAsync(Agent, mine.Id, null, default);
        await w.Events.EnqueueAsync(Company, OtherAgent, new AgentTrigger("mention", Agent, "factory-test other agents words"));

        async Task<string> Chain(AgentAdminController page) =>
            System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)await page.Event(Agent, mine.Id, default)).Value);

        (await Chain(Page(w, Colleague))).Should().Contain("factory-test ask").And.NotContain("other agents words");
        (await Chain(Page(w, Person, Company, Manages))).Should().Contain("other agents words");
        w.Audit.Actions.Should().Contain("agent.viewed");
    }

    [Fact]
    public async Task Triggers_can_only_be_switched_on_for_an_AI_agent_account()
    {
        var w = await MakeAsync();
        const long fresh = 6;
        w.Db.Users.Add(new UserDB { Id = fresh, RoleId = 1, CompanyId = Company, Name = "Nia (AI agent)", Email = "u6@factory-test.local", Status = "active", Kind = "service" });
        foreach (var id in new[] { Integration, fresh })
            w.Db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = id, CompanyId = Company, ClientId = $"factory-test-{id}" });
        await w.Db.SaveChangesAsync();
        var page = Page(w, Person, Company, Manages);
        var on = new AgentAdminController.SettingsPayload(true, true, null, null, null, null, null, null, null, null);

        await RefusedAsync(() => page.Put(Integration, on, default), 409);
        w.Db.AgentProfiles.Any(a => a.UserId == Integration).Should().BeFalse();

        (await page.Put(fresh, on, default)).Should().BeOfType<OkObjectResult>();
        w.Db.AgentProfiles.Single(a => a.UserId == fresh).Enabled.Should().BeTrue();
    }

    // ---- answering

    [Fact]
    public async Task An_event_being_answered_cannot_be_answered_twice_and_a_fail_reason_stays_off_the_audit_log()
    {
        var w = await MakeAsync();
        var e = (await Ask(w, Agent))!;
        await w.Events.ClaimAsync(Agent, e.Id, null, default);
        e.Reply = "on its way";
        await w.Db.SaveChangesAsync();
        await RefusedAsync(() => w.Events.ReplyAsync(Agent, e.Id, "factory-test again", null, default), 409);

        await w.Events.FailAsync(Agent, e.Id, "factory-test quoted private words", default);
        e.Error.Should().Contain("private words");
        w.Audit.Details.Should().NotContain(d => d != null && d.Contains("private words"));
    }

    [Fact]
    public async Task A_meeting_answer_that_was_not_sent_can_be_given_again_and_its_note_shows_on_the_receipt()
    {
        var w = await MakeAsync();
        var e = await InvitedAsync(w);
        await w.Events.ClaimAsync(Agent, e.Id, null, default);
        await RefusedAsync(() => w.Events.ReplyAsync(Agent, e.Id, "", "perhaps", default), 400);
        (e.State, e.Reply).Should().Be(("in_progress", (string?)null));

        (e.State, e.Reply) = ("done", "accepted: factory-test see you");
        AgentEventService.Receipt(e, false).Should().Be("Done, accepted: factory-test see you");
    }

    // ---- receipts and invites

    [Theory]
    [InlineData("comment")]
    [InlineData("meeting")]
    public async Task Comment_and_meeting_receipts_are_hidden_from_people_who_cannot_see_the_item(string kind)
    {
        var w = await MakeAsync();
        var e = kind == "comment" ? (await AssignedAsync(w)).Event : await InvitedAsync(w);
        var outsider = kind == "comment" ? Integration : Colleague;

        (await w.Events.ReceiptsAsync(Company, Person, kind, new() { e.RefId! }, default)).Should().ContainKey(e.RefId!);
        (await w.Events.ReceiptsAsync(Company, outsider, kind, new() { e.RefId! }, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Every_occurrence_of_a_repeating_meeting_shows_the_receipt()
    {
        var w = await MakeAsync();
        var series = Guid.NewGuid();
        var meetings = Enumerable.Range(0, 2).Select(i => new CollabMeetingDb
        {
            Id = Guid.NewGuid(), CompanyId = Company, OrganizerUserId = Person, SeriesId = series, Title = "factory-test weekly",
            StartsAt = DateTime.UtcNow.AddDays(7 * i), EndsAt = DateTime.UtcNow.AddDays(7 * i).AddHours(1),
            Attendees = new() { new() { Email = $"u{Agent}@factory-test.local" } },
        }).ToList();
        w.Db.CollabMeetings.AddRange(meetings);
        await w.Db.SaveChangesAsync();
        foreach (var m in meetings) await w.Events.OnMeetingAsync(m);
        w.Db.AgentEvents.Should().ContainSingle();

        var later = meetings[1].Id.ToString();
        (await w.Events.ReceiptsAsync(Company, Person, "meeting", new() { later }, default)).Should().ContainKey(later);
    }

    [Fact]
    public async Task Inviting_the_agent_again_after_it_lost_access_wakes_it_again()
    {
        var w = await MakeAsync();
        var first = await InvitedAsync(w);
        var meeting = w.Db.CollabMeetings.Single();
        var guests = meeting.Attendees;
        meeting.Attendees = new();
        await w.Db.SaveChangesAsync();
        (await w.Events.ReadyAsync(Agent, default)).Should().BeEmpty();
        AgentEventService.Receipt(first, false).Should().Be("Not run: the agent no longer has access");

        meeting.Attendees = guests;
        await w.Db.SaveChangesAsync();
        await w.Events.OnMeetingAsync(meeting);
        (await w.Events.ReadyAsync(Agent, default)).Should().ContainSingle();
    }

    [Fact]
    public async Task Mentioning_an_agent_that_is_not_in_the_channel_tells_the_sender()
    {
        var w = await MakeAsync();
        var channel = await ChannelAsync(w, "channel", Person);
        await Say(w, channel, Person, $"{At(Agent)} factory-test");
        var message = w.Db.CollabMessages.Single().Id.ToString();

        w.Db.AgentEvents.Should().BeEmpty();
        var receipts = await w.Events.ReceiptsAsync(Company, Person, "chat", new() { message }, default);
        System.Text.Json.JsonSerializer.Serialize(receipts[message]).Should().Contain("not_member");
    }

    [Fact]
    public async Task A_repeated_delivery_id_makes_no_second_event()
    {
        var w = await MakeAsync();
        (await Ask(w, Agent, null, "webhook", "d1")).Should().NotBeNull();
        (await Ask(w, Agent, null, "webhook", "d1")).Should().BeNull();
        (await Ask(w, Agent, null, "webhook", "d2")).Should().NotBeNull();
    }

    // ---- webhook signature

    [Fact]
    public async Task Webhook_needs_a_valid_signature_and_a_captured_request_cannot_be_replayed()
    {
        var w = await MakeAsync();
        var protection = new EphemeralDataProtectionProvider();
        const string secret = "factory-test-secret";
        var p = await w.Db.AgentProfiles.FirstAsync(a => a.UserId == Agent);
        p.WebhookKey = "key";
        p.WebhookSecret = protection.CreateProtector(AgentWebhookController.Purpose).Protect(secret);
        await w.Db.SaveChangesAsync();
        var body = Encoding.UTF8.GetBytes("{\"check\":\"failed\",\"run\":1}");
        var good = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();

        async Task<int?> Send(string? signature, string delivery)
        {
            var c = new AgentWebhookController(w.Db, w.Events, protection) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            c.Request.Body = new MemoryStream(body);
            if (signature != null) c.Request.Headers["X-Signature-256"] = signature;
            c.Request.Headers["X-Delivery-Id"] = delivery;
            return ((ObjectResult)await c.Receive("key", default)).StatusCode;
        }

        (await Send(null, "d1")).Should().Be(401);
        (await Send("sha256=" + new string('0', 64), "d1")).Should().Be(401);
        w.Db.AgentEvents.Should().BeEmpty();
        (await Send(good, "d1")).Should().Be(202);
        (await Send(good, "d1")).Should().Be(202);
        (await Send(good, "d2-made-up")).Should().Be(202);
        w.Db.AgentEvents.Should().ContainSingle();
    }
}
