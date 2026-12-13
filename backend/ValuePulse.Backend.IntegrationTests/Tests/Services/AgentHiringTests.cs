using System.Security.Claims;
using System.Text.Json;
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
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Hiring from the catalog, the import and the company limits, on made-up organization files.</summary>
public class AgentHiringTests
{
    private const long Co = 10, Admin = 1, Robot = 2;
    private static readonly string[] Full =
        { "roles:roleUpdate", "users:usersList", "workiq:workiqAccess", "workiq:workiqFileCreate", "workiq:workiqFileShare", "collabiq:collabAccess" };

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    private sealed class Profiles : IAgentProfileStore
    {
        private readonly Dictionary<long, AgentProfileDoc> _all = new();
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(_all.Values.Where(p => p.CompanyId == companyId).ToDictionary(p => p.UserId, p => p.Copy()));
        public Task SaveAsync(AgentProfileDoc profile) { _all[profile.UserId] = profile.Copy(); return Task.CompletedTask; }
    }

    private sealed class Hiring : IAgentHiringStore
    {
        public CompanyAgentLimits Limits = CompanyAgentLimits.None;
        public readonly List<CatalogRole> Own = new();
        public Task<List<CatalogRole>> RolesAsync(long companyId) => Task.FromResult(Own.ToList());
        public Task SaveRoleAsync(long companyId, CatalogRole role) { Own.RemoveAll(r => r.Key == role.Key); Own.Add(role); return Task.CompletedTask; }
        public Task DeleteRoleAsync(long companyId, string key) { Own.RemoveAll(r => r.Key == key); return Task.CompletedTask; }
        public Task<CompanyAgentLimits> LimitsAsync(long companyId) => Task.FromResult(Limits);
        public Task SaveLimitsAsync(long companyId, CompanyAgentLimits limits) { Limits = limits; return Task.CompletedTask; }
    }

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class Access : IAgentAccess
    {
        private readonly AppDbContext _db;
        public Access(AppDbContext db) => _db = db;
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

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly Profiles Profiles = new();
        public readonly Hiring Hiring = new();

        public AgentsController Agents(long as_ = Admin, string[]? scopes = null)
        {
            var audit = new Audit(Db);
            var c = new AgentsController(Db, new ServicePrincipalService(Db, new MemoryCache(new MemoryCacheOptions()), new Tokens(), audit),
                new Ctx { UserId = as_ }, audit, Profiles, new Access(Db), spend: new AgentSpend(Db, Profiles, hiring: Hiring), hiring: Hiring);
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity((scopes ?? Full).Select(s => new Claim("scope", s)), "test")) };
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("vp.test");
            c.ControllerContext = new ControllerContext { HttpContext = http };
            return c;
        }

        public Task<int> AgentCountAsync() => AgentRules.Agents(Db, Co).CountAsync();
    }

    private static async Task<World> MakeAsync()
    {
        var w = new World();
        w.Db.Users.Add(new UserDB { Id = Admin, CompanyId = Co, Name = "factory-test Admin", Email = "factory-test-1@x.local", Status = "active", Kind = "person" });
        w.Db.Users.Add(new UserDB { Id = Robot, CompanyId = Co, Name = "factory-test integration", Email = "factory-test-2@x.local", Status = "active", Kind = "service" });
        await w.Db.SaveChangesAsync();
        return w;
    }

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static AgentsController.CreatePayload FromCatalog(string name, string key) =>
        new(name, "Tester", 0, Admin, CatalogKey: key);

    private const string Org = """
| Bot | Expertise |
|---|---|
| **eng-guard** | auth, MFA, OAuth/OIDC, tenant isolation (rows, keys) |

| Bot | Owns |
|---|---|
| eng-guard | access reviews and the audit trail |

| Bot | Title | Work | Starts work from |
|---|---|---|---|
| eng-guard | + Latency optimizer | keeps pages fast | a slow page report |

| Bot | Owns |
|---|---|
| nobody-here | an orphan row |

| Dept | Responsible for | Can | Cannot |
|---|---|---|---|
| Engineering | shipping code | open pull requests, run tests | merge to main |
| Finance | budgets | report spend | pay anyone |
""";

    private static AgentsController.ImportPayload Bundle(bool dryRun = false, string title = "Staff Engineer, Identity & Security") => new(
        new List<AgentsController.ImportBot>
        {
            new("manager", "Lead", "Factory Manager", "Agent · Operations"),
            new("eng-guard", "Guard", title, "Agent · Engineering"),
        }, Org, JsonSerializer.SerializeToElement(new { identity = new { pm = "manager", builder = "eng-guard", qa = new[] { "eng-guard" } } }), dryRun);

    [Fact]
    public async Task A_service_account_with_role_management_cannot_change_the_fleet()
    {
        var w = await MakeAsync();

        Status(await w.Agents(Robot).Create(FromCatalog("factory-test Pim", "qa-engineer"))).Should().Be(403);
        Status(await w.Agents(Robot).Import(Bundle(dryRun: true))).Should().Be(403);

        (await w.AgentCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Hiring_from_the_catalog_makes_a_least_privilege_team_role_and_copies_the_skills()
    {
        var w = await MakeAsync();

        var hired = await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));

        Status(hired).Should().Be(200);
        var role = await w.Db.Roles.SingleAsync();
        role.Name.Should().Be("Agent · Quality");
        AgentRules.Forbidden(role.Scopes).Should().BeEmpty();
        var profile = (await w.Profiles.ForCompanyAsync(Co)).Values.Single();
        profile.Skills!.Seniority.Should().Be("Staff");
        profile.Skills.Skills.Should().Contain(new AgentSkill("test strategy and quality planning", "Expert"));
        profile.Charter.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task The_built_in_catalog_has_the_23_roles_of_the_spec()
    {
        AgentCatalog.BuiltIn.Should().HaveCount(23);
        AgentCatalog.BuiltIn.Should().OnlyContain(r => r.Skills.Skills.Count > 3 && r.Skills.Limits.Cannot.Count > 0 && r.DailyBudgetUsd > 0);
        AgentCatalog.BuiltIn.Single(r => r.Key == "accountant").Skills.Skills.Select(s => s.Name).Should().Contain("accounting standards (US GAAP; IFRS by country)");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task At_the_agent_limit_hiring_is_refused_and_names_the_limit()
    {
        var w = await MakeAsync();
        w.Hiring.Limits = new(0, null);

        var refused = await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));

        Status(refused).Should().Be(409);
        Body(refused).GetProperty("message").GetString().Should().Contain("limit of 0");
        (await w.AgentCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task At_the_monthly_company_limit_agents_are_refused_and_people_are_not()
    {
        var w = await MakeAsync();
        await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));
        var agent = await AgentRules.Agents(w.Db, Co).SingleAsync();
        w.Hiring.Limits = new(null, 0);
        var spend = new AgentSpend(w.Db, w.Profiles, hiring: w.Hiring);

        (await ((Func<Task>)(() => spend.EnsureWithinBudgetAsync(agent.Id))).Should().ThrowAsync<AiBudgetExceededException>())
            .WithMessage("Monthly agent spend limit*");
        await spend.EnsureWithinBudgetAsync(Admin);
    }

    [Fact]
    public async Task A_statement_has_one_row_per_agent_with_that_months_recorded_cost()
    {
        var w = await MakeAsync();
        await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));
        var agent = await AgentRules.Agents(w.Db, Co).SingleAsync();
        var month = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (user, at, cost) in new[] { (agent.Id, month.AddHours(1), 2m), (agent.Id, month.AddDays(-1), 7m), (Admin, month.AddHours(1), 9m) })
            w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Co, UserId = user, CreatedAt = at, EstimatedTotalCost = cost });
        await w.Db.SaveChangesAsync();

        var rows = await new AgentSpend(w.Db, w.Profiles).StatementAsync(Co, month);

        rows.Should().Equal(new AgentSpend.StatementRow(agent.Name, 1, 2m));
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("role")]
    [InlineData("suffix")]
    public async Task Import_is_refused_for_each_sign_of_an_agent_on_its_own(string sign)
    {
        var w = await MakeAsync();
        var me = new UserDB { Id = 3, CompanyId = Co, Name = "factory-test Sam", Email = "factory-test-3@x.local", Status = "active", Kind = "person" };
        if (sign == "suffix") me.Name += " (AI agent)";
        if (sign == "role")
        {
            w.Db.Roles.Add(new RoleDB { Id = 50, CompanyId = Co, Name = "Agent · Quality", Status = "active", Note = "", Scopes = new() });
            me.RoleId = 50;
        }
        w.Db.Users.Add(me);
        await w.Db.SaveChangesAsync();
        if (sign == "profile") await w.Profiles.SaveAsync(new AgentProfileDoc { UserId = 3, CompanyId = Co });

        Status(await w.Agents(3).Import(Bundle(dryRun: true))).Should().Be(403);
        Status(await w.Agents(3).Import(Bundle())).Should().Be(403);

        (await w.Db.ServicePrincipals.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Import_will_not_attach_to_an_account_holding_more_than_the_importer()
    {
        var w = await MakeAsync();
        w.Db.Roles.Add(new RoleDB { Id = 60, CompanyId = Co, Name = "Loader", Status = "active", Note = "", Scopes = new() { ["products"] = new() { "productsList" } } });
        w.Db.Users.Add(new UserDB { Id = 4, CompanyId = Co, Name = "Guard · Staff Engineer, Identity & Security (AI agent)", Email = "factory-test-4@x.local", Status = "active", Kind = "service", RoleId = 60 });
        await w.Db.SaveChangesAsync();

        foreach (var dryRun in new[] { true, false })
        {
            var refused = await w.Agents().Import(Bundle(dryRun));
            Status(refused).Should().Be(403);
            Body(refused).GetProperty("message").GetString().Should().Contain("permissions you don't have");
        }

        (await w.Profiles.ForCompanyAsync(Co)).Should().BeEmpty();
        (await w.Db.Users.SingleAsync(u => u.Id == 4)).RoleId.Should().Be(60);
    }

    [Fact]
    public async Task Import_refuses_ambiguous_matches_instead_of_taking_over_another_bots_account()
    {
        var w = await MakeAsync();
        Status(await w.Agents().Import(Bundle())).Should().Be(200);
        var before = (await w.Profiles.ForCompanyAsync(Co)).Values.Select(p => (p.UserId, p.ExternalId)).ToList();
        var guardId = before.Single(p => p.ExternalId == "eng-guard").UserId;
        var guardName = (await w.Db.Users.SingleAsync(u => u.Id == guardId)).Name;

        // a renamed bot id whose name and title match an account already linked to eng-guard
        var renamed = Bundle() with { Bots = new List<AgentsController.ImportBot>
        {
            new("manager", "Lead", "Factory Manager", "Agent · Operations"),
            new("eng-guard-2", "Guard", "Staff Engineer, Identity & Security", "Agent · Engineering"),
        } };
        var taken = await w.Agents().Import(renamed);
        Status(taken).Should().Be(409);
        Body(taken).GetProperty("message").GetString().Should().Contain("already linked to eng-guard");

        // the same bot listed twice (refused by the payload check, before matching)
        var twice = Bundle() with { Bots = new List<AgentsController.ImportBot>
        {
            new("manager", "Lead", "Factory Manager", "Agent · Operations"),
            new("manager", "Lead", "Factory Manager", "Agent · Operations"),
        } };
        Status(await w.Agents().Import(twice)).Should().BeOneOf(400, 409);

        // nothing moved: same accounts, same links, no new accounts
        (await w.Profiles.ForCompanyAsync(Co)).Values.Select(p => (p.UserId, p.ExternalId)).Should().BeEquivalentTo(before);
        (await w.Db.Users.CountAsync(u => u.Name == guardName)).Should().Be(1);
    }

    [Fact]
    public async Task Import_keeps_the_sources_is_idempotent_and_keeps_admin_edits()
    {
        var w = await MakeAsync();

        var first = Body(await w.Agents().Import(Bundle()));
        first.GetProperty("newAccounts").GetInt32().Should().Be(2);
        first.GetProperty("unmatchedRows").EnumerateArray().Select(r => r.GetString()).Should().ContainSingle(r => r!.Contains("an orphan row"));
        var profiles = await w.Profiles.ForCompanyAsync(Co);
        var guard = profiles.Values.Single(p => p.ExternalId == "eng-guard");
        guard.Skills!.Seniority.Should().Be("Staff");
        guard.Skills.Expertise.Should().Equal("auth", "MFA", "OAuth/OIDC", "tenant isolation (rows, keys)");
        guard.Skills.Owns.Should().Be("access reviews and the audit trail");
        guard.Skills.AlsoResponsibleFor.Should().Equal(new AgentSideRole("Latency optimizer", "keeps pages fast", "a slow page report"));
        guard.Skills.Areas.Select(a => a.Part).Should().BeEquivalentTo("builder", "QA");
        guard.ManagerId.Should().Be(profiles.Values.Single(p => p.ExternalId == "manager").UserId);
        (await w.Db.ServicePrincipalSecrets.CountAsync()).Should().Be(0);

        Body(await w.Agents().Import(Bundle())).GetProperty("changes").GetInt32().Should().Be(0);

        guard.Skills.WorkingStyle = "edited by an admin";
        guard.DailyBudgetUsd = 3;
        await w.Profiles.SaveAsync(guard);
        var again = Body(await w.Agents().Import(Bundle(title: "Principal Engineer, Identity")));
        again.GetProperty("changes").GetInt32().Should().Be(1);
        again.GetProperty("newAccounts").GetInt32().Should().Be(0);
        again.GetRawText().Should().Contain("skills: kept the value edited here");
        again.GetRawText().Should().Contain("budget: kept the value edited here");
        var kept = (await w.Profiles.ForCompanyAsync(Co))[guard.UserId];
        kept.Title.Should().Be("Principal Engineer, Identity");
        kept.Skills!.WorkingStyle.Should().Be("edited by an admin");
        kept.DailyBudgetUsd.Should().Be(3);
    }

    [Fact]
    public async Task Import_gives_department_rows_to_their_bots_reports_the_rest_and_shows_the_charter()
    {
        var w = await MakeAsync();
        var bundle = Bundle();
        bundle.Bots![1] = bundle.Bots[1] with { Charter = "Guards identity.", TrendTopics = JsonSerializer.SerializeToElement(new[] { "passkeys" }) };

        var result = Body(await w.Agents().Import(bundle));

        var guard = (await w.Profiles.ForCompanyAsync(Co)).Values.Single(p => p.ExternalId == "eng-guard");
        guard.Skills!.Limits.ResponsibleFor.Should().Be("shipping code");
        guard.Skills.Limits.Can.Should().Equal("open pull requests", "run tests");
        guard.Skills.Limits.Cannot.Should().Equal("merge to main");
        guard.Source["ORG.md"].Should().Contain("shipping code");
        var unmatched = result.GetProperty("unmatchedRows").EnumerateArray().Select(r => r.GetString()).ToList();
        unmatched.Should().Contain(r => r!.Contains("pay anyone"));
        unmatched.Should().NotContain(r => r!.Contains("shipping code"));
        var about = Body(await w.Agents().Get(guard.UserId)).GetProperty("about");
        about.GetProperty("charter").GetString().Should().Be("Guards identity.");
        about.GetProperty("trendTopics").EnumerateArray().Select(v => v.GetString()).Should().Equal("passkeys");
    }

    [Fact]
    public async Task Import_without_a_needed_permission_or_over_the_limit_writes_nothing()
    {
        var w = await MakeAsync();

        Status(await w.Agents(scopes: new[] { "roles:roleUpdate" }).Import(Bundle(dryRun: true))).Should().Be(403);
        Status(await w.Agents(scopes: new[] { "roles:roleUpdate" }).Import(Bundle())).Should().Be(403);
        w.Hiring.Limits = new(1, null);
        Body(await w.Agents().Import(Bundle(dryRun: true))).GetProperty("overLimitBy").GetInt32().Should().Be(1);
        Status(await w.Agents().Import(Bundle())).Should().Be(409);

        (await w.AgentCountAsync()).Should().Be(0);
        (await w.Db.Roles.CountAsync()).Should().Be(0);
        w.Hiring.Own.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_people_who_manage_roles_edit_skills_and_an_agent_only_reads_its_own_page()
    {
        var w = await MakeAsync();
        await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));
        var agent = await AgentRules.Agents(w.Db, Co).SingleAsync();
        var skills = new AgentSkillProfile { Seniority = "Senior" };

        Status(await w.Agents(scopes: Array.Empty<string>()).Skills(agent.Id)).Should().Be(403);
        Status(await w.Agents(scopes: Array.Empty<string>()).SetSkills(agent.Id, skills)).Should().Be(403);
        Status(await w.Agents(agent.Id).SetSkills(agent.Id, skills)).Should().Be(403);
        Status(await w.Agents(agent.Id).Me()).Should().Be(200);
        Status(await w.Agents().Me()).Should().Be(403);
    }
}
