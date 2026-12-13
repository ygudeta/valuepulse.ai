using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.Collab;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// AI agents: least privilege, separation from integrations and people, permissions and company scoping of the
/// directory API, one-time secrets and safe re-sync. In-memory database and profile store.
/// </summary>
public class AgentIdentityTests
{
    private const long Co = 10, Admin = 1, Tom = 2, Bea = 3, Stranger = 4;
    private const long AdminRole = 1, AgentRole = 2, BadAgentRole = 3, PeopleRole = 4, OtherCoAgentRole = 5, RichAgentRole = 6;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = Admin;
        public long CompanyId { get; init; } = Co;
        public long RoleId { get; init; } = AdminRole;
    }

    private sealed class FakeProfiles : IAgentProfileStore
    {
        public List<AgentProfileDoc> All { get; } = new();
        /// <summary>Runs once, just before the next save: what another API instance did after our check.</summary>
        public Func<Task>? Meanwhile { get; set; }
        // copies in and out, like a real store: changing a document you read changes nothing until it is saved
        private static AgentProfileDoc Copy(AgentProfileDoc p) =>
            System.Text.Json.JsonSerializer.Deserialize<AgentProfileDoc>(System.Text.Json.JsonSerializer.Serialize(p))!;
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(All.Where(p => p.CompanyId == companyId).Select(Copy).ToDictionary(p => p.UserId));
        public async Task SaveAsync(AgentProfileDoc profile)
        {
            var meanwhile = Meanwhile;
            Meanwhile = null;
            if (meanwhile != null) await meanwhile();
            // the unique index on (companyId, externalId) of the real store
            if (profile.ExternalId != null && All.Any(p => p.CompanyId == profile.CompanyId && p.ExternalId == profile.ExternalId && p.UserId != profile.UserId))
                throw new DuplicateExternalIdException();
            All.RemoveAll(p => p.UserId == profile.UserId);
            All.Add(Copy(profile));
        }
    }

    // the real log inserts with raw SQL (not available in memory): this one adds the same rows through the context
    private sealed class MemoryAudit : AccessEventLog
    {
        private readonly AppDbContext _db;
        public MemoryAudit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) => _db = db;
        public override async Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            _db.AccessEvents.Add(new AccessEventDb { CompanyId = companyId, ResourceKind = kind.ToLowerInvariant(), ResourceId = resourceId, UserId = userId, Action = action, Allowed = allowed, Via = via, Detail = detail, AtUtc = DateTime.UtcNow });
            await _db.SaveChangesAsync(ct);
        }
    }

    private sealed class FakeAccess : IAgentAccess
    {
        private readonly AppDbContext _db;
        private readonly Dictionary<long, string[]> _extra;
        public FakeAccess(AppDbContext db, Dictionary<long, string[]> extra) { _db = db; _extra = extra; }
        public async Task<Dictionary<string, List<string>>> ScopesAsync(long userId)
        {
            var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
            var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
            var held = (role?.Scopes ?? new()).SelectMany(kv => kv.Value.Select(p => $"{kv.Key}:{p}"));
            return Scopes(held.Concat(_extra.GetValueOrDefault(userId) ?? Array.Empty<string>()).Distinct().ToArray());
        }
    }

    private sealed class Tokens : IAccessTokenIssuer
    {
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role) => ("t", 60);
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role, IEnumerable<Claim> extra) => ("t", 60);
    }

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public required ServicePrincipalService Sp { get; init; }
        public required MemoryAudit Audit { get; init; }
        public FakeProfiles Profiles { get; } = new();
        /// <summary>What an account holds beyond its role (a team, an added permission).</summary>
        public Dictionary<long, string[]> Extra { get; } = new();

        public AgentsController Agents(params string[] scopes) => As(new Ctx(), scopes);
        public AgentsController Admin() => As(new Ctx(), "roles:roleUpdate", "users:usersList", "products:productsList");
        private AgentsController As(Ctx ctx, params string[] scopes)
        {
            var c = new AgentsController(Db, Sp, ctx, Audit, Profiles, new FakeAccess(Db, Extra));
            c.ControllerContext = Http(scopes);
            return c;
        }
        public IntegrationsController Integrations()
        {
            var c = new IntegrationsController(Db, Sp, new Ctx(), Audit);
            c.ControllerContext = Http("roles:roleUpdate", "users:usersList", "products:productsList");
            return c;
        }
        private static ControllerContext Http(params string[] scopes)
        {
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) };
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("vp.test");
            return new ControllerContext { HttpContext = http };
        }
    }

    private static Dictionary<string, List<string>> Scopes(params string[] keys) =>
        keys.Select(k => k.Split(':')).GroupBy(k => k[0]).ToDictionary(g => g.Key, g => g.Select(k => k[1]).ToList());

    private static async Task<World> MakeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        void Role(long id, string name, long co, params string[] scopes) =>
            db.Roles.Add(new RoleDB { Id = id, CompanyId = co, Name = name, Status = "active", Note = "", Scopes = Scopes(scopes) });
        Role(AdminRole, "Superadmin", Co, "roles:roleUpdate");
        Role(AgentRole, "Agent · Business", Co, "products:productsList");
        Role(BadAgentRole, "Agent · Boss", Co, "users:userUpdate");
        Role(PeopleRole, "Analyst", Co, "products:productsList");
        Role(OtherCoAgentRole, "Agent · Other", 99);
        Role(RichAgentRole, "Agent · Rich", Co, "products:productCreate");
        void Person(long id, string name, long co = Co, string status = "active") =>
            db.Users.Add(new UserDB { Id = id, CompanyId = co, Name = name, Email = $"factory-test-{id}@x.local", Status = status, Kind = "person", RoleId = PeopleRole });
        Person(Admin, "Admin");
        Person(Tom, "Tom Team lead");
        Person(Bea, "Bea Business", status: "disabled");
        Person(Stranger, "Stranger", co: 99);
        await db.SaveChangesAsync();
        var audit = new MemoryAudit(db);
        return new World { Db = db, Audit = audit, Sp = new ServicePrincipalService(db, new MemoryCache(new MemoryCacheOptions()), new Tokens(), audit) };
    }

    private static AgentsController.CreatePayload Nova(long role = AgentRole, long? responsible = Tom, string? externalId = null, string name = "factory-test Nova") =>
        new(name, "Release Notes Writer", role, responsible, "Writes release notes.", "bf_emma", externalId);

    private static T Value<T>(IActionResult r, string property) => (T)r.Should().BeAssignableTo<ObjectResult>().Subject.Value!.GetType().GetProperty(property)!.GetValue(((ObjectResult)r).Value)!;
    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };

    [Fact]
    public async Task Creating_an_agent_composes_the_name_and_returns_the_secret_only_once()
    {
        var w = await MakeAsync();
        var created = await w.Admin().Create(Nova());
        Status(created).Should().Be(200);
        var secret = Value<string>(created, "secret");
        secret.Should().StartWith("vps_");
        var agent = Value<AgentsController.AgentDto>(created, "agent");
        agent.Name.Should().Be("factory-test Nova · Release Notes Writer (AI agent)");
        agent.Responsible!.Name.Should().Be("Tom Team lead");
        agent.NeedsResponsible.Should().BeFalse();
        agent.Voice.Should().Be("bf_emma");

        var list = await w.Admin().List();
        System.Text.Json.JsonSerializer.Serialize(((ObjectResult)list).Value).Should().NotContain(secret).And.NotContain(ServicePrincipalService.Hash(secret));
        var detail = (AgentsController.AgentDto)((ObjectResult)await w.Admin().Get(long.Parse(agent.Id))).Value!;
        System.Text.Json.JsonSerializer.Serialize(detail).Should().NotContain(secret);
        detail.Activity!.Select(a => a.Event).Should().Contain(new[] { "created", "secret_issued" });
    }

    [Theory]
    [InlineData(PeopleRole, Tom)]        // not an agent role
    [InlineData(BadAgentRole, Tom)]      // an agent role that manages users
    [InlineData(OtherCoAgentRole, Tom)]  // another company's role
    [InlineData(RichAgentRole, Tom)]     // permissions the caller lacks
    [InlineData(AgentRole, null)]        // nobody responsible
    [InlineData(AgentRole, Bea)]         // deactivated person
    [InlineData(AgentRole, Stranger)]    // another company's person
    public async Task Creating_is_refused_and_creates_nothing(long role, long? responsible)
    {
        var w = await MakeAsync();
        var res = await w.Admin().Create(Nova(role, responsible));
        Status(res).Should().Be(400);
        Value<string>(res, "message").Should().NotBeNullOrWhiteSpace();
        (await w.Db.ServicePrincipals.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Without_role_update_permission_nothing_can_be_read_or_changed()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        var viewer = w.Agents("products:productsList");
        Status(await viewer.List()).Should().Be(403);
        Status(await viewer.Get(id)).Should().Be(403);
        Status(await viewer.Create(Nova(name: "factory-test Vega"))).Should().Be(403);
        Status(await viewer.Update(id, new(Status: "inactive"))).Should().Be(403);
        Status(await viewer.AddSecret(id, null)).Should().Be(403);
        (await w.Db.Users.FirstAsync(u => u.Id == id)).Status.Should().Be("active");
    }

    [Fact]
    public async Task Another_companys_agent_is_not_found()
    {
        var w = await MakeAsync();
        w.Db.Users.Add(new UserDB { Id = 50, CompanyId = 99, Name = "Theirs (AI agent)", Email = "t@x.local", Status = "active", Kind = "service", RoleId = OtherCoAgentRole });
        w.Db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 50, CompanyId = 99, ClientId = "c50" });
        await w.Db.SaveChangesAsync();
        var admin = w.Admin();
        Status(await admin.Get(50)).Should().Be(404);
        Status(await admin.Update(50, new(Status: "inactive"))).Should().Be(404);
        Status(await admin.AddSecret(50, null)).Should().Be(404);
        Value<List<AgentsController.AgentDto>>(await admin.List(), "agents").Should().BeEmpty();
    }

    [Fact]
    public async Task A_repeated_external_id_or_name_is_409_with_the_existing_id_and_no_secret()
    {
        var w = await MakeAsync();
        var id = Value<AgentsController.AgentDto>(await w.Admin().Create(Nova(externalId: "factory-1")), "agent").Id;
        foreach (var again in new[] { Nova(externalId: "factory-1", name: "factory-test Other"), Nova() })
        {
            var res = await w.Admin().Create(again);
            Status(res).Should().Be(409);
            Value<string>(res, "id").Should().Be(id);
            res.As<ObjectResult>().Value!.GetType().GetProperty("secret").Should().BeNull();
        }
        Value<List<AgentsController.AgentDto>>(await w.Admin().List("factory-1"), "agents").Should().ContainSingle().Which.Id.Should().Be(id);
        Value<List<AgentsController.AgentDto>>(await w.Admin().List("nope"), "agents").Should().BeEmpty();
        (await w.Db.ServicePrincipals.CountAsync()).Should().Be(1);
    }

    /// <summary>An agent another API instance onboards with this external id (this process's write gate can't see it).</summary>
    private static async Task OtherInstanceOnboards(World w, long id, string externalId)
    {
        w.Db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = "factory-test Rival (AI agent)", Email = $"rival{id}@x.local", Status = "active", Kind = "service", RoleId = AgentRole });
        w.Db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = id, CompanyId = Co, ClientId = $"rival{id}" });
        await w.Db.SaveChangesAsync();
        w.Profiles.All.Add(new AgentProfileDoc { UserId = id, CompanyId = Co, ExternalId = externalId });
    }

    [Fact]
    public async Task Create_that_loses_an_external_id_to_another_instance_is_409_and_leaves_no_second_agent()
    {
        var w = await MakeAsync();
        w.Profiles.Meanwhile = () => OtherInstanceOnboards(w, 70, "factory-1");

        var res = await w.Admin().Create(Nova(externalId: "factory-1"));

        Status(res).Should().Be(409);
        Value<string>(res, "id").Should().Be("70");
        res.As<ObjectResult>().Value!.GetType().GetProperty("secret").Should().BeNull();
        (await w.Db.ServicePrincipals.Select(p => p.UserId).ToListAsync()).Should().Equal(70);
        (await w.Db.Users.CountAsync(u => u.Kind == "service")).Should().Be(1);
        (await w.Db.ServicePrincipalSecrets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Patch_that_loses_an_external_id_to_another_instance_is_409_and_changes_nothing()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        w.Profiles.Meanwhile = () => OtherInstanceOnboards(w, 70, "factory-1");

        var res = await w.Admin().Update(id, new(Title: "Changelog Writer", ExternalId: "factory-1", Status: "inactive"));

        Status(res).Should().Be(409);
        Value<string>(res, "id").Should().Be("70");
        var user = await w.Db.Users.AsNoTracking().FirstAsync(u => u.Id == id);
        user.Name.Should().Be("factory-test Nova · Release Notes Writer (AI agent)");
        user.Status.Should().Be("active");
        w.Profiles.All.Single(p => p.UserId == id).ExternalId.Should().BeNull();
    }

    /// <summary>Runs one request whose database commit fails, then forgets what it tracked (the next request starts clean).</summary>
    private static async Task FailingCommit(World w, Func<Task<IActionResult>> request)
    {
        EventHandler<SavingChangesEventArgs> fail = (_, _) => throw new DbUpdateException("factory-test: commit failed");
        w.Db.SavingChanges += fail;
        try { await request.Should().ThrowAsync<DbUpdateException>(); }
        finally
        {
            w.Db.SavingChanges -= fail;
            w.Db.ChangeTracker.Clear();
        }
    }

    [Fact]
    public async Task Patch_whose_commit_fails_leaves_the_profile_as_it_was_and_a_retry_applies_all_of_it()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova(externalId: "factory-1")), "agent").Id);
        var change = new AgentsController.UpdatePayload(Title: "Changelog Writer", Responsibilities: "Weekly.", Voice: "", ExternalId: "factory-2", Status: "inactive");

        await FailingCommit(w, () => w.Admin().Update(id, change));

        var profile = w.Profiles.All.Single();
        (profile.Title, profile.Responsibilities, profile.Voice, profile.ExternalId)
            .Should().Be(("Release Notes Writer", "Writes release notes.", "bf_emma", "factory-1"));

        var retried = (AgentsController.AgentDto)((ObjectResult)await w.Admin().Update(id, change)).Value!;
        retried.Name.Should().Be("factory-test Nova · Changelog Writer (AI agent)");
        (retried.Title, retried.ExternalId, retried.Status).Should().Be(("Changelog Writer", "factory-2", "inactive"));
    }

    [Fact]
    public async Task Patch_whose_commit_fails_does_not_reserve_an_external_id_for_an_agent_that_had_no_profile()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        w.Profiles.All.Clear();

        await FailingCommit(w, () => w.Admin().Update(id, new(ExternalId: "factory-1", Status: "inactive")));

        w.Profiles.All.Should().NotContain(p => p.ExternalId == "factory-1");
        Status(await w.Admin().Create(Nova(externalId: "factory-1", name: "factory-test Vega"))).Should().Be(200);
    }

    [Fact]
    public async Task A_profile_left_by_a_removed_account_does_not_hold_its_external_id()
    {
        var w = await MakeAsync();
        w.Profiles.All.Add(new AgentProfileDoc { UserId = 80, CompanyId = Co, ExternalId = "factory-1" });

        var res = await w.Admin().Create(Nova(externalId: "factory-1"));

        Status(res).Should().Be(200);
        w.Profiles.All.Where(p => p.ExternalId == "factory-1").Should().ContainSingle().Which.UserId.Should().NotBe(80);
    }

    [Fact]
    public async Task The_integrations_list_survives_an_account_removed_from_the_people_screen()
    {
        var w = await MakeAsync();
        // what removing a service account there leaves behind: its principal, without the account
        w.Db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 90, CompanyId = Co, ClientId = "c90" });
        await w.Db.SaveChangesAsync();
        Status(await w.Integrations().List()).Should().Be(200);
    }

    [Fact]
    public async Task Patch_updates_words_deactivate_refuses_sign_in_and_activate_restores_it()
    {
        var w = await MakeAsync();
        var created = await w.Admin().Create(Nova());
        var secret = Value<string>(created, "secret");
        var agent = Value<AgentsController.AgentDto>(created, "agent");
        var id = long.Parse(agent.Id);
        (await w.Sp.IssueAsync(agent.ClientId, secret, null)).AccessToken.Should().NotBeNull();

        var patched = (AgentsController.AgentDto)((ObjectResult)await w.Admin().Update(id, new(Title: "Changelog Writer", Responsibilities: "Weekly."))).Value!;
        patched.Name.Should().Be("factory-test Nova · Changelog Writer (AI agent)");
        patched.Responsibilities.Should().Be("Weekly.");

        Status(await w.Admin().Update(id, new(Status: "inactive"))).Should().Be(200);
        (await w.Sp.IssueAsync(agent.ClientId, secret, null)).Error.Should().Be("invalid_client");
        Status(await w.Admin().Update(id, new(Status: "active"))).Should().Be(200);
        (await w.Sp.IssueAsync(agent.ClientId, secret, null)).AccessToken.Should().NotBeNull();

        var activity = ((AgentsController.AgentDto)((ObjectResult)await w.Admin().Get(id)).Value!).Activity!;
        activity.Select(a => a.Event).Should().Contain(new[] { "signed_in", "sign_in_refused", "deactivated", "activated", "updated" });
        activity.Single(a => a.Event == "sign_in_refused").Detail.Should().Be("agent deactivated");
    }

    [Fact]
    public async Task A_departed_responsible_person_is_flagged_until_another_is_chosen()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        (await w.Db.Users.FirstAsync(u => u.Id == Tom)).Status = "disabled";
        await w.Db.SaveChangesAsync();
        ((AgentsController.AgentDto)((ObjectResult)await w.Admin().Get(id)).Value!).NeedsResponsible.Should().BeTrue();
        var fixedUp = (AgentsController.AgentDto)((ObjectResult)await w.Admin().Update(id, new(ResponsibleUserId: Admin))).Value!;
        fixedUp.NeedsResponsible.Should().BeFalse();
    }

    [Fact]
    public async Task Integrations_neither_list_create_rename_nor_change_agents()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        var made = await w.Integrations().Create(new("factory-test CI", null, PeopleRole, null));
        var integration = await w.Db.ServicePrincipals.Where(p => p.UserId != id).Select(p => p.UserId).SingleAsync();
        Status(made).Should().Be(200);

        System.Text.Json.JsonSerializer.Serialize(((ObjectResult)await w.Integrations().List()).Value).Should().Contain("factory-test CI").And.NotContain("Nova");
        Status(await w.Integrations().Create(new("Sneaky (AI agent) ", null, PeopleRole, null))).Should().Be(400);
        Status(await w.Integrations().Update(integration, new("Sneaky (ai agent)", null, null, null))).Should().Be(400);
        Status(await w.Integrations().Create(new("factory-test CI 2", null, AgentRole, null))).Should().Be(400);
        Status(await w.Integrations().Update(id, new(null, null, PeopleRole, null))).Should().Be(400);
        Status(await w.Integrations().AddSecret(id, null)).Should().Be(400);
        Status(await w.Integrations().Delete(id)).Should().Be(400);
        var agent = await w.Db.Users.AsNoTracking().FirstAsync(u => u.Id == id);
        (agent.RoleId, agent.Status).Should().Be((AgentRole, "active"));
    }

    [Fact]
    public async Task CollabIQ_offers_active_agents_only_with_who_answers_for_them()
    {
        var w = await MakeAsync();
        await w.Admin().Create(Nova());
        var off = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova(name: "factory-test Off")), "agent").Id);
        await w.Admin().Update(off, new(Status: "inactive"));
        await w.Integrations().Create(new("factory-test CI", null, PeopleRole, null));
        var services = new ServiceCollection().AddSingleton<IAgentProfileStore>(w.Profiles).BuildServiceProvider();
        var chat = new CollabChatService(w.Db, null!, null!, null!, services);

        var offered = System.Text.Json.JsonSerializer.Serialize(await chat.AgentsAsync(Co, default));
        offered.Should().Contain("factory-test Nova").And.Contain("Writes release notes.").And.Contain("Tom Team lead")
            .And.NotContain("factory-test Off").And.NotContain("factory-test CI");
        (await chat.AgentsAsync(99, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_person_cannot_be_given_an_agent_role()
    {
        var w = await MakeAsync();
        var guard = new DirectoryGuard(w.Db, null!);
        var caller = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "products:productsList") }, "test"));
        (await guard.CanAssignRoleAsync(caller, Co, AgentRole)).Should().Contain("only AI agents");
        (await guard.CanAssignRoleAsync(caller, Co, PeopleRole)).Should().BeNull();
    }

    // refusals only: they return before the guard or the graph store is needed
    private static RolesController Roles(World w)
    {
        var scopes = new[] { "roles:roleCreate", "roles:roleUpdate", "users:userUpdate", "products:productsList" };
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) };
        return new RolesController(w.Db, new Ctx(), null!, null!, null!, new DirectoryGuard(w.Db, null!)) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static ValuePulse.Backend.Models.API.Settings.RoleCreatePayload RoleEdit(string name, params string[] scopes) =>
        new() { Name = name, Status = "active", Note = "", Scopes = Scopes(scopes) };

    private static async Task<string> RoleName(World w, long id) => (await w.Db.Roles.AsNoTracking().FirstAsync(r => r.Id == id)).Name;

    [Fact]
    public async Task A_role_people_hold_cannot_be_renamed_into_an_agent_role()
    {
        var w = await MakeAsync();
        var result = (await Roles(w).Update(PeopleRole, RoleEdit("Agent · Analyst", "products:productsList"))).Result!;
        Status(result).Should().Be(403);
        Value<string>(result, "message").Should().Contain("people hold");
        (await RoleName(w, PeopleRole)).Should().Be("Analyst");
    }

    [Fact]
    public async Task An_agent_role_that_agents_hold_cannot_be_renamed_out_of_being_one()
    {
        var w = await MakeAsync();
        w.Db.Users.Add(new UserDB { Id = 50, CompanyId = Co, Name = "factory-test Nova (AI agent)", Email = "factory-test-50@x.local", Status = "active", Kind = "service", RoleId = AgentRole });
        await w.Db.SaveChangesAsync();
        var result = (await Roles(w).Update(AgentRole, RoleEdit("Business", "products:productsList"))).Result!;
        Status(result).Should().Be(403);
        Value<string>(result, "message").Should().Contain("AI agents hold");
        (await RoleName(w, AgentRole)).Should().Be("Agent · Business");
    }

    [Fact]
    public async Task An_agent_role_cannot_be_created_or_edited_with_administration_permissions()
    {
        var w = await MakeAsync();
        var roles = await w.Db.Roles.CountAsync();
        var created = (await Roles(w).Create(RoleEdit("Agent · Boss Two", "users:userUpdate"))).Result!;
        Status(created).Should().Be(403);
        (await w.Db.Roles.CountAsync()).Should().Be(roles);

        var edited = (await Roles(w).Update(AgentRole, RoleEdit("Agent · Business", "users:userUpdate"))).Result!;
        Status(edited).Should().Be(403);
        Value<string>(edited, "message").Should().Contain("can't administer");
        (await w.Db.Roles.AsNoTracking().FirstAsync(r => r.Id == AgentRole)).Scopes!.Keys.Should().BeEquivalentTo("products");
    }

    [Fact]
    public void The_oauth_access_token_drops_admin_permissions_for_an_agent_but_not_for_others()
    {
        var issuer = new AccessTokenIssuer(Microsoft.Extensions.Options.Options.Create(new ValuePulse.Backend.API.Configuration.ApiJwtOptions
        {
            SigningKey = "factory-test-signing-key-0123456789-abcdef", Issuer = "vp", Audience = "vp", AccessTokenExpirationMinutes = 5,
        }));
        var role = new RoleDB { Id = 1, Name = "Agent · Boss", Scopes = Scopes("users:userUpdate", "roles:roleUpdate", "company:companyUpdate", "products:productsList") };
        string[] InToken(UserDB user) => new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
            .ReadJwtToken(issuer.CreateAccessToken(user, role).Token).Claims.Where(c => c.Type == "scope").Select(c => c.Value).ToArray();

        InToken(new UserDB { Id = 7, CompanyId = Co, Name = "Nova (AI agent)", Email = "n@x.local", Kind = "service" })
            .Should().BeEquivalentTo("products:productsList");
        InToken(new UserDB { Id = 8, CompanyId = Co, Name = "factory-test CI", Email = "c@x.local", Kind = "service" })
            .Should().BeEquivalentTo("users:userUpdate", "roles:roleUpdate", "company:companyUpdate", "products:productsList");
    }

    [Theory]
    [InlineData(PeopleRole, null)]        // not an agent role
    [InlineData(BadAgentRole, null)]      // an agent role that manages users
    [InlineData(OtherCoAgentRole, null)]  // another company's role
    [InlineData(RichAgentRole, null)]     // permissions the caller lacks
    [InlineData(null, Bea)]               // deactivated person
    [InlineData(null, Stranger)]          // another company's person
    public async Task Patch_refuses_a_bad_role_or_responsible_person_and_changes_nothing(long? role, long? responsible)
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);

        var res = await w.Admin().Update(id, new(RoleId: role, ResponsibleUserId: responsible, Responsibilities: "Changed.", Status: "inactive"));

        Status(res).Should().Be(400);
        var user = await w.Db.Users.AsNoTracking().FirstAsync(u => u.Id == id);
        (user.RoleId, user.Status).Should().Be((AgentRole, "active"));
        (await w.Db.ServicePrincipals.AsNoTracking().FirstAsync(p => p.UserId == id)).OwnerUserId.Should().Be(Tom);
        w.Profiles.All.Single().Responsibilities.Should().Be("Writes release notes.");
    }

    [Fact]
    public async Task An_agent_holding_more_than_the_caller_through_a_team_or_extra_cannot_be_used_by_them()
    {
        var w = await MakeAsync();
        var created = Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent");
        var id = long.Parse(created.Id);
        w.Extra[id] = new[] { "queries:queryExecute" };

        Status(await w.Admin().AddSecret(id, null)).Should().Be(403);
        Status(await w.Admin().Update(id, new(Responsibilities: "Changed."))).Should().Be(403);
        Status(await w.Admin().RevokeSecret(id, created.Secrets.Single().Id)).Should().Be(403);
        Status(await w.Admin().SetAvatar(id, new(null))).Should().Be(403);
        Status(await w.Admin().RemoveAvatar(id)).Should().Be(403);
        (await w.Db.ServicePrincipalSecrets.CountAsync(s => s.RevokedAt == null)).Should().Be(1);
        ((AgentsController.AgentDto)((ObjectResult)await w.Admin().Get(id)).Value!).ExtraAreas.Should().ContainSingle();

        Status(await w.Agents("roles:roleUpdate", "users:usersList", "products:productsList", "queries:queryExecute").AddSecret(id, null)).Should().Be(200);
    }

    [Fact]
    public async Task Patch_clears_voice_and_external_id_and_refuses_one_another_agent_holds()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova(externalId: "factory-1")), "agent").Id);
        var other = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova(externalId: "factory-2", name: "factory-test Vega")), "agent").Id);

        Status(await w.Admin().Update(other, new(ExternalId: "factory-1"))).Should().Be(409);

        var cleared = (AgentsController.AgentDto)((ObjectResult)await w.Admin().Update(id, new(ExternalId: "", Voice: ""))).Value!;
        cleared.ExternalId.Should().BeNull();
        cleared.Voice.Should().BeNull();
        Value<List<AgentsController.AgentDto>>(await w.Admin().List("factory-1"), "agents").Should().BeEmpty();
        Status(await w.Admin().Update(other, new(ExternalId: "factory-1"))).Should().Be(200);
    }

    [Fact]
    public async Task An_agent_cannot_be_given_extra_permissions_on_the_people_endpoint()
    {
        var w = await MakeAsync();
        var id = long.Parse(Value<AgentsController.AgentDto>(await w.Admin().Create(Nova()), "agent").Id);
        var users = new UsersController(w.Db, new Ctx(), null!, null!, null!, null!);
        users.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                // Holds everything the agent's role allows, so only the agent guard can refuse.
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { "users:userUpdate", "roles:roleMemberCreate", "products:productsList" }.Select(s => new Claim("scope", s)), "test")),
            },
        };

        var res = await users.PutAccess(id, new UsersController.AccessUpdatePayload { Added = new() { "products:productsList" } }, null!);

        Status(res).Should().Be(403);
        Value<string>(res, "message").Should().Be("An AI agent has only what its agent role allows.");
    }

    [Fact]
    public void An_agents_token_never_carries_admin_user_or_role_permissions_even_if_granted()
    {
        var role = new RoleDB { Id = 1, Name = "Agent · Boss", Scopes = Scopes("roles:roleUpdate", "products:productsList") };
        var extras = Scopes("users:userUpdate", "company:companyUpdate", "workiq:workiqPage");
        var agent = new UserDB { Id = 7, CompanyId = Co, Name = "Nova (AI agent)", Email = "n@x.local", Kind = "service" };
        var person = new UserDB { Id = 8, CompanyId = Co, Name = "Admin", Email = "a@x.local", Kind = "person" };

        ApplicationSessionPrincipalFactory.Create(agent, role, extras).FindAll("scope").Select(c => c.Value)
            .Should().BeEquivalentTo("products:productsList", "workiq:workiqPage");
        ApplicationSessionPrincipalFactory.Create(person, role, extras).FindAll("scope").Should().HaveCount(5);
    }
}
