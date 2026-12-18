using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Agent ceremonies on an in-memory database: audience, agents' reports, restricted items, who may decide.</summary>
public class CeremonyTests
{
    private const long Company = 1, Owner = 2, Ana = 15, Bea = 13, Atlas = 10, Relay = 11;

    private sealed class RecordingAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public readonly List<(string Action, long? User, string? Detail)> Entries = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Entries.Add((action, userId, detail));
            return Task.CompletedTask;
        }
    }

    private sealed class Rig
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly RecordingAudit Audit;
        public readonly CeremonyService Svc;
        public readonly Guid Private = Guid.NewGuid(), Public = Guid.NewGuid();

        public Rig()
        {
            Audit = new RecordingAudit(Db);
            var work = new WorkTrackerService(Db, Audit, null!);
            var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
            var services = new ServiceCollection().AddSingleton(work)
                .AddSingleton(new ValuePulse.Backend.API.Services.Wiki.WikiService(Db, scopes, NullLogger<ValuePulse.Backend.API.Services.Wiki.WikiService>.Instance))
                .BuildServiceProvider();
            Svc = new CeremonyService(Db, Audit, services, new CeremonyAgentMemory(Db), NullLogger<CeremonyService>.Instance);
            Db.Roles.Add(new RoleDB
            {
                Id = 1, CompanyId = Company, Name = "Agent · Team", Status = "active", Note = "",
                Scopes = new() { ["collabiq"] = new() { "collabAccess" }, ["work"] = new() { "read", "write" } },
            });
            UserDB User(long id, string name, string kind = "user") =>
                new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@acme.test", Kind = kind, Status = "active", RoleId = 1 };
            Db.Users.AddRange(User(Owner, "Owner Person"), User(Ana, "Ana Analyst"), User(Bea, "Bea Business"),
                User(Atlas, "Atlas · Manager (AI agent)", "service"), User(Relay, "Relay · Engineer (AI agent)", "service"));
            Db.CollabChannels.AddRange(
                new CollabChannelDb { Id = Private, CompanyId = Company, Kind = "channel", Name = "factory-test-team", Private = true, CreatedBy = Owner },
                new CollabChannelDb { Id = Public, CompanyId = Company, Kind = "channel", Name = "factory-test-all", CreatedBy = Owner });
            foreach (var u in new[] { Owner, Ana, Atlas }) Db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = Private, UserId = u });
            Db.SaveChanges();
        }

        public static ClaimsPrincipal Worker => new(new ClaimsIdentity(new[] { new Claim("scope", "work:read"), new Claim("scope", "work:write") }, "test"));

        public async Task<long> Schedule(Guid channel, string type = "standup", string? release = null) =>
            Id(await Svc.ScheduleAsync(Company, Owner, new CeremonyInput(type, "factory-test " + type, channel, DateTime.UtcNow.AddHours(1), false,
                new() { Atlas, Relay }, new() { Ana }, null, release), default));

        public async Task<long> AddItem(long ceremony, string title, string? status = null, long owner = Atlas)
        {
            var item = Id(await Svc.AddItemAsync(Company, Owner, Worker, false, ceremony, title, owner, default));
            if (status != null) await Svc.SetItemStatusAsync(Company, Owner, Worker, false, ceremony, item, status, default);
            return item;
        }

        private static long Id(object o) => JsonSerializer.SerializeToElement(o).GetProperty("id").GetInt64();

        public async Task<string> View(long user, long ceremony) => JsonSerializer.Serialize(await Svc.GetAsync(Company, user, ceremony, default));

        public async Task<CeremonyDb> Row(long id) => await Db.CollabCeremonies.AsNoTracking().FirstAsync(c => c.Id == id);
    }

    [Fact]
    public async Task Only_the_channel_audience_can_open_list_or_read_a_ceremony()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Private);
        foreach (var call in new Func<Task>[]
                 {
                     () => rig.Svc.GetAsync(Company, Bea, id, default), () => rig.Svc.NotesAsync(Company, Bea, id, default),
                     () => rig.Svc.JoinAsync(Company, Bea, id, default), () => rig.Svc.GetAsync(Company, Relay, id, default),
                 })
            (await call.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(403);
        JsonSerializer.Serialize(await rig.Svc.ListAsync(Company, Bea, default)).Should().Be("[]");
        // the member agent gets in with the same check as a person
        await rig.Svc.GetAsync(Company, Atlas, id, default);
    }

    [Fact]
    public async Task An_agent_outside_the_channel_is_declined_and_posts_nothing()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Private);
        (await rig.View(Owner, id)).Should().Contain("Declined: no access to #factory-test-team");
        await rig.Svc.StartAsync(Company, Owner, id, default);
        (await rig.Row(id)).State.Messages.Select(m => m.AuthorId).Should().Equal(Atlas);
        rig.Audit.Entries.Should().Contain(e => e.Action == "ceremony.agent.report" && e.User == Atlas && e.Detail!.Contains("Owner Person"));
    }

    [Fact]
    public async Task A_stand_up_lists_each_item_under_its_heading_and_an_agent_without_items_has_none()
    {
        var rig = new Rig();
        var first = await rig.Schedule(rig.Public);
        var done = await rig.AddItem(first, "factory-test done", "Done");
        var todo = await rig.AddItem(first, "factory-test next");
        var blocked = await rig.AddItem(first, "factory-test stuck", "Blocked");
        await rig.Svc.StartAsync(Company, Owner, first, default);

        var messages = (await rig.Row(first)).State.Messages;
        var atlas = messages.Single(m => m.AuthorId == Atlas).Sections;
        atlas.Select(s => s.Heading).Should().Equal("Done", "Next", "Blocked");
        atlas.Select(s => s.ItemIds.Single()).Should().Equal(done, todo, blocked);
        messages.Single(m => m.AuthorId == Relay).Sections.Should().OnlyContain(s => s.ItemIds.Count == 0);
    }

    [Fact]
    public async Task A_private_item_is_restricted_for_readers_outside_its_audience()
    {
        var rig = new Rig();
        var secret = await rig.Schedule(rig.Private);
        await rig.AddItem(secret, "factory-test secret plan");
        (await rig.Db.WorkItems.AsNoTracking().SingleAsync()).Title.Should().NotContain("secret plan", "the tracker is company-wide");

        var open = await rig.Schedule(rig.Public);
        await rig.Svc.StartAsync(Company, Owner, open, default);
        (await rig.View(Owner, open)).Should().Contain("factory-test secret plan");
        (await rig.View(Bea, open)).Should().Contain(CeremonyService.RestrictedTitle).And.NotContain("secret plan");

        // asking does not reveal it either
        await rig.Svc.JoinAsync(Company, Bea, open, default);
        await rig.Svc.AskAsync(Company, Bea, open, Atlas, "what are you doing next?", default);
        (await rig.View(Bea, open)).Should().NotContain("secret plan");
    }

    [Fact]
    public async Task A_question_about_blockers_is_answered_with_the_blocked_item()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Private);
        var blocked = await rig.AddItem(id, "factory-test waiting for keys", "Blocked");

        // invited, but not yet in the meeting's guest list is not the case here; a stranger to the channel stays out
        await rig.Svc.AskAsync(Company, Ana, id, Atlas, "What is blocking you?", default);
        var reply = (await rig.Row(id)).State.Messages.Last();
        reply.AuthorId.Should().Be(Atlas);
        reply.Sections.Single().ItemIds.Should().Equal(blocked);
        await rig.Svc.AskAsync(Company, Ana, id, Atlas, "What is the weather?", default);
        (await rig.Row(id)).State.Messages.Last().Text.Should().Contain("I don't know");
    }

    [Fact]
    public async Task Only_the_organiser_accepts_lessons_and_only_accepted_ones_reach_memory()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Public, "retro", "factory-test-r1");
        foreach (var text in new[] { "keep", "edit me", "no" })
            await rig.Svc.ProposeLessonAsync(Company, Ana, id, Atlas, text, default);

        foreach (var other in new[] { Ana, Atlas })
            (await FluentActions.Awaiting(() => rig.Svc.DecideAsync(Company, other, id, 1, true, null, default)).Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(403);

        await rig.Svc.DecideAsync(Company, Owner, id, 1, true, null, default);
        await rig.Svc.DecideAsync(Company, Owner, id, 2, true, "edited", default);
        await rig.Svc.DecideAsync(Company, Owner, id, 3, false, null, default);
        var memory = await rig.Db.AgentLessons.AsNoTracking().OrderBy(l => l.Id).ToListAsync();
        memory.Select(l => l.Text).Should().Equal("keep", "edited");

        await rig.Svc.LessonAsync(Company, Owner, id, memory[0].Id, null, true, default);
        var next = await rig.Schedule(rig.Public, "retro", "factory-test-r2");
        (await rig.View(Owner, next)).Should().Contain("\"text\":\"edited\"").And.NotContain("\"text\":\"keep\"");
    }

    [Fact]
    public async Task Ending_a_design_session_appends_accepted_decisions_to_the_spec_and_saves_notes_for_the_audience()
    {
        var rig = new Rig();
        rig.Db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test specs", Visibility = "company", OwnerUserId = Owner });
        rig.Db.WikiPages.Add(new WikiPageDb { Id = 5, SpaceId = 1, Title = "factory-test PRD", ContentHtml = "<p>Earlier text</p>", ContentText = "Earlier text", OwnerUserId = Owner, CreatedBy = Owner });
        await rig.Db.SaveChangesAsync();
        var id = JsonSerializer.SerializeToElement(await rig.Svc.ScheduleAsync(Company, Owner,
            new CeremonyInput("design", "factory-test design", rig.Private, DateTime.UtcNow.AddHours(1), false, new() { Atlas }, new() { Ana }, 5, null), default))
            .GetProperty("id").GetInt64();
        await rig.Svc.StartAsync(Company, Owner, id, default);
        // there is no model here, and the session says so instead of inventing a contribution
        (await rig.Row(id)).State.Messages.Should().Contain(m => m.Text == "Atlas could not contribute.");

        foreach (var text in new[] { "Decision: keep it small", "Decision: rewrite everything", "Question: who reviews?" })
            await rig.Svc.PostAsync(Company, Ana, id, text, default);
        (await FluentActions.Awaiting(() => rig.Svc.DecideAsync(Company, Ana, id, 1, true, null, default)).Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(403);
        await rig.Svc.DecideAsync(Company, Owner, id, 1, true, null, default);
        await rig.Svc.DecideAsync(Company, Owner, id, 2, false, null, default);
        await rig.Svc.EndAsync(Company, Owner, id, default);

        var page = await rig.Db.WikiPages.AsNoTracking().SingleAsync(p => p.Id == 5);
        page.ContentHtml.Should().StartWith("<p>Earlier text</p>").And.Contain("Design session,").And.Contain("keep it small")
            .And.Contain("who reviews?").And.NotContain("rewrite everything");
        var notes = (await rig.Row(id)).NotesPageId!.Value;
        var space = await rig.Db.WikiSpaces.AsNoTracking().SingleAsync(s => s.Name == "Ceremony notes · #factory-test-team");
        space.Visibility.Should().Be("restricted");
        (await rig.Db.WikiSpaceMembers.AsNoTracking().Where(m => m.SpaceId == space.Id).Select(m => m.UserId).ToListAsync()).Should().BeEquivalentTo(new[] { Owner, Ana });
        (await rig.Db.WikiPages.AsNoTracking().SingleAsync(p => p.Id == notes)).SpaceId.Should().Be(space.Id);
    }

    private static async Task<long> RestrictedSpec(Rig rig, long spaceOwner, params long[] viewers)
    {
        rig.Db.WikiSpaces.Add(new WikiSpaceDb { Id = 100, CompanyId = Company, Name = "factory-test closed", Visibility = "restricted", OwnerUserId = spaceOwner });
        foreach (var v in viewers) rig.Db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 100, UserId = v, Role = "viewer" });
        rig.Db.WikiPages.Add(new WikiPageDb { Id = 500, SpaceId = 100, Title = "factory-test PRD", ContentHtml = "<p>Closed text</p>", ContentText = "Closed text", OwnerUserId = spaceOwner, CreatedBy = spaceOwner });
        await rig.Db.SaveChangesAsync();
        return JsonSerializer.SerializeToElement(await rig.Svc.ScheduleAsync(Company, Owner,
            new CeremonyInput("design", "factory-test design", rig.Private, DateTime.UtcNow.AddHours(1), false, new() { Atlas }, new() { Ana }, 500, null), default))
            .GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task A_space_someone_else_named_like_the_notes_space_is_never_used()
    {
        var rig = new Rig();
        rig.Db.WikiSpaces.Add(new WikiSpaceDb { Id = 100, CompanyId = Company, Name = "Ceremony notes · #factory-test-team", Visibility = "restricted", OwnerUserId = Bea });
        await rig.Db.SaveChangesAsync();
        var first = await rig.Schedule(rig.Private);
        var second = await rig.Schedule(rig.Private);
        foreach (var id in new[] { first, second })
        {
            await rig.Svc.StartAsync(Company, Owner, id, default);
            await rig.Svc.EndAsync(Company, Owner, id, default);
        }

        var space = (await rig.Row(first)).NotesSpaceId!.Value;
        space.Should().NotBe(100);
        (await rig.Row(second)).NotesSpaceId.Should().Be(space, "the space a ceremony made is used again");
        (await rig.Db.WikiSpaces.AsNoTracking().SingleAsync(s => s.Id == space)).OwnerUserId.Should().Be(0, "an owner would keep access after leaving");
        (await rig.Db.WikiPages.AsNoTracking().AnyAsync(p => p.SpaceId == 100)).Should().BeFalse();
    }

    [Fact]
    public async Task Leaving_a_private_channel_removes_the_notes_access_and_drawing_shares()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Private);
        await rig.Svc.StartAsync(Company, Owner, id, default);
        await rig.Svc.EndAsync(Company, Owner, id, default);
        var file = Guid.NewGuid();
        var row = await rig.Db.CollabCeremonies.FirstAsync(c => c.Id == id);
        row.State.Drawings.Add(new CeremonyDrawing { Title = "User flow", FileId = file });
        rig.Db.Entry(row).Property(x => x.State).IsModified = true;
        rig.Db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = Company, FileId = file, UserId = Ana, Role = "viewer", CreatedBy = Atlas });
        await rig.Db.SaveChangesAsync();

        await CeremonyAccess.RevokeAsync(rig.Db, Company, rig.Private, Ana, default);
        await rig.Db.SaveChangesAsync();

        (await rig.Db.WikiSpaceMembers.AsNoTracking().Select(m => m.UserId).ToListAsync()).Should().Equal(Owner);
        (await rig.Db.WorkIqShares.AsNoTracking().AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_design_session_stops_when_someone_in_the_channel_cannot_read_the_spec()
    {
        var rig = new Rig();
        var id = await RestrictedSpec(rig, Owner, Ana);
        // joins the channel after the session was scheduled
        rig.Db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = rig.Private, UserId = Bea });
        await rig.Db.SaveChangesAsync();
        await rig.Svc.StartAsync(Company, Owner, id, default);

        var state = (await rig.Row(id)).State;
        state.Messages.Should().ContainSingle().Which.Text.Should().Contain("stopped discussing");
        state.Drawings.Should().BeEmpty();
    }

    [Fact]
    public async Task An_organiser_who_can_only_read_the_spec_can_still_end_the_session()
    {
        var rig = new Rig();
        var id = await RestrictedSpec(rig, Ana, Owner);
        await rig.Svc.StartAsync(Company, Owner, id, default);
        await rig.Svc.EndAsync(Company, Owner, id, default);

        var row = await rig.Row(id);
        row.Status.Should().Be("ended");
        row.State.Messages.Last().Text.Should().Contain("spec page was not updated");
        (await rig.Db.WikiPages.AsNoTracking().SingleAsync(p => p.Id == 500)).ContentHtml.Should().Be("<p>Closed text</p>");
    }

    [Fact]
    public async Task A_due_ceremony_starts_by_itself_once()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Public);
        var row = await rig.Db.CollabCeremonies.FirstAsync(c => c.Id == id);
        row.StartsAt = DateTime.UtcNow.AddSeconds(-5);
        await rig.Db.SaveChangesAsync();

        await rig.Svc.StartDueAsync(default);
        await rig.Svc.StartDueAsync(default);

        (await rig.Row(id)).State.Messages.Should().HaveCount(2);
        rig.Audit.Entries.Where(e => e.Action == "ceremony.agent.report").Should().OnlyContain(e => e.Detail!.Contains("schedule"));
    }

    [Fact]
    public void Action_item_endpoints_use_work_tracker_permissions_and_the_rest_need_CollabIQ()
    {
        var controller = typeof(ValuePulse.Backend.API.Controllers.CeremonyController);
        controller.GetCustomAttributes(typeof(ValuePulse.Backend.API.Controllers.CollabScopeAttribute), true).Should().BeEmpty(
            "a route-level CollabIQ check would refuse agents that only hold work tracker scopes before the item checks run");
        controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Should().NotBeEmpty();
        var actions = controller.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0).ToList();
        actions.Should().HaveCountGreaterThan(10);
        foreach (var m in actions)
        {
            var collab = m.GetCustomAttributes(typeof(ValuePulse.Backend.API.Controllers.CollabScopeAttribute), true).Length > 0;
            collab.Should().Be(m.Name is not ("AddItem" or "SetItem"), m.Name);
        }
    }

    [Fact]
    public async Task An_agent_token_with_work_scopes_but_no_CollabIQ_scope_adds_and_updates_its_items()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Private);
        // the agent's OAuth token: work tracker scopes only, as the ceremony item endpoints require
        var item = JsonSerializer.SerializeToElement(await rig.Svc.AddItemAsync(Company, Atlas, Rig.Worker, true, id, "factory-test agent item", Atlas, default)).GetProperty("id").GetInt64();
        await rig.Svc.SetItemStatusAsync(Company, Atlas, Rig.Worker, true, id, item, "Doing", default);
        (await rig.Db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == item)).Status.Should().Be("InProgress");
    }

    [Fact]
    public async Task Without_work_tracker_write_access_an_action_item_is_refused_before_anything_is_written()
    {
        var rig = new Rig();
        var id = await rig.Schedule(rig.Public);
        var readOnly = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "collabiq:collabAccess"), new Claim("scope", "work:read") }, "test"));
        var none = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "collabiq:collabAccess") }, "test"));
        (await rig.Svc.Invoking(s => s.AddItemAsync(Company, Owner, readOnly, false, id, "factory-test nope", Atlas, default))
            .Should().ThrowAsync<WorkTrackerException>()).Which.Status.Should().Be(403);
        (await rig.Svc.Invoking(s => s.AddItemAsync(Company, Owner, none, true, id, "factory-test nope", Atlas, default))
            .Should().ThrowAsync<WorkTrackerException>()).Which.Status.Should().Be(403);
        (await rig.Db.WorkProjects.AnyAsync()).Should().BeFalse("nothing is created for a caller who can't write work items");
        (await rig.Db.CeremonyItems.AnyAsync()).Should().BeFalse();

        var item = await rig.AddItem(id, "factory-test allowed");
        (await rig.Svc.Invoking(s => s.SetItemStatusAsync(Company, Owner, readOnly, false, id, item, "Done", default))
            .Should().ThrowAsync<WorkTrackerException>()).Which.Status.Should().Be(403);
        (await rig.Db.WorkItems.AsNoTracking().SingleAsync(w => w.Id == item)).Status.Should().NotBe("Done");
    }
}
