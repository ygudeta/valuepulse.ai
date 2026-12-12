using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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
            return Task.CompletedTask;
        }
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
        (await w.Events.ReceiptsAsync(99, Person, "chat", new() { "1" }, default)).Should().BeEmpty();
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
