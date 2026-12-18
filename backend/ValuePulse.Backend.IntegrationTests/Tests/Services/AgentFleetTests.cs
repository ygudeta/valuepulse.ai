using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Running a fleet of agents: pause, resume, retire, responsible person, manager, budget and audit.</summary>
public class AgentFleetTests
{
    private const long Co = 10, Admin = 1, Tom = 2, Ana = 3, Stranger = 4;
    private const long AdminRole = 1, AgentRole = 2, PeopleRole = 3;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; } = Admin;
        public long CompanyId { get; init; } = Co;
        public long RoleId { get; init; } = AdminRole;
    }

    private sealed class Profiles : IAgentProfileStore
    {
        private readonly Dictionary<long, AgentProfileDoc> _all = new();
        private static AgentProfileDoc Copy(AgentProfileDoc p) =>
            System.Text.Json.JsonSerializer.Deserialize<AgentProfileDoc>(System.Text.Json.JsonSerializer.Serialize(p))!;
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(_all.Values.Where(p => p.CompanyId == companyId).Select(Copy).ToDictionary(p => p.UserId));
        public Task SaveAsync(AgentProfileDoc profile)
        {
            _all[profile.UserId] = Copy(profile);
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

    private sealed class RoleAccess : IAgentAccess
    {
        private readonly AppDbContext _db;
        public RoleAccess(AppDbContext db) => _db = db;
        public async Task<Dictionary<string, List<string>>> ScopesAsync(long userId)
        {
            var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
            return (await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId))?.Scopes ?? new();
        }
    }

    private sealed class Tokens : IAccessTokenIssuer
    {
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role) => ("t", 60);
        public (string Token, int ExpiresInSeconds) CreateAccessToken(UserDB user, RoleDB? role, IEnumerable<Claim> extra) => ("t", 60);
    }

    private sealed record Hired(long Id, string ClientId, string Secret);

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public required ServicePrincipalService Sp { get; init; }
        public required MemoryAudit Audit { get; init; }
        public Profiles Profiles { get; } = new();

        public AgentsController Agents(long company, params string[] scopes)
        {
            var c = new AgentsController(Db, Sp, new Ctx { CompanyId = company }, Audit, Profiles, new RoleAccess(Db));
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) };
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("vp.test");
            c.ControllerContext = new ControllerContext { HttpContext = http };
            return c;
        }
        public AgentsController Boss() => Agents(Co, "roles:roleUpdate", "users:usersList", "products:productsList");

        public async Task<Hired> HireAsync(string name, long responsible = Tom, long? manager = null, decimal? budget = null)
        {
            var r = await Boss().Create(new AgentsController.CreatePayload(name, "Tester", AgentRole, responsible, ManagerId: manager, DailyBudgetUsd: budget));
            Status(r).Should().Be(200);
            var agent = Value<AgentsController.AgentDto>(r, "agent");
            return new Hired(long.Parse(agent.Id), agent.ClientId, Value<string>(r, "secret"));
        }
        public async Task<AgentsController.AgentDto> ReadAsync(long id) =>
            (AgentsController.AgentDto)((OkObjectResult)await Boss().Get(id)).Value!;
        public async Task<bool> GetsTokenAsync(Hired a) => (await Sp.IssueAsync(a.ClientId, a.Secret, null)).AccessToken != null;
    }

    private static T Value<T>(IActionResult r, string property) => (T)((ObjectResult)r).Value!.GetType().GetProperty(property)!.GetValue(((ObjectResult)r).Value)!;
    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static string Message(IActionResult r) => Value<string>(r, "message");

    private static async Task<World> MakeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        void Role(long id, string name, params string[] scopes) => db.Roles.Add(new RoleDB
        {
            Id = id, CompanyId = Co, Name = name, Status = "active", Note = "",
            Scopes = scopes.Select(k => k.Split(':')).GroupBy(k => k[0]).ToDictionary(g => g.Key, g => g.Select(k => k[1]).ToList()),
        });
        Role(AdminRole, "Superadmin", "roles:roleUpdate");
        Role(AgentRole, "Agent · Quality", "products:productsList");
        Role(PeopleRole, "Analyst", "products:productsList");
        void Person(long id, string name, long co = Co) =>
            db.Users.Add(new UserDB { Id = id, CompanyId = co, Name = name, Email = $"factory-test-{id}@x.local", Status = "active", Kind = "person", RoleId = PeopleRole });
        Person(Admin, "Admin");
        Person(Tom, "Tom Team lead");
        Person(Ana, "Ana Analyst");
        Person(Stranger, "Stranger", 99);
        await db.SaveChangesAsync();
        var audit = new MemoryAudit(db);
        return new World { Db = db, Audit = audit, Sp = new ServicePrincipalService(db, new MemoryCache(new MemoryCacheOptions()), new Tokens(), audit) };
    }

    [Fact]
    public async Task Pause_refuses_new_tokens_and_resume_allows_them_again()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test Pim");
        (await w.ReadAsync(a.Id)).LastUsedAt.Should().BeNull();
        (await w.GetsTokenAsync(a)).Should().BeTrue();
        (await w.ReadAsync(a.Id)).LastUsedAt.Should().NotBeNull();

        Status(await w.Boss().Pause(a.Id)).Should().Be(200);
        (await w.GetsTokenAsync(a)).Should().BeFalse();
        // a token issued before the pause is checked against this on its next request: no principal, so it is refused
        var services = new ServiceCollection().AddSingleton(w.Db).BuildServiceProvider();
        (await CurrentPrincipalCache.GetAsync(a.Id, services)).Should().BeNull();
        Status(await w.Boss().Resume(a.Id)).Should().Be(200);
        (await w.GetsTokenAsync(a)).Should().BeTrue();
    }

    [Fact]
    public async Task Retiring_is_permanent_revokes_secrets_and_moves_reports_up()
    {
        var w = await MakeAsync();
        var lead = await w.HireAsync("factory-test Lead", manager: Ana);
        var report = await w.HireAsync("factory-test Report", manager: lead.Id);

        Status(await w.Boss().Retire(lead.Id)).Should().Be(200);

        var retired = await w.ReadAsync(lead.Id);
        retired.Status.Should().Be("retired");
        retired.Secrets.Should().OnlyContain(s => s.State == "revoked");
        (await w.GetsTokenAsync(lead)).Should().BeFalse();
        Status(await w.Boss().Resume(lead.Id)).Should().Be(400);
        Status(await w.Boss().Update(lead.Id, new(Status: "active"))).Should().Be(400);
        Status(await w.Boss().AddSecret(lead.Id, null)).Should().Be(400);
        (await w.ReadAsync(report.Id)).ManagerId.Should().Be(Ana.ToString());
    }

    [Fact]
    public async Task Deactivating_the_responsible_person_pauses_the_agent_until_someone_resumes_it()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test Orla");
        var tom = await w.Db.Users.FirstAsync(u => u.Id == Tom);

        tom.Status = "disabled";
        await w.Db.SaveChangesAsync();

        (await w.GetsTokenAsync(a)).Should().BeFalse();
        var paused = await w.ReadAsync(a.Id);
        paused.Status.Should().Be("inactive");
        paused.PausedReason.Should().Be("responsible_inactive");
        Status(await w.Boss().Resume(a.Id)).Should().Be(400);

        // coming back doesn't restart it by itself: someone resumes it
        tom.Status = "active";
        await w.Db.SaveChangesAsync();
        (await w.GetsTokenAsync(a)).Should().BeFalse();

        Status(await w.Boss().Update(a.Id, new(ResponsibleUserId: Ana))).Should().Be(200);
        Status(await w.Boss().Resume(a.Id)).Should().Be(200);
        (await w.GetsTokenAsync(a)).Should().BeTrue();
    }

    [Fact]
    public async Task The_department_is_one_of_the_companys_own()
    {
        var w = await MakeAsync();
        w.Db.Companies.Add(new CompanyDB
        {
            Id = Co, Name = "factory-test Co", Address = "", Email = "", Note = "", Phone = "", Status = "active",
            Departments = new() { new() { Id = "qa", Name = "Quality" } },
        });
        await w.Db.SaveChangesAsync();
        var a = await w.HireAsync("factory-test Dept");

        Status(await w.Boss().Update(a.Id, new(DepartmentId: "nope"))).Should().Be(400);
        Status(await w.Boss().Update(a.Id, new(DepartmentId: "qa"))).Should().Be(200);
        (await w.ReadAsync(a.Id)).Department.Should().Be("Quality");
        Status(await w.Boss().Update(a.Id, new(DepartmentId: ""))).Should().Be(200);
        (await w.ReadAsync(a.Id)).Department.Should().BeNull();
    }

    [Fact]
    public async Task A_manager_loop_is_refused()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test A");
        var b = await w.HireAsync("factory-test B", manager: a.Id);
        var c = await w.HireAsync("factory-test C", manager: b.Id);

        var loop = await w.Boss().Update(a.Id, new(ManagerId: c.Id));
        Status(loop).Should().Be(400);
        Message(loop).Should().Contain("loop");
        Status(await w.Boss().Update(a.Id, new(ManagerId: a.Id))).Should().Be(400);
        Status(await w.Boss().Update(a.Id, new(ManagerId: Stranger))).Should().Be(400);
    }

    [Fact]
    public async Task Hire_budget_responsible_pause_and_retire_are_audited_with_who_did_it()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test Audit", budget: 5);
        await w.Boss().Update(a.Id, new(DailyBudgetUsd: 7, ResponsibleUserId: Ana));
        await w.Boss().Pause(a.Id);
        await w.Boss().Resume(a.Id);
        await w.Boss().Retire(a.Id);

        var rows = await w.Db.AccessEvents.Where(e => e.ResourceId == a.Id.ToString()).ToListAsync();
        rows.Select(r => r.Action).Should().Contain(new[] { "agent.hire", "agent.budget", "agent.responsible", "agent.pause", "agent.resume", "agent.retire" });
        rows.Where(r => r.Action.StartsWith("agent.")).Should().OnlyContain(r => r.UserId == Admin);
    }

    [Fact]
    public async Task Hiring_into_a_role_you_do_not_hold_names_what_is_missing_and_creates_nothing()
    {
        var w = await MakeAsync();
        var r = await w.Agents(Co, "roles:roleUpdate").Create(new("factory-test Esc", "Tester", AgentRole, Tom));
        Status(r).Should().Be(400);
        Message(r).Should().Contain("products:productsList");
        (await w.Db.Users.CountAsync(u => u.Kind == "service")).Should().Be(0);
    }

    [Fact]
    public async Task Someone_without_the_right_is_refused_and_another_company_finds_nothing()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test Hidden");
        var bea = w.Agents(Co, "products:productsList");
        foreach (var r in new[] { await bea.List(), await bea.OrgChart(), await bea.Retire(a.Id), await bea.Pause(a.Id), await bea.Resume(a.Id) })
            Status(r).Should().Be(403);

        var other = w.Agents(99, "roles:roleUpdate", "users:usersList");
        foreach (var r in new[] { await other.Get(a.Id), await other.Retire(a.Id), await other.Pause(a.Id) })
            Status(r).Should().Be(404);
    }

    [Theory]
    [InlineData(10, 7.9, "ok")]
    [InlineData(10, 8, "warning")]
    [InlineData(10, 10, "reached")]
    [InlineData(0, 0, "reached")]
    public void Budget_warns_at_80_percent_and_stops_at_100(double budget, double used, string state) =>
        AgentSpend.State((decimal)budget, (decimal)used).Should().Be(state);

    [Fact]
    public async Task At_the_daily_budget_the_agents_AI_request_is_refused_and_a_persons_is_not()
    {
        var w = await MakeAsync();
        var a = await w.HireAsync("factory-test Spender", budget: 2);
        var spend = new AgentSpend(w.Db, w.Profiles);
        void Use(long user, decimal cost, DateTime at) =>
            w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Co, UserId = user, EstimatedTotalCost = cost, CreatedAt = at });
        Use(a.Id, 5, DateTime.UtcNow.Date.AddMinutes(-1)); // yesterday doesn't count against today
        Use(a.Id, 1.5m, DateTime.UtcNow);
        Use(Tom, 50, DateTime.UtcNow);
        await w.Db.SaveChangesAsync();
        await spend.EnsureWithinBudgetAsync(a.Id);

        Use(a.Id, 0.5m, DateTime.UtcNow);
        await w.Db.SaveChangesAsync();

        var refused = () => spend.EnsureWithinBudgetAsync(a.Id);
        (await refused.Should().ThrowAsync<AiBudgetExceededException>()).Which.Message.Should().Contain("$2.00");
        await spend.EnsureWithinBudgetAsync(Tom);
        (await w.ReadAsync(a.Id)).BudgetState.Should().Be("reached");
    }
}
