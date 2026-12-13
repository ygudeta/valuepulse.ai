using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The access rules around the work tracker: people's roles and agent roles stay apart in every controller that assigns
/// one, and a thread or document can be linked only by someone CollabIQ or WorkIQ lets see it. In-memory database; the
/// graph store is absent, so people hold no added roles or teams.
/// </summary>
public class WorkTrackerAccessTests
{
    private const long Company = 4100, Other = 4200, Admin = 4101, Person = 4102, Atlas = 4103, Bot = 4104, Stranger = 4201;
    private const long PersonRole = 4110, AgentRole = 4111;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => Admin;
        public long CompanyId => Company;
        public long RoleId => PersonRole;
    }

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var (id, name) in new[] { (PersonRole, "Analyst"), (AgentRole, "Agent · Engineering") })
            db.Roles.Add(new RoleDB { Id = id, CompanyId = Company, Name = name, Status = "active", Note = "", Scopes = new() });
        void User(long id, long company, string name, string kind, long role) =>
            db.Users.Add(new UserDB { Id = id, CompanyId = company, Name = name, Email = $"u{id}@factory-test.local", Kind = kind, Status = "active", RoleId = role });
        User(Admin, Company, "Olive Owner", "person", PersonRole);
        User(Person, Company, "Bea Business", "person", PersonRole);
        User(Atlas, Company, "Atlas (AI agent)", "service", AgentRole);
        User(Bot, Company, "Build bot", "service", PersonRole);
        User(Stranger, Other, "Sam Stranger", "person", PersonRole);
        db.SaveChanges();
        return db;
    }

    private static DirectoryGuard Guard(AppDbContext db, out EffectiveAccessService access, out UserPermissionExtrasService extras, out AccessTeamService teams)
    {
        teams = new AccessTeamService(null!, NullLogger<AccessTeamService>.Instance);
        extras = new UserPermissionExtrasService(null!, NullLogger<UserPermissionExtrasService>.Instance);
        access = new EffectiveAccessService(db, teams, extras);
        return new DirectoryGuard(db, access);
    }

    private static ClaimsPrincipal Claims(params string[] scopes) =>
        new(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test"));

    private static T As<T>(T controller) where T : ControllerBase
    {
        var user = Claims("users:userUpdate", "roles:roleMemberCreate", "roles:roleUpdate");
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private static AccessManagementController AccessManagement(AppDbContext db)
    {
        var guard = Guard(db, out var access, out var extras, out var teams);
        return As(new AccessManagementController(db, new Me(), teams, access, extras, guard));
    }

    private static string Message(IActionResult result) => JsonSerializer.Serialize(Assert.IsAssignableFrom<ObjectResult>(result).Value);
    private static long RoleOf(AppDbContext db, long user) => db.Users.AsNoTracking().Single(u => u.Id == user).RoleId;

    [Fact]
    public async Task The_guard_never_puts_a_person_in_an_agent_role()
    {
        var db = NewDb();
        var guard = Guard(db, out _, out _, out _);
        Assert.Contains("is an agent role", await guard.CanAssignRoleAsync(Claims(), Company, AgentRole));
        Assert.Null(await guard.CanAssignRoleAsync(Claims(), Company, PersonRole));
    }

    [Theory]
    [InlineData(Person, AgentRole)]
    [InlineData(Atlas, PersonRole)]
    [InlineData(Atlas, AgentRole)]
    public async Task Setting_a_users_roles_refuses_the_wrong_kind_of_role(long user, long role)
    {
        var db = NewDb();
        var before = RoleOf(db, user);
        var result = await AccessManagement(db).SetUserRoles(user, new AccessManagementController.RolesPayload(role.ToString(), new()));
        Refused(result, user);
        Assert.Equal(before, RoleOf(db, user));
    }

    /// <summary>An AI agent's role is changed only under Access management → Agents (403); a person given an agent role is a bad request (400).</summary>
    private static void Refused(IActionResult result, long user)
    {
        if (user == Atlas) Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        else Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Adding_role_members_refuses_agent_roles_and_integrations()
    {
        var db = NewDb();
        var controller = AccessManagement(db);
        var person = await controller.AddRoleMembers(AgentRole, new AccessManagementController.MembersPayload(new() { Person.ToString() }));
        Assert.IsType<BadRequestObjectResult>(person);
        var agent = await controller.AddRoleMembers(PersonRole, new AccessManagementController.MembersPayload(new() { Atlas.ToString() }));
        Assert.IsType<BadRequestObjectResult>(agent);
    }

    [Theory]
    [InlineData(Atlas, PersonRole)]
    [InlineData(Person, AgentRole)]
    [InlineData(Bot, AgentRole)]
    public async Task Bulk_user_update_is_400_on_a_role_of_the_wrong_kind(long user, long role)
    {
        var db = NewDb();
        var before = RoleOf(db, user);
        var controller = As(new UsersController(db, new Me(), null!, null!, null!, Guard(db, out _, out _, out _)));
        var result = await controller.BulkEdit(new() { Users = new() { user.ToString() }, Role = role.ToString() });
        Refused(result, user);
        Assert.Equal(before, RoleOf(db, user));
    }

    [Fact]
    public async Task Bulk_role_assignment_refuses_ai_agents_and_agent_roles()
    {
        var db = NewDb();
        var controller = As(new RolesController(db, new Me(), null!, null!, null!, Guard(db, out _, out _, out _)));
        var agent = await controller.UpdateMembers(PersonRole, new() { Users = new() { Atlas.ToString() } });
        Refused(agent.Result!, Atlas);
        var person = await controller.UpdateMembers(AgentRole, new() { Users = new() { Person.ToString() } });
        Assert.Equal(403, Assert.IsType<ObjectResult>(person.Result).StatusCode);
        Assert.Equal(AgentRole, RoleOf(db, Atlas));
        Assert.Equal(PersonRole, RoleOf(db, Person));
    }

    [Fact]
    public async Task Integrations_keep_agent_roles_and_ai_agents_together_on_create_and_update()
    {
        var db = NewDb();
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Atlas, CompanyId = Company, ClientId = "factory-test-atlas" });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Bot, CompanyId = Company, ClientId = "factory-test-bot" });
        db.SaveChanges();
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var controller = As(new IntegrationsController(db, null!, new Me(), audit));

        var refused = new[]
        {
            await controller.Create(new IntegrationsController.CreatePayload("Nova (AI agent)", null, PersonRole, null)),
            await controller.Create(new IntegrationsController.CreatePayload("factory-test bot", null, AgentRole, null)),
            await controller.Update(Atlas, new IntegrationsController.UpdatePayload(null, null, PersonRole, null)),
            await controller.Update(Atlas, new IntegrationsController.UpdatePayload("Atlas", null, null, null)),
            await controller.Update(Bot, new IntegrationsController.UpdatePayload(null, null, AgentRole, null)),
            await controller.Update(Bot, new IntegrationsController.UpdatePayload("Build (AI agent)", null, null, null)),
        };

        Assert.All(refused, r => Assert.Contains("gent", Message(Assert.IsType<BadRequestObjectResult>(r))));
        Assert.Equal(AgentRole, RoleOf(db, Atlas));
        Assert.Equal(PersonRole, RoleOf(db, Bot));
    }

    // ---- what a link may point to: the real checks of CollabIQ and WorkIQ

    private static readonly string[] BothApps = { "workiq:workiqAccess", "collabiq:collabAccess" };

    private static WorkLinkTargets Targets(AppDbContext db) =>
        new(db, new WorkIqService(db, null!, null!, null!), new CollabChatService(db, null!, null!, null!, null!));

    private static WorkActor Actor(params string[] scopes) =>
        new(Company, Person, "Bea Business", "person", "session", false, true, true, false, Claims(scopes));

    private static Guid Document(AppDbContext db, long company, long owner, string name)
    {
        var id = Guid.NewGuid();
        db.WorkIqFiles.Add(new WorkIqFileDb { Id = id, CompanyId = company, OwnerUserId = owner, Name = name, Kind = "document", UpdatedBy = owner });
        db.SaveChanges();
        return id;
    }

    private static Guid Channel(AppDbContext db, long company, string name, bool isPrivate, long? member = null)
    {
        var id = Guid.NewGuid();
        db.CollabChannels.Add(new CollabChannelDb { Id = id, CompanyId = company, Kind = "channel", Name = name, Private = isPrivate, CreatedBy = Admin });
        if (member is long user) db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = id, UserId = user });
        db.SaveChanges();
        return id;
    }

    [Fact]
    public async Task A_document_is_named_only_to_someone_who_can_open_it()
    {
        var db = NewDb();
        var mine = Document(db, Company, Person, "factory-test mine");
        var shared = Document(db, Company, Admin, "factory-test shared");
        var theirs = Document(db, Company, Admin, "factory-test not shared");
        var elsewhere = Document(db, Other, Stranger, "factory-test other company");
        db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = Company, FileId = shared, UserId = Person, Role = "viewer" });
        db.SaveChanges();
        var targets = Targets(db);
        Task<string?> Name(Guid id, WorkActor actor) => targets.VisibleNameAsync("WorkDocument", id, actor, default);

        Assert.Equal("factory-test mine", await Name(mine, Actor(BothApps)));
        Assert.Equal("factory-test shared", await Name(shared, Actor(BothApps)));
        Assert.Null(await Name(theirs, Actor(BothApps)));
        Assert.Null(await Name(elsewhere, Actor(BothApps)));
        Assert.Null(await Name(Guid.NewGuid(), Actor(BothApps)));
        Assert.Null(await Name(mine, Actor("collabiq:collabAccess")));
    }

    [Fact]
    public async Task A_thread_is_named_only_to_someone_who_can_read_it()
    {
        var db = NewDb();
        var open = Channel(db, Company, "factory-test open", isPrivate: false);
        var joined = Channel(db, Company, "factory-test joined", isPrivate: true, member: Person);
        var closed = Channel(db, Company, "factory-test closed", isPrivate: true, member: Admin);
        var elsewhere = Channel(db, Other, "factory-test other company", isPrivate: false, member: Person);
        var targets = Targets(db);
        Task<string?> Name(Guid id, WorkActor actor) => targets.VisibleNameAsync("CollabThread", id, actor, default);

        Assert.Equal("factory-test open", await Name(open, Actor(BothApps)));
        Assert.Equal("factory-test joined", await Name(joined, Actor(BothApps)));
        Assert.Null(await Name(closed, Actor(BothApps)));
        Assert.Null(await Name(elsewhere, Actor(BothApps)));
        Assert.Null(await Name(open, Actor("workiq:workiqAccess")));
    }

    // ---- history

    private sealed class SilentAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public readonly List<(string Action, string? Detail)> Entries = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Entries.Add((action, detail));
            return Task.CompletedTask;
        }
    }

    private static async Task<(AppDbContext Db, WorkTrackerService Work, SilentAudit Audit, WorkActor Admin, long Item)> TrackerAsync()
    {
        var db = NewDb();
        var audit = new SilentAudit(db);
        var work = new WorkTrackerService(db, audit, Targets(db));
        var admin = await work.ActorAsync(Claims("work:read", "work:write", "work:admin"), Company, Admin, false);
        var project = Id(await work.CreateProjectAsync(admin, new ProjectInput("factory-test", "FT", null, null)));
        var item = Id(await work.CreateAsync(admin, new ItemInput(project, "factory-test item")));
        return (db, work, audit, admin, item);
    }

    private static long Id(object o) => long.Parse(JsonSerializer.SerializeToElement(o).GetProperty("id").GetString()!);

    [Fact]
    public async Task A_change_of_rank_alone_is_in_the_history_and_the_audit()
    {
        var (db, work, audit, admin, item) = await TrackerAsync();
        await work.UpdateAsync(admin, item, new ItemInput(Rank: 0.5));

        var added = db.WorkItemEvents.Single(e => e.ItemId == item && e.Field == "rank");
        Assert.Equal(("1", "0.5"), (added.OldValue, added.NewValue));
        Assert.Contains(audit.Entries, e => e is { Action: "work.item.update", Detail: "rank" });

        await work.UpdateAsync(admin, item, new ItemInput(Rank: 0.5));
        Assert.Single(db.WorkItemEvents.Where(e => e.Field == "rank"));
    }

    [Fact]
    public async Task Workspace_history_pages_back_past_the_first_page()
    {
        var (db, work, _, admin, item) = await TrackerAsync();
        for (var i = 0; i < WorkTrackerService.HistoryPageSize + 5; i++)
            db.WorkItemEvents.Add(new WorkItemEventDb { CompanyId = Company, ItemId = item, ActorId = Atlas, ActorKind = "agent", Type = "comment" });
        db.SaveChanges();

        static long[] Ids(List<object> page) => page.Select(Id).ToArray();
        var first = Ids(await work.WorkspaceHistoryAsync(admin, "agent"));
        var rest = Ids(await work.WorkspaceHistoryAsync(admin, "agent", before: first[^1]));

        Assert.Equal(WorkTrackerService.HistoryPageSize, first.Length);
        Assert.Equal(5, rest.Length);
        Assert.Empty(first.Intersect(rest));
    }

    [Fact]
    public async Task An_unknown_actor_kind_is_refused_rather_than_matching_nothing()
    {
        var (_, work, _, admin, _) = await TrackerAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<WorkTrackerException>(() => work.ListAsync(admin, new ItemFilter(ActorKind: "robot")))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<WorkTrackerException>(() => work.WorkspaceHistoryAsync(admin, "robot"))).Status);
        Assert.NotEmpty(await work.WorkspaceHistoryAsync(admin, "Person"));
    }
}
