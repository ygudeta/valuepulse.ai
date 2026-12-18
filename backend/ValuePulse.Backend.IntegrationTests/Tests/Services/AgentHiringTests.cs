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
        public long CompanyId { get; init; } = Co;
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
        private readonly Dictionary<long, List<CatalogRole>> _roles = new();
        private List<CatalogRole> Of(long companyId) => _roles.TryGetValue(companyId, out var own) ? own : _roles[companyId] = new();
        public List<CatalogRole> Own => Of(Co);
        public Task<List<CatalogRole>> RolesAsync(long companyId) => Task.FromResult(Of(companyId).ToList());
        public Task SaveRoleAsync(long companyId, CatalogRole role) { Of(companyId).RemoveAll(r => r.Key == role.Key); Of(companyId).Add(role); return Task.CompletedTask; }
        public Task DeleteRoleAsync(long companyId, string key) { Of(companyId).RemoveAll(r => r.Key == key); return Task.CompletedTask; }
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

    private sealed class Pictures : ValuePulse.Backend.Shared.AzureBlobStorage
    {
        public override Task<string> UploadBlobFromBase64Async(string base64String, string finalFileName, string containerName) => Task.FromResult(finalFileName);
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
                new Ctx { UserId = as_ }, audit, Profiles, new Access(Db), new Pictures(), spend: new AgentSpend(Db, Profiles, hiring: Hiring), hiring: Hiring);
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

    private const string GuardName = "Guard · Staff Engineer, Identity & Security (AI agent)";

    [Fact]
    public async Task The_first_import_of_an_agent_set_up_in_the_product_keeps_its_role_and_what_an_admin_set()
    {
        var w = await MakeAsync();
        w.Db.Roles.Add(new RoleDB { Id = 61, CompanyId = Co, Name = "Readers", Status = "active", Note = "", Scopes = new() { ["users"] = new() { "usersList" } } });
        w.Db.Users.Add(new UserDB { Id = 5, CompanyId = Co, Name = GuardName, Email = "factory-test-5@x.local", Status = "active", Kind = "service", RoleId = 61 });
        await w.Db.SaveChangesAsync();
        await w.Profiles.SaveAsync(new AgentProfileDoc
        {
            UserId = 5, CompanyId = Co, Title = "Gatekeeper", Charter = "Written here.", Triggers = new() { "the admin's trigger" },
            Skills = new AgentSkillProfile { Seniority = "Principal", WorkingStyle = "set by an admin" },
            DepartmentId = "admin-department", ManagerId = Admin,
        });
        var bundle = Bundle();
        bundle.Bots![1] = bundle.Bots[1] with { DisplayName = GuardName, TrendTopics = JsonSerializer.SerializeToElement(new[] { "passkeys" }) };

        foreach (var dryRun in new[] { true, false })
        {
            var agent = Body(await w.Agents().Import(bundle with { DryRun = dryRun })).GetProperty("agents").EnumerateArray()
                .Single(a => a.GetProperty("bot").GetString() == "eng-guard");
            agent.GetProperty("action").GetString().Should().Be("attach");
            var changed = agent.GetProperty("changed").EnumerateArray().Select(v => v.GetString()).ToList();
            changed.Should().Contain("trend topics");
            var conflicts = agent.GetProperty("conflicts").EnumerateArray().Select(v => v.GetString()).ToList();
            conflicts.Should().Contain("role: kept \"Readers\"");
            changed.Should().NotContain("role");
            foreach (var field in new[] { "title", "skills", "charter", "triggers", "department", "manager" })
            {
                conflicts.Should().Contain($"{field}: kept the value edited here");
                changed.Should().NotContain(field);
            }
        }

        // and again: nothing to change, the admin's values are still kept
        Body(await w.Agents().Import(bundle)).GetProperty("changes").GetInt32().Should().Be(0);
        (await w.Db.Users.SingleAsync(u => u.Id == 5)).RoleId.Should().Be(61);
        var kept = (await w.Profiles.ForCompanyAsync(Co))[5];
        kept.ExternalId.Should().Be("eng-guard");
        kept.Title.Should().Be("Gatekeeper");
        kept.Charter.Should().Be("Written here.");
        kept.Triggers.Should().Equal("the admin's trigger");
        kept.Skills!.WorkingStyle.Should().Be("set by an admin");
        kept.DepartmentId.Should().Be("admin-department");
        kept.ManagerId.Should().Be(Admin);
        kept.TrendTopics.Should().Equal("passkeys");
    }

    [Fact]
    public async Task An_attached_account_without_a_role_gets_the_team_role_and_the_dry_run_says_so()
    {
        var w = await MakeAsync();
        w.Db.Users.Add(new UserDB { Id = 5, CompanyId = Co, Name = GuardName, Email = "factory-test-5@x.local", Status = "active", Kind = "service" });
        await w.Db.SaveChangesAsync();

        var plan = Body(await w.Agents().Import(Bundle(dryRun: true))).GetProperty("agents").EnumerateArray()
            .Single(a => a.GetProperty("bot").GetString() == "eng-guard");
        plan.GetProperty("changed").EnumerateArray().Select(v => v.GetString()).Should().Contain("role");
        (await w.Db.Users.SingleAsync(u => u.Id == 5)).RoleId.Should().Be(0);

        Status(await w.Agents().Import(Bundle())).Should().Be(200);
        var roleId = (await w.Db.Users.SingleAsync(u => u.Id == 5)).RoleId;
        (await w.Db.Roles.SingleAsync(r => r.Id == roleId)).Name.Should().Be("Agent · Engineering");
    }

    [Fact]
    public async Task Editing_or_removing_a_company_role_never_changes_the_budget_of_agents_already_hired()
    {
        var w = await MakeAsync();
        Body(await w.Agents().Import(Bundle()));
        var guardId = (await w.Profiles.ForCompanyAsync(Co)).Values.Single(p => p.ExternalId == "eng-guard").UserId;
        var hired = (await w.Profiles.ForCompanyAsync(Co))[guardId].DailyBudgetUsd;
        hired.Should().NotBeNull();
        var key = (await w.Profiles.ForCompanyAsync(Co))[guardId].CatalogKey!;

        var role = w.Hiring.Own.Single(r => r.Key == key);
        role.DailyBudgetUsd = 50;
        await w.Hiring.SaveRoleAsync(Co, role);
        var again = Body(await w.Agents().Import(Bundle()));
        again.GetProperty("changes").GetInt32().Should().Be(0);
        (await w.Profiles.ForCompanyAsync(Co))[guardId].DailyBudgetUsd.Should().Be(hired);

        await w.Hiring.DeleteRoleAsync(Co, key);
        Body(await w.Agents().Import(Bundle()));
        (await w.Profiles.ForCompanyAsync(Co))[guardId].DailyBudgetUsd.Should().Be(hired);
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
    public async Task Import_does_not_give_a_row_that_names_someone_else_to_the_whole_department()
    {
        var w = await MakeAsync();
        AgentsController.ImportPayload With(string named) => Bundle() with
        {
            Org = $"""
            | Dept | Bot | Responsible for | Can | Cannot |
            |---|---|---|---|---|
            | Engineering | {named} | independent review | read the diff | anything else |
            """,
        };
        async Task<AgentProfileDoc> Guard() => (await w.Profiles.ForCompanyAsync(Co)).Values.Single(p => p.ExternalId == "eng-guard");

        // a row with an empty Bot cell is about the department; it also leaves the agent as an earlier import did
        Body(await w.Agents().Import(With(""))).GetProperty("unmatchedRows").GetArrayLength().Should().Be(0);
        (await Guard()).Skills!.Limits.Cannot.Should().Equal("anything else");

        // the same row naming an actor that is not one of the bots: reported, and the re-import corrects the agent
        var again = Body(await w.Agents().Import(With("**second model**")));

        again.GetProperty("unmatchedRows").EnumerateArray().Select(r => r.GetString())
            .Should().ContainSingle(r => r!.Contains("second model"));
        var guard = await Guard();
        guard.Skills!.Limits.ResponsibleFor.Should().BeEmpty();
        guard.Skills.Limits.Can.Should().BeEmpty();
        guard.Skills.Limits.Cannot.Should().BeEmpty();
        guard.Source.Should().NotContainKey("ORG.md");
        Body(await w.Agents().Import(With("**second model**"))).GetProperty("changes").GetInt32().Should().Be(0);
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

    // made-up files with every source field the spec lists (A28)
    private const string FullOrg = """
| Bot | Dept | Works on the platform | Follows |
|---|---|---|---|
| fx-guard | Trust | keeps sign-in safe | passkey news |
| fx-maker | Studio | draws the screens | colour research |

| Bot | Expertise |
|---|---|
| fx-guard | sign-in, key rotation |

Design department

| Bot | Owns |
|---|---|
| fx-maker | the design system and every icon |

Safety, compliance and operations additions

| Bot | Owns |
|---|---|
| fx-guard | access reviews and the audit trail |
| fx-ghost | an orphan duty |

| Dept | Responsible for | Can | Cannot |
|---|---|---|---|
| Trust | protecting accounts | rotate keys, read audit | delete customer data |

| Bot | Title | Work | Starts work from |
|---|---|---|---|
| fx-guard | + Drill runner | runs recovery drills | the drill calendar |
| fx-maker | Designer | tidies screens | a weekly design check |
""";

    [Fact]
    public async Task Import_keeps_every_source_field_and_shows_it_on_the_agent_page()
    {
        var w = await MakeAsync();
        w.Db.Companies.Add(new CompanyDB { Id = Co, Name = "factory-test Co", Status = "active", Address = "", Note = "", Email = "factory-test@x.local", Phone = "" });
        await w.Db.SaveChangesAsync();
        const string profileJson = """{"bot":"fx-guard","name":"Gale","extra_setting":"kept word for word"}""";
        // the smallest picture the upload check accepts: a PNG signature
        var picture = "data:image/png;base64," + Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var bots = new List<AgentsController.ImportBot>
        {
            new("manager", "Lead", "Factory Manager", "Agent · Operations"),
            new("fx-guard", "Gale", "Staff Engineer", "Agent · Trust",
                PlatformWork: JsonSerializer.SerializeToElement("signs people in"),
                TrendTopics: JsonSerializer.SerializeToElement(new[] { "hardware keys" }),
                TrendSources: JsonSerializer.SerializeToElement(new[] { "standards drafts" }),
                DisplayName: "Gale · Gatekeeper (AI agent)", Kind: "specialist", Charter: "Guards the door.",
                Avatar: picture, ProfileJson: profileJson),
            new("fx-maker", "Mo", "Senior Designer", "Agent · Studio"),
        };
        var routing = JsonSerializer.SerializeToElement(new
        {
            areas = new
            {
                identity = new { pm = "manager", builder = "fx-guard", qa = new[] { "fx-guard" } },
                screens = new { designer = "fx-maker" },
            },
        });

        var imported = await w.Agents().Import(new(bots, FullOrg, routing));

        Status(imported).Should().Be(200);
        Body(imported).GetProperty("unmatchedRows").EnumerateArray().Select(r => r.GetString())
            .Should().ContainSingle(r => r!.Contains("fx-ghost") && r.Contains("an orphan duty"));
        var profiles = (await w.Profiles.ForCompanyAsync(Co)).Values.ToList();
        var lead = profiles.Single(p => p.ExternalId == "manager");
        var id = profiles.Single(p => p.ExternalId == "fx-guard").UserId;

        // what the agent page is given
        var page = Body(await w.Agents().Get(id));
        string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;
        List<string> List(JsonElement e, string name) => e.GetProperty(name).EnumerateArray().Select(v => v.GetString()!).ToList();
        Text(page, "externalId").Should().Be("fx-guard");
        Text(page, "name").Should().Be("Gale · Gatekeeper (AI agent)");
        Text(page, "title").Should().Be("Staff Engineer");
        Text(page.GetProperty("role"), "name").Should().Be("Agent · Trust");
        Text(page, "department").Should().Be("Trust");
        Text(page, "managerId").Should().Be(lead.UserId.ToString());
        (await w.Db.Users.SingleAsync(u => u.Id == id)).Image.Should().StartWith($"user_{id}_");

        var about = page.GetProperty("about");
        Text(about, "charter").Should().Be("Guards the door.");
        Text(about, "platformWork").Should().Contain("signs people in").And.Contain("keeps sign-in safe");
        List(about, "trendTopics").Should().Equal("hardware keys", "passkey news");
        List(about, "trendSources").Should().Equal("standards drafts");
        List(about, "triggers").Should().Equal("the drill calendar");

        var source = page.GetProperty("source");
        Text(source, "profile.json").Should().Be(profileJson);
        Text(source, "kind").Should().Be("specialist");
        Text(source, "ORG.md").Should().ContainAll("keeps sign-in safe", "passkey news", "sign-in, key rotation",
            "access reviews and the audit trail", "protecting accounts", "delete customer data", "Drill runner", "the drill calendar");

        var skills = (await w.Profiles.ForCompanyAsync(Co))[id].Skills!;
        skills.Seniority.Should().Be("Staff");
        skills.Expertise.Should().Equal("sign-in", "key rotation");
        skills.Owns.Should().Be("access reviews and the audit trail");
        skills.Limits.ResponsibleFor.Should().Be("protecting accounts");
        skills.Limits.Can.Should().Equal("rotate keys", "read audit");
        skills.Limits.Cannot.Should().Equal("delete customer data");
        skills.AlsoResponsibleFor.Should().Equal(new AgentSideRole("Drill runner", "runs recovery drills", "the drill calendar"));
        skills.Areas.Should().BeEquivalentTo(new[] { new AgentArea("identity", "builder"), new AgentArea("identity", "QA") });

        // the design department's "Owns" table, routing's designer part, and a self-starting row without "+"
        var maker = profiles.Single(p => p.ExternalId == "fx-maker");
        maker.Skills!.Owns.Should().Be("the design system and every icon");
        maker.Skills.Areas.Should().Equal(new AgentArea("screens", "designer"));
        maker.Skills.AlsoResponsibleFor.Should().BeEmpty();
        maker.Triggers.Should().Equal("a weekly design check");
        lead.Skills!.Areas.Should().Equal(new AgentArea("identity", "product"));
    }

    [Fact]
    public async Task Another_companys_admin_neither_sees_nor_changes_a_company_role()
    {
        var w = await MakeAsync();
        AgentRoleCatalogController Catalog(long company)
        {
            var c = new AgentRoleCatalogController(w.Hiring, new Ctx { UserId = Admin, CompanyId = company }, new Audit(w.Db), w.Db);
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { "roles:rolesList", "roles:roleUpdate" }.Select(s => new Claim("scope", s)), "test"));
            c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
            return c;
        }
        CatalogRole Role(string title) => new()
        {
            Title = title, Department = "Trust", Team = "Trust", DailyBudgetUsd = 2,
            Skills = new AgentSkillProfile { Seniority = "Senior", Skills = new() { new AgentSkill("drills", "Strong") } },
        };
        List<string> Titles(IActionResult r) => Body(r).GetProperty("roles").EnumerateArray().Select(x => x.GetProperty("title").GetString()!).ToList();

        Status(await Catalog(Co).Add(Role("factory-test Drill lead"))).Should().Be(200);
        var key = w.Hiring.Own.Single().Key;

        Titles(await Catalog(Co).List()).Should().Contain("factory-test Drill lead");
        Titles(await Catalog(Co + 1).List()).Should().NotContain("factory-test Drill lead").And.HaveCount(23);
        Status(await Catalog(Co + 1).Change(key, Role("factory-test Taken over"))).Should().Be(404);
        Status(await Catalog(Co + 1).Remove(key)).Should().Be(404);
        w.Hiring.Own.Single().Title.Should().Be("factory-test Drill lead");
    }

    [Fact]
    public async Task A_closed_months_statement_and_csv_show_agent_use_without_adding_it_to_the_total()
    {
        var w = await MakeAsync();
        await w.Agents().Create(FromCatalog("factory-test Pim", "qa-engineer"));
        var agent = await AgentRules.Agents(w.Db, Co).SingleAsync();
        var thisMonth = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var closed = thisMonth.AddMonths(-1);
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Co, UserId = agent.Id, CreatedAt = closed.AddDays(2), EstimatedTotalCost = 1.25m });
        w.Db.UsageStatements.Add(new UsageStatementDb
        {
            Id = Guid.NewGuid(), CompanyId = Co, CompanyName = "factory-test Co", PeriodStart = closed, PeriodEnd = thisMonth,
            Subtotal = 40m, Total = 40m,
        });
        await w.Db.SaveChangesAsync();
        var billing = new ValuePulse.Backend.API.Controllers.Backoffice.BillingController(w.Db, null!, null!, agentSpend: new AgentSpend(w.Db, w.Profiles));

        var shown = Body(await billing.Statements(closed.ToString("yyyy-MM"), default));

        shown.GetProperty("total").GetDecimal().Should().Be(40m);
        var statement = shown.GetProperty("statements").EnumerateArray().Single();
        statement.GetProperty("total").GetDecimal().Should().Be(40m);
        var row = statement.GetProperty("agents").EnumerateArray().Single();
        row.GetProperty("name").GetString().Should().Be(agent.Name);
        row.GetProperty("costUsd").GetDecimal().Should().Be(1.25m);

        var file = (FileContentResult)await billing.Csv(closed.ToString("yyyy-MM"), default);
        var line = System.Text.Encoding.UTF8.GetString(file.FileContents).Split('\n').Single(l => l.Contains("AI agents: "));
        line.TrimEnd().Should().EndWith("USD of AI cost,0.00,40.00,0.00,40.00");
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
