using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Approvals at their edges: the real permission and evidence adapters, the API's idea of who is an agent, the data access
/// requests in the inbox, separation of duties, what goes into a notice, and existing companies' permissions.
/// </summary>
public class ApprovalBoundaryTests
{
    private const long Co = 1, Owner = 1, Bea = 13, Ana = 15, Agent = 100;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => 0;
    }

    private sealed class People : IApprovalPeople
    {
        public readonly Dictionary<long, ApprovalPerson> All = new();
        public void Add(long id, bool decide = false, bool request = false, string kind = "person", params long[] roles) =>
            All[id] = new ApprovalPerson(id, "user" + id, kind, true, request, decide, roles);
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null) =>
            Task.FromResult(All.Where(x => only == null || only.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public readonly List<string> Sent = new();
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) { Sent.Add(text); return Task.FromResult<string?>(null); }
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct)
        { Sent.Add(s); Sent.Add(intro); return Task.FromResult<string?>(null); }
    }

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly People _people = new();
    private readonly Notifier _notify = new();
    private readonly ApprovalService _svc;

    public ApprovalBoundaryTests()
    {
        _people.Add(Owner, decide: true);
        _people.Add(Bea);
        _people.Add(Ana, decide: true);
        _people.Add(Agent, request: true, kind: "service");
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Co, ClientId = "a", OwnerUserId = Owner });
        foreach (var id in new[] { Owner, Bea, Ana, Agent })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = "user" + id, Email = $"user{id}@example.test", Status = "active" });
        _db.SaveChanges();
        _svc = new ApprovalService(_db, _people, _notify, Evidence(_db, Owner), new Audit(_db), new ConfigurationBuilder().Build());
    }

    private static ApprovalEvidence Evidence(AppDbContext db, long viewer) =>
        new(db, new WorkIqService(db, new ConfigurationBuilder().Build(), null!, null!),
            new WikiService(db, null!, NullLogger<WikiService>.Instance), new ResourceAccessEvaluator(db, new Me { UserId = viewer }));

    private static ApprovalCaller Person(long id) => new(id, Co, false, new ClaimsPrincipal());
    private static ApprovalCaller Bot() => new(Agent, Co, true, new ClaimsPrincipal());
    private static ApprovalInput Input(List<long>? users = null, string title = "factory-test merge") =>
        new(title, "because", "merge", "low", "merge branch x", null, users, null, DateTime.UtcNow.AddHours(1), null);
    private static async Task<ApprovalException> Refused(Func<Task> f) => await Assert.ThrowsAsync<ApprovalException>(f);

    // ------------------------------------------------------------------ the real adapters

    [Theory]
    [InlineData("person", "active", true)]
    [InlineData(null, "active", true)]
    [InlineData("service", "active", false)]
    [InlineData("support", "active", false)]
    [InlineData("person", "inactive", false)]
    public void People_OnlyAnActivePersonAccountIsAPerson(string? kind, string status, bool person)
    {
        var p = ApprovalPeople.Map(5, "n", kind, status, 9, null);
        Assert.Equal(person, p.IsPerson);
        Assert.False(p.CanDecide);
        Assert.False(p.CanRequest);
        Assert.Equal(new long[] { 9 }, p.RoleIds);
    }

    [Theory]
    [InlineData("decide", false, true)]
    [InlineData("request", true, false)]
    public void People_EachPermissionIsReadSeparately(string permission, bool canRequest, bool canDecide)
    {
        var access = new EffectiveAccess { UserId = 5 };
        access.Permissions["approvals:" + permission] = new() { new PermissionSource { Kind = "role", Id = "1", Name = "r" } };
        var p = ApprovalPeople.Map(5, "n", "person", "active", 9, access);
        Assert.Equal((canRequest, canDecide), (p.CanRequest, p.CanDecide));
    }

    [Fact]
    public async Task Evidence_OpensOnlyWithTheViewersOwnAccess()
    {
        var mine = Guid.NewGuid();
        var theirs = Guid.NewGuid();
        _db.WorkIqFiles.Add(new WorkIqFileDb { Id = mine, CompanyId = Co, OwnerUserId = Owner, Name = "plan.txt" });
        _db.WorkIqFiles.Add(new WorkIqFileDb { Id = theirs, CompanyId = Co, OwnerUserId = Bea, Name = "private.txt" });
        _db.Products.Add(new ProductDB { Id = 5, CompanyId = Co, OwnerId = Bea, Name = "P5", Kit = "asset", Status = "active", GeneralAccess = "restricted" });
        await _db.SaveChangesAsync();
        var evidence = Evidence(_db, Owner);
        var viewer = new ClaimsPrincipal(new ClaimsIdentity("test"));
        Task<EvidenceState> Check(long company, string type, string reference) => evidence.CheckAsync(company, viewer, Owner, type, reference, default);

        Assert.Equal((true, "plan.txt"), ((await Check(Co, "file", mine.ToString())).CanOpen, (await Check(Co, "file", mine.ToString())).Name));
        foreach (var closed in new[] { await Check(Co, "file", theirs.ToString()), await Check(Co, "product", "5"), await Check(2, "file", mine.ToString()) })
            Assert.Equal(new EvidenceState(false, null, null), closed);
        Assert.False(await evidence.ExistsAsync(2, "product", "5", default));
        Assert.False(await evidence.ExistsAsync(Co, "link", "http://example.test", default));
    }

    // ------------------------------------------------------------------ the API

    private ApprovalsController Controller(long user, string? principalType = null)
    {
        var claims = principalType == null ? Array.Empty<Claim>() : new[] { new Claim("principal_type", principalType) };
        return new ApprovalsController(_svc, new Me { UserId = user })
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };
    }

    [Theory]
    [InlineData("service")]
    [InlineData("support")]
    public async Task Api_ANonPersonTokenCanNeverDecide_EvenWithThePermission(string principalType)
    {
        var id = (await _svc.CreateAsync(Bot(), Input(), default)).Id;
        // same account, permissions and ownership as an eligible approver: only the token's principal type differs
        var refused = Assert.IsType<ObjectResult>(await Controller(Owner, principalType).Approve(id, new DecisionInput("ok"), default));
        Assert.Equal(404, refused.StatusCode);   // a non-person doesn't even supervise the agent
        Assert.Equal("pending", (await _db.ApprovalRequests.AsNoTracking().SingleAsync(r => r.Id == id)).Status);
        Assert.IsType<OkObjectResult>(await Controller(Owner).Approve(id, new DecisionInput("ok"), default));
    }

    [Fact]
    public async Task Inbox_ListsADataAccessRequestOnlyForItsDecider_AndTheRequesterCannotApproveIt()
    {
        _db.Products.Add(new ProductDB { Id = 7, CompanyId = Co, OwnerId = Owner, Name = "P7", Kit = "asset", Status = "active" });
        _db.Workflows.Add(new WorkflowDB
        {
            Id = 70, CompanyId = Co, OwnerId = Bea, ProductId = 7, Type = "access", Status = "pending",
            Initiative = "Read access to P7", Justification = "factory-test access", RequestedDays = 5,
        });
        await _db.SaveChangesAsync();
        DataAccessRequests Data(long user) => new(_db, new Me { UserId = user }, new ResourceAccessEvaluator(_db, new Me { UserId = user }), null!, null!,
            new ConfigurationBuilder().Build(), NullLogger<DataAccessRequests>.Instance, Microsoft.Extensions.Options.Options.Create(new AccessPolicyOptions()),
            new ServiceCollection().BuildServiceProvider(), new Audit(_db));

        async Task<JsonElement> Inbox(long user)
        {
            var result = Assert.IsType<OkObjectResult>(await Controller(user).Inbox(Data(user), null!, new ResourceAccessEvaluator(_db, new Me { UserId = user }), default));
            return JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        var forOwner = await Inbox(Owner);
        Assert.Equal(1, forOwner.GetProperty("dataAccess").GetArrayLength());
        Assert.False(forOwner.TryGetProperty("data", out _));   // the web client would take "data" to be the whole answer
        Assert.Equal(0, (await Inbox(Bea)).GetProperty("dataAccess").GetArrayLength());   // the requester
        Assert.Equal(0, (await Inbox(Ana)).GetProperty("dataAccess").GetArrayLength());   // may approve agent requests, not data access

        var own = await Assert.ThrowsAsync<DataAccessException>(() => Data(Bea).ApproveAsync(new ClaimsPrincipal(), 70, null, null, default));
        Assert.Equal("You can't decide your own request.", own.Message);
        Assert.Equal("pending", (await _db.Workflows.AsNoTracking().SingleAsync(w => w.Id == 70)).Status);
    }

    [Fact]
    public async Task Inbox_SendsDataAccessTimesAsUtc()
    {
        // the real column has no time zone, so a stored UTC time is read back with no kind
        var stored = new DateTime(2026, 3, 1, 4, 36, 9, DateTimeKind.Unspecified);
        _db.Products.Add(new ProductDB { Id = 7, CompanyId = Co, OwnerId = Owner, Name = "P7", Kit = "asset", Status = "active" });
        _db.Workflows.Add(new WorkflowDB
        {
            Id = 70, CompanyId = Co, OwnerId = Bea, ProductId = 7, Type = "access", Status = "pending",
            Initiative = "Read access to P7", Justification = "factory-test access", RequestedDays = 5, CreatedDate = stored,
        });
        await _db.SaveChangesAsync();
        var me = new Me { UserId = Owner };
        var data = new DataAccessRequests(_db, me, new ResourceAccessEvaluator(_db, me), null!, null!, new ConfigurationBuilder().Build(),
            NullLogger<DataAccessRequests>.Instance, Microsoft.Extensions.Options.Options.Create(new AccessPolicyOptions()),
            new ServiceCollection().BuildServiceProvider(), new Audit(_db));

        var result = Assert.IsType<OkObjectResult>(await Controller(Owner).Inbox(data, null!, new ResourceAccessEvaluator(_db, me), default));
        var sent = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("2026-03-01T04:36:09Z", sent.GetProperty("dataAccess")[0].GetProperty("created").GetString());
    }

    // ------------------------------------------------------------------ separation of duties

    [Fact]
    public async Task APersonWhoAskedCanNeitherDecideNorBeDelegatedTo()
    {
        _people.Add(Bea, decide: true, request: true);
        var id = (await _svc.CreateAsync(Person(Bea), Input(users: new() { Bea, Owner }), default)).Id;
        Assert.Equal(403, (await Refused(() => _svc.DecideAsync(Person(Bea), id, true, new("ok"), default))).Status);
        Assert.DoesNotContain(await _svc.DelegatesAsync(Person(Owner), id, default), p => JsonSerializer.SerializeToElement(p).GetProperty("id").GetInt64() == Bea);
        Assert.Equal(400, (await Refused(() => _svc.DelegateAsync(Person(Owner), id, Bea, null, default))).Status);

        // even a stored delegation to the requester gives them nothing
        (await _db.ApprovalRequests.SingleAsync(r => r.Id == id)).DelegateUserId = Bea;
        await _db.SaveChangesAsync();
        Assert.Equal(403, (await Refused(() => _svc.DecideAsync(Person(Bea), id, true, new("ok"), default))).Status);
    }

    [Fact]
    public async Task OnlyTheRequesterCanUseOrWithdraw()
    {
        var approved = (await _svc.CreateAsync(Bot(), Input(), default)).Id;
        await _svc.DecideAsync(Person(Owner), approved, true, new(null), default);
        Assert.Equal(403, (await Refused(() => _svc.UseAsync(Person(Owner), approved, "merge branch x", default))).Status);
        Assert.Null((await _db.ApprovalRequests.AsNoTracking().SingleAsync(r => r.Id == approved)).UsedAt);

        var pending = (await _svc.CreateAsync(Bot(), Input(), default)).Id;
        Assert.Equal(403, (await Refused(() => _svc.WithdrawAsync(Person(Owner), pending, default))).Status);
        Assert.Equal("pending", (await _db.ApprovalRequests.AsNoTracking().SingleAsync(r => r.Id == pending)).Status);
    }

    // ------------------------------------------------------------------ notices

    [Fact]
    public async Task Notices_CarryNothingTheRequesterWrote()
    {
        await _svc.CreateAsync(Bot(), Input(title: "@[x](user:13) @channel https://example.test"), default);
        Assert.NotEmpty(_notify.Sent);
        Assert.All(_notify.Sent, s =>
        {
            Assert.DoesNotContain("@", s);
            Assert.DoesNotContain("example.test", s);
        });
    }

    // ------------------------------------------------------------------ a complete inbox

    private static ApprovalRequestDb Row(long requester, params long[] approvers) => new()
    {
        CompanyId = Co, RequesterUserId = requester, Title = "t", Why = "w", Kind = "merge", Action = "a",
        ExpiresAt = DateTime.UtcNow.AddHours(1), ApproverUserIds = approvers.ToList(),
    };

    [Fact]
    public async Task Inbox_IsNotCutShortByOtherPeoplesRequests()
    {
        var oldest = Row(Agent);
        _db.ApprovalRequests.Add(oldest);
        await _db.SaveChangesAsync();
        _db.ApprovalRequests.AddRange(Enumerable.Range(0, 600).Select(_ => Row(555, Ana)));
        await _db.SaveChangesAsync();
        Assert.Equal(oldest.Id, Assert.Single(await _svc.ListAsync(Person(Owner), default)).Id);
    }

    [Fact]
    public void Inbox_ScopeFilterRunsInTheRealDatabase()
    {
        // translation only: nothing connects
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=none").Options);
        var sql = ApprovalService.InScope(db.ApprovalRequests, Co, Owner, new() { Agent }).ToQueryString();
        Assert.Contains("\"ApproverUserIds\"", sql);
        Assert.Contains("\"ApproverRoleIds\"", sql);
        Assert.DoesNotContain("LIMIT", sql);
    }

    // ------------------------------------------------------------------ permissions for existing companies

    private static RoleDB Role(long company, params (string Area, string Permission)[] scopes) => new()
    {
        CompanyId = company,
        Scopes = scopes.GroupBy(s => s.Area).ToDictionary(g => g.Key, g => g.Select(s => s.Permission).ToList()),
    };

    [Fact]
    public void Backfill_GivesAdminRolesDecideOnce_AndNeverUndoesAnAdminsChoice()
    {
        var admin = Role(1, ("company", "companyUpdate"));
        var member = Role(1, ("company", "companyRead"));
        var configuredAdmin = Role(2, ("company", "companyUpdate"));       // decide was removed here
        var agentRole = Role(2, ("approvals", "request"));
        var roles = new[] { admin, member, configuredAdmin, agentRole };

        Assert.Equal(1, ApprovalPermissionBackfill.Apply(roles));
        Assert.Equal(new[] { "decide" }, admin.Scopes!["approvals"]);
        Assert.False(member.Scopes!.ContainsKey("approvals"));
        Assert.False(configuredAdmin.Scopes!.ContainsKey("approvals"));
        Assert.Equal(0, ApprovalPermissionBackfill.Apply(roles));
    }

    [Fact]
    public void AnApproverMayLetAgentsAsk_WithoutHoldingThatPermission()
    {
        ClaimsPrincipal With(string permission) => new(new ClaimsIdentity(new[] { new Claim("scope", "approvals:" + permission) }, "test"));
        var agentRole = new Dictionary<string, List<string>> { ["approvals"] = new() { "request" } };
        Assert.Empty(DirectoryGuard.Missing(With("decide"), agentRole));
        Assert.Equal(new[] { "approvals:request" }, DirectoryGuard.Missing(With("other"), agentRole));
        var approverRole = new Dictionary<string, List<string>> { ["approvals"] = new() { "decide" } };
        Assert.Equal(new[] { "approvals:decide" }, DirectoryGuard.Missing(With("request"), approverRole));
    }
}
