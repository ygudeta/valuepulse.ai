using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class ApprovalServiceTests
{
    private const long Co = 1, Owner = 1, Bea = 13, Ana = 15, Tom = 16, Agent = 100, OtherAgent = 101;

    private sealed class People : IApprovalPeople
    {
        public readonly Dictionary<long, ApprovalPerson> All = new();
        public void Add(long id, bool decide = false, bool request = false, string kind = "person", params long[] roles) =>
            All[id] = new ApprovalPerson(id, "user" + id, kind, true, request, decide, roles);
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null) =>
            Task.FromResult(companyId == Co ? All.Where(x => only == null || only.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value) : new());
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public readonly List<long> Mails = new(), Chats = new();
        public readonly List<string> Texts = new();
        public string? MailProblem;
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) { Chats.Add(to); Texts.Add(text); return Task.FromResult<string?>(null); }
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) { Mails.Add(to); return Task.FromResult(MailProblem); }
    }

    /// <summary>Items called "private" can't be opened by anyone.</summary>
    private sealed class Evidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) =>
            Task.FromResult(type != "link" || reference.StartsWith("https://"));
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) =>
            Task.FromResult(reference == "private" ? new EvidenceState(false, null, null) : new EvidenceState(true, "/open/" + reference, "name"));
    }

    private sealed class Audit : AccessEventLog
    {
        public readonly List<(string Action, long? User, bool Allowed)> Rows = new();
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Assert.Equal("approval", kind);
            Assert.False(collapse);
            Rows.Add((action, userId, allowed));
            return Task.CompletedTask;
        }
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly People _people = new();
    private readonly Notifier _notify = new();
    private readonly Audit _audit;
    private readonly ApprovalService _svc;

    public ApprovalServiceTests()
    {
        _people.Add(Owner, decide: true);
        _people.Add(Bea);
        _people.Add(Ana);
        _people.Add(Tom);
        _people.Add(Agent, request: true, kind: "service");
        _people.Add(OtherAgent, request: true, kind: "service");
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Co, ClientId = "a", OwnerUserId = Owner });
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = OtherAgent, CompanyId = Co, ClientId = "b", OwnerUserId = Owner });
        foreach (var id in new[] { Owner, Bea, Ana, Tom, Agent, OtherAgent })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = "user" + id, Email = $"user{id}@example.test", Status = "active" });
        _db.SaveChanges();
        _audit = new Audit(_db);
        _svc = new ApprovalService(_db, _people, _notify, new Evidence(), _audit, new ConfigurationBuilder().Build());
    }

    private static ApprovalCaller Person(long id, long company = Co) => new(id, company, false, new ClaimsPrincipal());
    private static ApprovalCaller Bot(long id = Agent) => new(id, Co, true, new ClaimsPrincipal());

    private static ApprovalInput Input(string risk = "low", string kind = "merge", TimeSpan? ahead = null, string? key = null,
        List<EvidenceInput>? evidence = null, List<long>? users = null, List<long>? roles = null) =>
        new("factory-test merge", "because", kind, risk, "merge branch x", evidence, users, roles, DateTime.UtcNow + (ahead ?? TimeSpan.FromHours(1)), key);

    private async Task<long> Make(ApprovalInput? input = null, long agent = Agent) => (await _svc.CreateAsync(Bot(agent), input ?? Input(), default)).Id;
    private static async Task<ApprovalException> Refused(Func<Task> f) => await Assert.ThrowsAsync<ApprovalException>(f);
    private async Task<string> Status(long id) => (await _db.ApprovalRequests.AsNoTracking().SingleAsync(r => r.Id == id)).Status;

    [Fact]
    public async Task Create_NeedsPermission_AndSameKeyReturnsSameRequest()
    {
        Assert.Equal(403, (await Refused(() => _svc.CreateAsync(Person(Bea), Input(), default))).Status);
        var first = await _svc.CreateAsync(Bot(), Input(key: "k1"), default);
        var again = await _svc.CreateAsync(Bot(), Input(key: "k1"), default);
        Assert.True(first.Created);
        Assert.False(again.Created);
        Assert.Equal(first.Id, again.Id);
        Assert.Single(await _svc.ListAsync(Person(Owner), default));
    }

    [Fact]
    public async Task Create_WithNoEligibleApprover_Is400_AndAgentsNeverCount()
    {
        _people.Add(OtherAgent, decide: true, request: true, kind: "service");
        foreach (var users in new[] { new List<long> { Bea }, new() { OtherAgent }, new() { Agent } })
            Assert.Equal(400, (await Refused(() => Make(Input(users: users)))).Status);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(31 * 24 * 3600)]
    public async Task Create_ExpiryOutsideOneMinuteToThirtyDays_Is400(int seconds) =>
        Assert.Equal(400, (await Refused(() => Make(Input(ahead: TimeSpan.FromSeconds(seconds))))).Status);

    [Fact]
    public async Task SpendIsNeverLowRisk_AndLinksMustBeHttps()
    {
        var id = await Make(Input(kind: "spend"));
        Assert.Equal("medium", (await _svc.GetAsync(Bot(), id, 0, default)).Risk);
        Assert.Equal(400, (await Refused(() => Make(Input(evidence: new() { new("x", "link", "http://example.test") })))).Status);
    }

    [Fact]
    public async Task Notifies_EachEligibleApproverOnly_WithLink_AndRecordsFailure()
    {
        _people.Add(Ana, decide: true, roles: 7);
        _notify.MailProblem = "no mail service";
        var id = await Make(Input(roles: new() { 7 }));
        Assert.Equal(new[] { Ana }, _notify.Mails);
        Assert.Equal(new[] { Ana }, _notify.Chats);
        Assert.Contains($"/approvals/{id}", _notify.Texts[0]);
        var history = (await _svc.GetAsync(Bot(), id, 0, default)).History;
        Assert.Contains(history, h => h.Text == "Chat to user15: sent");
        Assert.Contains(history, h => h.Text == "Email to user15: failed: no mail service");
    }

    [Fact]
    public async Task OutsidersAndOtherCompanies_GetNotFound_AndAgentsCanNeverDecide()
    {
        var id = await Make();
        Assert.Equal(404, (await Refused(() => _svc.GetAsync(Person(Bea), id, 0, default))).Status);
        Assert.Equal(404, (await Refused(() => _svc.DecideAsync(Person(Bea), id, true, new(null), default))).Status);
        Assert.Equal(404, (await Refused(() => _svc.GetAsync(Person(Owner, company: 2), id, 0, default))).Status);
        Assert.Empty(await _svc.ListAsync(Person(Bea), default));

        _people.Add(Agent, decide: true, request: true, kind: "service");
        Assert.Equal(403, (await Refused(() => _svc.DecideAsync(Bot(), id, true, new("ok"), default))).Status);
        Assert.Equal("pending", await Status(id));
        Assert.Contains(_audit.Rows, r => r is { Action: "approval.refused", User: Agent, Allowed: false });
    }

    [Fact]
    public async Task Reject_NeedsComment_AndTheAgentReadsIt()
    {
        var id = await Make();
        Assert.Equal("comment_required", (await Refused(() => _svc.DecideAsync(Person(Owner), id, false, new(" "), default))).Code);
        await _svc.DecideAsync(Person(Owner), id, false, new("not yet"), default);
        var seen = await _svc.GetAsync(Bot(), id, 0, default);
        Assert.Equal(("rejected", "not yet"), (seen.Status, seen.Comment));
        Assert.Contains(seen.History, h => h.Type == "decision_delivered");
        Assert.Equal("not_approved", (await Refused(() => _svc.UseAsync(Bot(), id, "merge branch x", default))).Code);
    }

    [Fact]
    public async Task Approval_IsUsedOnce_ForTheExactAction()
    {
        var id = await Make();
        await _svc.DecideAsync(Person(Owner), id, true, new(null), default);
        Assert.Equal("action_changed", (await Refused(() => _svc.UseAsync(Bot(), id, "merge branch y", default))).Code);
        await _svc.UseAsync(Bot(), id, "merge branch x", default);
        Assert.Equal("already_used", (await Refused(() => _svc.UseAsync(Bot(), id, "merge branch x", default))).Code);
        Assert.Equal("action_changed", (await Refused(() => _svc.UseAsync(Bot(), id, "merge branch y", default))).Code);
        Assert.Equal(3, (await _svc.GetAsync(Bot(), id, 0, default)).History.Count(h => h.Type == "refused"));
    }

    [Fact]
    public async Task Expired_IsNotApproved()
    {
        var id = await Make();
        var row = await _db.ApprovalRequests.SingleAsync(r => r.Id == id);
        row.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await _db.SaveChangesAsync();
        Assert.Equal(1, await _svc.ExpireDueAsync(default));
        Assert.Equal("expired", await Status(id));
        Assert.Equal("expired", (await Refused(() => _svc.DecideAsync(Person(Owner), id, true, new("x"), default))).Code);
        Assert.Equal("expired", (await Refused(() => _svc.UseAsync(Bot(), id, "merge branch x", default))).Code);
        Assert.Contains(_audit.Rows, r => r is { Action: "approval.expired", User: null });
    }

    [Fact]
    public async Task Delegate_OnlyToSomeoneWhoCouldApprove()
    {
        _people.Add(Ana, decide: true);
        _people.Add(Tom, decide: true);
        var id = await Make(Input(users: new() { Owner, Ana }));
        // Bea lacks the permission; Tom has it but isn't named on this request
        foreach (var other in new[] { Bea, Tom })
            Assert.Equal(400, (await Refused(() => _svc.DelegateAsync(Person(Owner), id, other, null, default))).Status);
        Assert.Single(await _svc.DelegatesAsync(Person(Owner), id, default));
        await _svc.DelegateAsync(Person(Owner), id, Ana, "yours", default);
        await _svc.DecideAsync(Person(Ana), id, true, new(null), default);
        var history = (await _svc.GetAsync(Person(Owner), id, 0, default)).History;
        Assert.Contains(history, h => h is { Type: "delegated", Who: "user1", Text: "Delegated to user15: yours" });
        Assert.Contains(history, h => h is { Type: "approved", Who: "user15" });
    }

    [Fact]
    public async Task Delegate_WithNobodyNamed_OnlyToTheOwnerOrSupervisor()
    {
        _people.Add(Ana, decide: true);
        _people.Add(Tom, decide: true);
        (await _db.ServicePrincipals.SingleAsync(p => p.UserId == Agent)).SupervisorUserId = Tom;
        await _db.SaveChangesAsync();
        var id = await Make();

        Assert.Equal(400, (await Refused(() => _svc.DelegateAsync(Person(Owner), id, Ana, null, default))).Status);
        var offered = Assert.Single(await _svc.DelegatesAsync(Person(Owner), id, default));
        Assert.Equal(Tom, System.Text.Json.JsonSerializer.SerializeToElement(offered).GetProperty("id").GetInt64());
        await _svc.DelegateAsync(Person(Owner), id, Tom, null, default);
        await _svc.DecideAsync(Person(Tom), id, true, new(null), default);
        Assert.Equal("approved", await Status(id));
    }

    [Fact]
    public async Task AStoredDelegation_GivesNothingToSomeoneNoLongerEligible()
    {
        _people.Add(Tom, decide: true);
        var sp = await _db.ServicePrincipals.SingleAsync(p => p.UserId == Agent);
        sp.SupervisorUserId = Tom;
        await _db.SaveChangesAsync();
        var id = await Make();
        await _svc.DelegateAsync(Person(Owner), id, Tom, null, default);

        sp.SupervisorUserId = null;
        await _db.SaveChangesAsync();
        Assert.Equal(404, (await Refused(() => _svc.DecideAsync(Person(Tom), id, true, new("ok"), default))).Status);
        Assert.Equal("pending", await Status(id));
        Assert.Empty(await _svc.ListAsync(Person(Tom), default));
    }

    [Fact]
    public async Task Supervisor_WithoutPermission_SeesViewOnly()
    {
        var sp = await _db.ServicePrincipals.SingleAsync(p => p.UserId == Agent);
        sp.SupervisorUserId = Tom;
        await _db.SaveChangesAsync();
        var id = await Make();
        await Make(agent: OtherAgent);
        var item = Assert.Single(await _svc.ListAsync(Person(Tom), default));
        Assert.True(item is { MyAgent: true, ViewOnly: true, CanDecide: false });
        Assert.Equal(403, (await Refused(() => _svc.DecideAsync(Person(Tom), id, true, new(null), default))).Status);
        Assert.Equal(403, (await Refused(() => _svc.MessageAsync(Person(Tom), id, "hi", default))).Status);
    }

    [Fact]
    public async Task Question_And_Reply_KeepItPending_And_WithdrawCloses()
    {
        var id = await Make();
        await _svc.MessageAsync(Person(Owner), id, "why now?", default);
        await _svc.MessageAsync(Bot(), id, "release day", default);
        var view = await _svc.GetAsync(Person(Owner), id, 0, default);
        Assert.Equal("pending", view.Status);
        Assert.Contains(view.History, h => h is { Type: "reply", Who: "user100", Text: "release day" });
        Assert.Contains(view.History, h => h.Type == "question");
        await _svc.WithdrawAsync(Bot(), id, default);
        Assert.Equal("withdrawn", await Status(id));
        Assert.Equal(409, (await Refused(() => _svc.MessageAsync(Bot(), id, "late", default))).Status);
        foreach (var action in new[] { "created", "notified", "opened", "question", "reply", "withdrawn" })
            Assert.Contains(_audit.Rows, r => r.Action == "approval." + action);
    }

    [Fact]
    public async Task Wait_ReturnsWhenSomeoneElseDecides()
    {
        var name = Guid.NewGuid().ToString();
        AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);
        ApprovalService Svc(AppDbContext db) => new(db, _people, new Notifier(), new Evidence(), new Audit(db), new ConfigurationBuilder().Build());
        using var one = Db();
        using var two = Db();
        var id = (await Svc(one).CreateAsync(Bot(), Input(users: new() { Owner }), default)).Id;
        var started = DateTime.UtcNow;
        var waiting = Svc(one).GetAsync(Bot(), id, 20, default);
        await Task.Delay(300);
        await Svc(two).DecideAsync(Person(Owner), id, true, new(null), default);
        Assert.Equal("approved", (await waiting).Status);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HighRisk_NeedsComment_OpenedEvidence_AndAcknowledgement()
    {
        var id = await Make(Input(risk: "high", evidence: new() { new("plan", "file", "plan"), new("secret", "file", "private") }));
        var view = await _svc.GetAsync(Person(Owner), id, 0, default);
        Assert.False(view.Evidence[1].CanOpen);
        Assert.Null(view.Evidence[1].Name);
        async Task<string> Code(DecisionInput d) => (await Refused(() => _svc.DecideAsync(Person(Owner), id, true, d, default))).Code;
        Assert.Equal("comment_required", await Code(new(null, true)));
        Assert.Equal("evidence_unopened", await Code(new("fine", true)));
        Assert.Equal(403, (await Refused(() => _svc.OpenEvidenceAsync(Person(Owner), id, 1, default))).Status);
        Assert.Equal("/open/plan", await _svc.OpenEvidenceAsync(Person(Owner), id, 0, default));
        Assert.Equal("acknowledge_required", await Code(new("fine")));
        await _svc.DecideAsync(Person(Owner), id, true, new("fine", true), default);
        Assert.Equal("approved", await Status(id));
    }

    [Fact]
    public async Task ActionRequests_AreListedOnlyForSomeoneWhoMayDecide()
    {
        var pending = new[]
        {
            new OntologyActionRunDoc { ProductId = "5", RequestedById = Bea },
            new OntologyActionRunDoc { ProductId = "5", RequestedById = Owner },   // their own
            new OntologyActionRunDoc { ProductId = "6", RequestedById = Bea },     // product they can't update
        };
        var mine = await ActionInbox.DecidableAsync(pending, Owner, p => Task.FromResult(p == 5));
        Assert.Same(pending[0], Assert.Single(mine));
    }
}
