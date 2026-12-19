using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Notifications;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The AI usage report and the agent budgets: totals, unknown cost, 80 % once, 100 % holds, Spend requests, access.</summary>
public class AgentBudgetsAndUsageTests
{
    private const long Co = 10, Pat = 1, Ana = 2, Bea = 3, Ada = 4;

    private sealed class Profiles : IAgentProfileStore
    {
        public readonly Dictionary<long, AgentProfileDoc> All = new();
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) => Task.FromResult(All.Values.Where(p => p.CompanyId == companyId).ToDictionary(p => p.UserId));
        public Task SaveAsync(AgentProfileDoc profile) { All[profile.UserId] = profile; return Task.CompletedTask; }
    }

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class People : IApprovalPeople
    {
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null) => Task.FromResult(new Dictionary<long, ApprovalPerson>
        {
            [Pat] = new(Pat, "Pat", "person", true, true, false, new List<long>()),
            [Ana] = new(Ana, "Ana", "person", true, true, true, new List<long>()),
            [Bea] = new(Bea, "Bea", "person", true, false, false, new List<long>()),
        }.Where(x => only == null || only.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class NoEvidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) => Task.FromResult(true);
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) => Task.FromResult(new EvidenceState(true, null, null));
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId { get; init; } = Co;
        public long RoleId { get; init; } = 1;
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Profiles _profiles = new();
    private readonly IServiceProvider _sp;
    private readonly AgentSpend _spend;
    private readonly AgentBudgetService _budgets;
    private readonly ApprovalService _approvals;
    private AgentEventService Events => _sp.GetRequiredService<AgentEventService>();

    public AgentBudgetsAndUsageTests()
    {
        _db.Roles.Add(new RoleDB { Id = 1, CompanyId = Co, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind) =>
            _db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Co, Name = name, Email = $"factory-test-{id}@x.local", Status = "active", Kind = kind });
        User(Pat, "Pat", "person");
        User(Ana, "Ana", "person");
        User(Bea, "Bea", "person");
        User(Ada, "Ada · Tester (AI agent)", "service");
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Ada, CompanyId = Co, ClientId = "ada", OwnerUserId = Pat });
        _db.AgentProfiles.Add(new AgentProfileDb { UserId = Ada, CompanyId = Co, MentionOn = true, RatePerHour = 100 });
        _db.SaveChanges();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddSingleton(_db);
        services.AddSingleton<AccessEventLog>(new Audit(_db));
        services.AddSingleton<IAgentProfileStore>(_profiles);
        services.AddSingleton(sp => new AgentSpend(_db, _profiles));
        services.AddSingleton<CollabChatIndexer>();
        services.AddSingleton<AgentEventService>();
        services.AddScoped<NotificationCentre>();
        services.AddSingleton<NotificationEmitter>();
        services.AddSingleton(sp => new AgentBudgetService(_db, sp.GetRequiredService<AgentSpend>(), _profiles, sp.GetRequiredService<AccessEventLog>(), sp.GetRequiredService<NotificationEmitter>()));
        _sp = services.BuildServiceProvider();
        _spend = _sp.GetRequiredService<AgentSpend>();
        _budgets = _sp.GetRequiredService<AgentBudgetService>();
        _approvals = new ApprovalService(_db, new People(), new Notifier(), new NoEvidence(), _sp.GetRequiredService<AccessEventLog>(), new ConfigurationBuilder().Build(),
            _sp.GetRequiredService<NotificationEmitter>(), _budgets);
    }

    private void Usage(long? user, string model, decimal cost, int tokens, double daysAgo = 0, string? component = "chat", int? input = null)
    {
        _db.AiUsageRecords.Add(new AiUsageRecordDb
        {
            CompanyId = Co, UserId = user, ModelId = model, ProviderId = "factory-test", ComponentId = component, ComponentName = component,
            InputTokens = input ?? tokens / 2, OutputTokens = tokens - (input ?? tokens / 2), TotalTokens = tokens, EstimatedTotalCost = cost,
            CreatedAt = DateTime.UtcNow.AddDays(-daysAgo).AddMinutes(-1),
        });
        _db.SaveChanges();
    }

    private Task<List<NotificationDb>> ItemsAsync(long user) => _db.Notifications.AsNoTracking().Where(n => n.UserId == user && n.Type == "agent_budget").OrderBy(n => n.Id).ToListAsync();

    // ---------------------------------------------------------------- the usage report

    [Fact]
    public async Task Report_totals_and_every_breakdown_add_up_and_unknown_cost_is_not_zero()
    {
        Usage(Pat, "model-a", 1.50m, 1000, 1, "chat");
        Usage(Ada, "model-b", 0.50m, 400, 2, "agents");
        Usage(Ada, "model-b", 0m, 600, 3, "agents");     // no cost, no catalog price: unknown
        Usage(null, "model-a", 0.25m, 100, 4, "jobs");
        Usage(Pat, "model-a", 9m, 5000, 60, "chat");       // outside the default period

        var r = await new AiUsageReportService(_db, _spend).ReportAsync(Co, DateTime.UtcNow.Date.AddDays(-29), DateTime.UtcNow.Date);

        r.Total.Requests.Should().Be(4);
        r.Total.Tokens.Should().Be(2100);
        r.Total.Cost.Should().Be(2.25m);
        r.Total.UnknownCost.Should().Be(1);
        foreach (var (name, lines) in r.Breakdowns)
        {
            lines.Sum(l => l.Requests).Should().Be(4, name);
            lines.Sum(l => l.Tokens).Should().Be(2100, name);
            lines.Sum(l => l.Cost ?? 0).Should().Be(2.25m, name);
            lines.Sum(l => l.UnknownCost).Should().Be(1, name);
        }
        r.Breakdowns["model"].Single(l => l.Key == "model-b").Cost.Should().Be(0.50m).And.Subject.Should().NotBeNull();
        r.Breakdowns["agent"].Single(l => l.Label == "Ada").UnknownCost.Should().Be(1);
        r.Breakdowns["person"].Should().Contain(l => l.Label == "Pat");
    }

    [Fact]
    public async Task A_group_whose_requests_all_have_unknown_cost_has_a_null_cost_not_zero()
    {
        Usage(Ada, "model-x", 0m, 500, 1, "agents");

        var r = await new AiUsageReportService(_db, _spend).ReportAsync(Co, DateTime.UtcNow.Date.AddDays(-6), DateTime.UtcNow.Date);

        r.Total.Cost.Should().BeNull();
        r.Total.UnknownCost.Should().Be(1);
        var csv = AiUsageReportService.ToCsv(r, "model");
        csv.Should().Contain("model-x,1,500,unknown,1");
    }

    [Fact]
    public async Task The_period_filter_counts_only_the_chosen_days_and_refuses_a_bad_range()
    {
        Usage(Pat, "m", 1m, 10, 1);
        Usage(Pat, "m", 2m, 10, 20);
        var svc = new AiUsageReportService(_db, _spend);

        (await svc.ReportAsync(Co, DateTime.UtcNow.Date.AddDays(-6), DateTime.UtcNow.Date)).Total.Cost.Should().Be(1m);
        (await svc.ReportAsync(Co, DateTime.UtcNow.Date.AddDays(-29), DateTime.UtcNow.Date)).Total.Cost.Should().Be(3m);
        await Assert.ThrowsAsync<AiUsageReportException>(() => svc.ReportAsync(Co, DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(-1)));
        await Assert.ThrowsAsync<AiUsageReportException>(() => svc.ReportAsync(Co, DateTime.UtcNow.Date.AddDays(-400), DateTime.UtcNow.Date));
    }

    [Fact]
    public async Task Another_companys_usage_is_never_counted()
    {
        _db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = 99, UserId = null, ModelId = "m", ProviderId = "p", TotalTokens = 5, EstimatedTotalCost = 7m, CreatedAt = DateTime.UtcNow.AddMinutes(-1) });
        await _db.SaveChangesAsync();

        (await new AiUsageReportService(_db, _spend).ReportAsync(Co, DateTime.UtcNow.Date, DateTime.UtcNow.Date)).Total.Requests.Should().Be(0);
    }

    [Fact]
    public void The_csv_neutralises_cells_that_a_spreadsheet_would_run_as_formulas()
    {
        var report = new AiUsageReport(DateTime.UtcNow, DateTime.UtcNow, new AiUsageLine("total", "Total", 1, 1, 1m, 0),
            new() { ["person"] = new() { new AiUsageLine("1", "=HYPERLINK(\"x\")", 1, 1, 1m, 0) } });

        AiUsageReportService.ToCsv(report, "person").Should().Contain("\"'=HYPERLINK(\"\"x\"\")\"");
    }

    // ---------------------------------------------------------------- limits

    [Fact]
    public async Task A_limit_counts_only_known_cost_and_an_unknown_request_adds_nothing()
    {
        await _budgets.SetAsync(Co, Ada, 1m, null, Ana);
        Usage(Ada, "model-b", 0m, 1_000_000);   // unknown

        var v = await _budgets.GetAsync(Co, Ada);
        v.Daily.Spent.Should().Be(0m);
        v.Daily.UnknownCost.Should().Be(1);
        v.State.Should().Be("ok");

        Usage(Ada, "model-b", 1m, 10);
        (await _budgets.GetAsync(Co, Ada)).State.Should().Be("reached");
    }

    [Fact]
    public async Task The_monthly_limit_holds_even_when_the_daily_one_is_not_reached()
    {
        await _budgets.SetAsync(Co, Ada, 100m, 5m, Ana);
        Usage(Ada, "m", 5m, 10, daysAgo: 0);

        var v = await _budgets.GetAsync(Co, Ada);
        v.Daily.State.Should().Be("ok");
        v.Monthly.State.Should().Be("reached");
        await Assert.ThrowsAsync<AiBudgetExceededException>(() => _spend.EnsureWithinBudgetAsync(Ada));
    }

    [Fact]
    public async Task Until_a_row_exists_the_profiles_daily_budget_still_limits_and_people_are_never_held()
    {
        _profiles.All[Ada] = new AgentProfileDoc { UserId = Ada, CompanyId = Co, DailyBudgetUsd = 0 };

        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeTrue();
        await Assert.ThrowsAsync<AiBudgetExceededException>(() => _spend.EnsureWithinBudgetAsync(Ada));
        await _spend.EnsureWithinBudgetAsync(Pat);                 // a person: no exception
        (await _budgets.IsReachedAsync(Co, Pat)).Should().BeFalse();

        await _budgets.SetAsync(Co, Ada, 10m, null, Ana);          // a row now exists and wins
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeFalse();
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(null, 100_001)]
    public async Task A_negative_or_absurd_limit_is_refused(int? daily, int? monthly)
    {
        var e = await Assert.ThrowsAsync<AgentBudgetException>(() => _budgets.SetAsync(Co, Ada, daily, monthly, Ana));
        e.Status.Should().Be(400);
        (await _db.AgentBudgets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task An_empty_limit_means_no_limit()
    {
        await _budgets.SetAsync(Co, Ada, null, null, Ana);
        Usage(Ada, "m", 1000m, 10);

        (await _budgets.GetAsync(Co, Ada)).State.Should().Be("none");
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeFalse();
    }

    // ---------------------------------------------------------------- 80 % once, 100 % holds

    [Fact]
    public async Task At_80_percent_the_owner_is_told_exactly_once_for_the_period()
    {
        await _budgets.SetAsync(Co, Ada, 10m, null, Ana);
        Usage(Ada, "m", 8.5m, 10);

        await _budgets.WarnIfDueAsync(Co, Ada);
        await _budgets.WarnIfDueAsync(Co, Ada);
        Usage(Ada, "m", 0.5m, 10);                                  // still below 100 %
        await _budgets.WarnIfDueAsync(Co, Ada);

        var items = await ItemsAsync(Pat);
        items.Should().ContainSingle();
        items[0].Title.Should().Contain("80%").And.Contain("Ada").And.Contain("daily");
        items[0].Detail.Should().Contain("$8.50 of $10.00");
        (await ItemsAsync(Bea)).Should().BeEmpty();
    }

    [Fact]
    public async Task At_100_percent_new_events_wait_with_budget_reached_and_run_once_the_budget_is_raised()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        Usage(Ada, "m", 5m, 10);
        var e = (await Events.EnqueueAsync(Co, Ada, new AgentTrigger("mention", Pat, "factory-test ask", "please")))!;

        e.State.Should().Be("pending");                              // held, not failed and not lost
        (await Events.ReadyAsync(Ada, default)).Should().BeEmpty();
        var refused = await Assert.ThrowsAsync<AgentException>(() => Events.ClaimAsync(Ada, e.Id, null, default));
        refused.Message.Should().Contain("Budget reached");
        AgentEventService.Receipt(e, paused: false, held: true).Should().Be("Budget reached");

        await _budgets.SetAsync(Co, Ada, 10m, null, Ana);
        (await Events.ReadyAsync(Ada, default)).Select(x => x.Id).Should().Contain(e.Id);
        (await Events.ClaimAsync(Ada, e.Id, null, default)).State.Should().Be("in_progress");
    }

    [Fact]
    public async Task A_new_period_releases_held_events_without_a_decision()
    {
        await _budgets.SetAsync(Co, Ada, 5m, 100m, Ana);
        Usage(Ada, "m", 5m, 10, daysAgo: 0);
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeTrue();

        // the same spend, booked yesterday, is not today's: the daily limit is free again
        _db.AiUsageRecords.RemoveRange(_db.AiUsageRecords);
        await _db.SaveChangesAsync();
        Usage(Ada, "m", 5m, 10, daysAgo: 1.5);
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeFalse();
    }

    // ---------------------------------------------------------------- Spend requests

    private async Task<long> AskAsync(string period = "daily", decimal amount = 5m)
    {
        var v = await _budgets.GetAsync(Co, Ada);
        var cur = period == "daily" ? v.Daily : v.Monthly;
        return await _approvals.CreateSpendRequestAsync(Co, Pat, "factory-test raise", "needs more", AgentBudgetService.RaiseAction(period, Ada, amount, cur.Limit, cur.Spent), default);
    }

    [Fact]
    public async Task Approving_a_spend_request_raises_the_limit_by_the_amount_and_tells_the_owner()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        Usage(Ada, "m", 5m, 10);
        var id = await AskAsync("daily", 5m);

        (await _budgets.PendingRequestAsync(Co, Ada)).Should().Be(id);
        var row = await _db.ApprovalRequests.AsNoTracking().SingleAsync(r => r.Id == id);
        row.Kind.Should().Be("spend");
        row.RequesterUserId.Should().Be(Pat);

        await _approvals.DecideAsync(new ApprovalCaller(Ana, Co, false, new ClaimsPrincipal()), id, true, new DecisionInput("ok"), default);

        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().Be(10m);
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeFalse();
        (await ItemsAsync(Pat)).Should().Contain(n => n.Title.Contains("approved"));
        (await _budgets.PendingRequestAsync(Co, Ada)).Should().BeNull();
    }

    [Fact]
    public async Task Declining_leaves_the_limit_and_tells_the_owner()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        Usage(Ada, "m", 5m, 10);
        var id = await AskAsync();

        await _approvals.DecideAsync(new ApprovalCaller(Ana, Co, false, new ClaimsPrincipal()), id, false, new DecisionInput("no"), default);

        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().Be(5m);
        (await _budgets.IsReachedAsync(Co, Ada)).Should().BeTrue();
        (await ItemsAsync(Pat)).Should().Contain(n => n.Title.Contains("declined"));
    }

    [Fact]
    public async Task A_hand_written_budget_action_cannot_be_filed_through_the_generic_path()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        var input = new ApprovalInput("factory-test raise", "why", "spend", "medium", $"agent-budget raise period=daily agent={Ada} amount=100000.00 current=5.00 spent=5.00",
            null, new List<long> { Ana }, null, DateTime.UtcNow.AddDays(2), null);
        await Assert.ThrowsAsync<ApprovalException>(() => _approvals.CreateAsync(new ApprovalCaller(Pat, Co, false, new ClaimsPrincipal()), input, default));
        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().Be(5m);
    }

    [Fact]
    public async Task A_spend_request_from_someone_who_does_not_own_the_agent_changes_nothing()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        // Bea is not the agent's owner, whatever the action text says
        var id = await _approvals.CreateSpendRequestAsync(Co, Bea, "factory-test raise", "why", AgentBudgetService.RaiseAction("daily", Ada, 50m, 5m, 5m), default);
        await _approvals.DecideAsync(new ApprovalCaller(Ana, Co, false, new ClaimsPrincipal()), id, true, new DecisionInput("ok"), default);
        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().Be(5m);
    }

    [Fact]
    public async Task The_owner_cannot_approve_their_own_spend_request()
    {
        await _budgets.SetAsync(Co, Ada, 5m, null, Ana);
        var id = await AskAsync();

        await Assert.ThrowsAsync<ApprovalException>(() => _approvals.DecideAsync(new ApprovalCaller(Pat, Co, false, new ClaimsPrincipal()), id, true, new DecisionInput("me"), default));
        await Assert.ThrowsAsync<ApprovalException>(() => _approvals.DecideAsync(new ApprovalCaller(Bea, Co, false, new ClaimsPrincipal()), id, true, new DecisionInput("me"), default));
        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().Be(5m);
    }

    // ---------------------------------------------------------------- access

    private AgentsController Controller(long user, params string[] scopes)
    {
        var c = new AgentsController(_db, null!, new Ctx { UserId = user }, _sp.GetRequiredService<AccessEventLog>(), _profiles, null!, null, _spend, null, _budgets, _approvals);
        c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) } };
        return c;
    }

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };

    [Fact]
    public async Task A_user_with_no_rights_who_is_not_the_manager_cannot_read_or_set_a_budget_or_ask_for_more()
    {
        var bea = Controller(Bea);

        Status(await bea.GetBudget(Ada)).Should().Be(403);
        Status(await bea.SetBudget(Ada, new AgentsController.BudgetPayload(1, 1))).Should().Be(403);
        Status(await bea.RequestMoreBudget(Ada, new AgentsController.SpendRequestPayload("daily", 1, "why"))).Should().Be(403);
        (await _db.AgentBudgets.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task The_responsible_person_and_an_agent_manager_may_set_the_budget_and_ask_for_more()
    {
        var pat = Controller(Pat);

        Status(await pat.SetBudget(Ada, new AgentsController.BudgetPayload(4, 40))).Should().Be(200);
        Status(await pat.SetBudget(Ada, new AgentsController.BudgetPayload(-1, 40))).Should().Be(400);
        (await _budgets.RowAsync(Co, Ada))!.MonthlyUsd.Should().Be(40m);
        Status(await pat.RequestMoreBudget(Ada, new AgentsController.SpendRequestPayload("daily", 2, "burst of work"))).Should().Be(200);
        Status(await pat.RequestMoreBudget(Ada, new AgentsController.SpendRequestPayload("daily", 2, "again"))).Should().Be(409);   // one at a time
        Status(await pat.RequestMoreBudget(Ada, new AgentsController.SpendRequestPayload("weekly", 2, "x"))).Should().Be(400);
    }

    [Fact]
    public async Task Someone_who_manages_roles_may_set_a_budget_without_being_the_manager()
    {
        var admin = Controller(Ana, "roles:roleUpdate", "users:usersList");

        Status(await admin.SetBudget(Ada, new AgentsController.BudgetPayload(null, 25))).Should().Be(200);
        (await _budgets.RowAsync(Co, Ada))!.DailyUsd.Should().BeNull();
    }
}
