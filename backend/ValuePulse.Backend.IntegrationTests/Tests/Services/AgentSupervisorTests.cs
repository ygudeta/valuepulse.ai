using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// An AI agent's supervisor is set on Access management → Agents (Integrations refuses every change to an agent).
/// </summary>
public class AgentSupervisorTests
{
    private const long Co = 10, Admin = 1, Tom = 2, Bea = 3, Stranger = 4, Robot = 5;
    private const long AdminRole = 1, AgentRole = 2, PeopleRole = 4;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Admin;
        public long CompanyId => Co;
        public long RoleId => AdminRole;
    }

    private sealed class Profiles : IAgentProfileStore
    {
        private readonly Dictionary<long, AgentProfileDoc> _all = new();
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(_all.Values.Where(p => p.CompanyId == companyId).ToDictionary(p => p.UserId));
        public Task SaveAsync(AgentProfileDoc profile)
        {
            _all[profile.UserId] = profile;
            return Task.CompletedTask;
        }
    }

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

    private sealed class NoExtraAccess : IAgentAccess
    {
        public Task<Dictionary<string, List<string>>> ScopesAsync(long userId) => Task.FromResult(new Dictionary<string, List<string>>());
    }

    private sealed class Tokens : IAccessTokenIssuer
    {
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role) => ("t", 60);
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role, IEnumerable<Claim> extra) => ("t", 60);
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private async Task<AgentsController> ControllerAsync()
    {
        if (!await _db.Roles.AnyAsync())
        {
            void Role(long id, string name) => _db.Roles.Add(new RoleDB { Id = id, CompanyId = Co, Name = name, Status = "active", Note = "", Scopes = new() });
            Role(AdminRole, "Superadmin");
            Role(AgentRole, "Agent · Business");
            Role(PeopleRole, "Analyst");
            void User(long id, string name, long co = Co, string status = "active", string kind = "person") =>
                _db.Users.Add(new UserDB { Id = id, CompanyId = co, Name = name, Email = $"factory-test-{id}@x.local", Status = status, Kind = kind, RoleId = PeopleRole });
            User(Admin, "Admin");
            User(Tom, "Tom Team lead");
            User(Bea, "Bea Business", status: "disabled");
            User(Stranger, "Stranger", co: 99);
            User(Robot, "factory-test robot", kind: "service");
            await _db.SaveChangesAsync();
        }
        var audit = new MemoryAudit(_db);
        var sp = new ServicePrincipalService(_db, new MemoryCache(new MemoryCacheOptions()), new Tokens(), audit);
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test")) };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("vp.test");
        return new AgentsController(_db, sp, new Ctx(), audit, new Profiles(), new NoExtraAccess()) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static AgentsController.CreatePayload Nova(long? supervisor = null) =>
        new("factory-test Nova", "Release Notes Writer", AgentRole, Admin, SupervisorUserId: supervisor);

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static AgentsController.AgentDto Created(IActionResult r) =>
        (AgentsController.AgentDto)((ObjectResult)r).Value!.GetType().GetProperty("agent")!.GetValue(((ObjectResult)r).Value)!;
    private static AgentsController.AgentDto Dto(IActionResult r) => (AgentsController.AgentDto)((ObjectResult)r).Value!;
    private async Task<long?> StoredAsync(long agentId) => (await _db.ServicePrincipals.AsNoTracking().SingleAsync(p => p.UserId == agentId)).SupervisorUserId;

    [Fact]
    public async Task An_agent_gets_changes_and_loses_its_supervisor_and_each_change_is_audited()
    {
        var c = await ControllerAsync();
        var id = long.Parse(Created(await c.Create(Nova())).Id);
        (await StoredAsync(id)).Should().BeNull();

        var set = await c.Update(id, new(SupervisorUserId: Tom));
        Status(set).Should().Be(200);
        Dto(set).Supervisor!.Name.Should().Be("Tom Team lead");
        (await StoredAsync(id)).Should().Be(Tom);

        // saving something else leaves it alone
        await c.Update(id, new(Responsibilities: "Weekly notes."));
        (await StoredAsync(id)).Should().Be(Tom);

        var cleared = await c.Update(id, new(SupervisorUserId: 0));
        Dto(cleared).Supervisor.Should().BeNull();
        (await StoredAsync(id)).Should().BeNull();

        var details = await _db.AccessEvents.AsNoTracking().Where(e => e.Action == "agent.update" && e.Detail != null)
            .OrderBy(e => e.Id).Select(e => e.Detail).ToListAsync();
        details.Should().Equal($"supervisor {Tom}", "supervisor none");
    }

    [Fact]
    public async Task A_supervisor_can_be_chosen_when_the_agent_is_created()
    {
        var c = await ControllerAsync();
        var created = Created(await c.Create(Nova(Tom)));
        created.Supervisor!.Id.Should().Be(Tom.ToString());
        (await StoredAsync(long.Parse(created.Id))).Should().Be(Tom);
    }

    [Theory]
    [InlineData(Bea)]      // deactivated
    [InlineData(Stranger)] // another company
    [InlineData(Robot)]    // not a person
    [InlineData(999L)]     // nobody
    public async Task Only_an_active_person_of_the_company_can_supervise(long who)
    {
        var c = await ControllerAsync();
        var refused = await c.Create(Nova(who));
        Status(refused).Should().Be(400);
        (await _db.ServicePrincipals.CountAsync()).Should().Be(0);

        var id = long.Parse(Created(await c.Create(Nova(Tom))).Id);
        Status(await c.Update(id, new(SupervisorUserId: who, Status: "inactive"))).Should().Be(400);
        (await StoredAsync(id)).Should().Be(Tom);
        (await _db.Users.AsNoTracking().SingleAsync(u => u.Id == id)).Status.Should().Be("active");
    }

    [Fact]
    public async Task A_supervisor_who_has_since_been_deactivated_does_not_block_other_edits()
    {
        var c = await ControllerAsync();
        var id = long.Parse(Created(await c.Create(Nova(Tom))).Id);
        (await _db.Users.SingleAsync(u => u.Id == Tom)).Status = "disabled";
        await _db.SaveChangesAsync();

        var res = await c.Update(id, new(Responsibilities: "Weekly notes.", SupervisorUserId: Tom));
        Status(res).Should().Be(200);
        Dto(res).Supervisor!.Active.Should().BeFalse();
        (await StoredAsync(id)).Should().Be(Tom);
    }
}
