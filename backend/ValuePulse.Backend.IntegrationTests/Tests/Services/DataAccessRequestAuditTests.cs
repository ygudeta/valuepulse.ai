using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Data access request create / withdraw / approve / reject each write one audit event (request.*), with the actor,
/// the product and a detail; refused actions write none; a failing audit write never breaks the request.
/// In-memory database, hand-made fakes, no services.
/// </summary>
public class DataAccessRequestAuditTests
{
    private const long Co = 1, Owner = 20, Requester = 30, Other = 31;

    private sealed record Written(long CompanyId, string Kind, string ResourceId, long? UserId, string Action, bool Allowed,
        string? Via, Guid? GrantId, string? Detail, bool Collapse);

    private sealed class CapturingLog : AccessEventLog
    {
        public readonly List<Written> Events = new();
        public CapturingLog(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Events.Add(new Written(companyId, kind, resourceId, userId, action, allowed, via, grantId, detail, collapse));
            return Task.CompletedTask;
        }
    }

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; set; }
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    /// <summary>Nobody has read access yet (so a request is allowed); everything else is denied.</summary>
    private sealed class NoAccess : IResourceAccessEvaluator
    {
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(permissionKey == "productsList");
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(
            string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(new Dictionary<string, IReadOnlyDictionary<string, bool>>());
    }

    /// <summary>Makes the grant row the real service would (the request code then marks it as a request grant).</summary>
    private sealed class FakeGrants : IResourceGrantService
    {
        private readonly AppDbContext _db;
        public FakeGrants(AppDbContext db) => _db = db;
        public async Task<ResourceGrantDto> CreateAsync(string resourceKind, string resourceId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default)
        {
            var g = new ResourceGrantDb
            {
                Id = Guid.NewGuid(), CompanyId = Co, ResourceKind = resourceKind, ResourceId = resourceId, Name = payload.Name ?? "",
                Status = "active", OwnerUserId = Owner, Expiry = DateTime.Parse(payload.Expiry!, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime(),
            };
            _db.ResourceGrants.Add(g);
            await _db.SaveChangesAsync(ct);
            return new ResourceGrantDto { Id = g.Id.ToString() };
        }
        public Task<IReadOnlyList<ResourceGrantDto>> ListAsync(string resourceKind, string resourceId, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResourceGrantDto?> GetAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResourceGrantDto?> UpdateAsync(string resourceKind, string resourceId, Guid grantId, ResourceGrantWritePayload payload, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string resourceKind, string resourceId, Guid grantId, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResourceGrantDto?> SetExpiryAsync(string resourceKind, string resourceId, Guid grantId, DateTime expiryUtc, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public Me Current = null!;
        public DataAccessRequests Requests = null!;
        public CapturingLog? Log;
        public long ProductA, ProductB;
        public ClaimsPrincipal User = new();
    }

    private static Rig NewRig(bool captureEvents = true)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Co, Name = "Member", Status = "active", Note = "", Scopes = new() });
        foreach (var id in new[] { Owner, Requester, Other })
            db.Users.Add(new UserDB { Id = id, CompanyId = Co, RoleId = 1, Status = "active", Kind = "person", Name = $"User {id}", Email = $"user{id}@example.test" });
        var a = new ProductDB { CompanyId = Co, Name = "factory-test A", Kit = "360", Status = "active", OwnerId = Owner };
        var b = new ProductDB { CompanyId = Co, Name = "factory-test B", Kit = "360", Status = "active", OwnerId = Owner };
        db.Products.AddRange(a, b);
        db.SaveChanges();
        var me = new Me { UserId = Requester };
        var log = captureEvents ? new CapturingLog(db) : null;
        // when not capturing, the real AccessEventLog runs on a disposed context (the "audit write fails" case)
        var broken = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        broken.Dispose();
        AccessEventLog events = log ?? new AccessEventLog(broken, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var requests = new DataAccessRequests(db, me, new NoAccess(), new FakeGrants(db), null!, new ConfigurationBuilder().Build(),
            NullLogger<DataAccessRequests>.Instance, Options.Create(new AccessPolicyOptions()), new ServiceCollection().BuildServiceProvider(), events);
        return new Rig { Db = db, Current = me, Requests = requests, Log = log, ProductA = a.Id, ProductB = b.Id };
    }

    private const string Why = "  I need this to prepare the quarterly review.  ";

    [Fact]
    public async Task Create_writes_one_request_create_event_for_the_requester()
    {
        var r = NewRig();
        var dto = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);

        var e = r.Log!.Events.Should().ContainSingle().Subject;
        e.Action.Should().Be("request.create");
        e.Kind.Should().Be("product");
        e.ResourceId.Should().Be(r.ProductA.ToString());
        e.UserId.Should().Be(Requester);
        e.Allowed.Should().BeTrue();
        e.Via.Should().Be("change");
        e.Collapse.Should().BeFalse();
        e.Detail.Should().Be($"request #{dto.Id}: 7 days · I need this to prepare the quarterly review.");
    }

    [Fact]
    public async Task Withdraw_writes_one_request_withdraw_event_for_the_requester()
    {
        var r = NewRig();
        var dto = await r.Requests.CreateAsync(r.User, r.ProductB, Why, 7, default);
        r.Log!.Events.Clear();

        await r.Requests.WithdrawAsync(r.User, dto.Id, default);

        var e = r.Log.Events.Should().ContainSingle().Subject;
        e.Action.Should().Be("request.withdraw");
        e.UserId.Should().Be(Requester);
        e.ResourceId.Should().Be(r.ProductB.ToString());
        e.Detail.Should().Contain($"request #{dto.Id}");
    }

    [Fact]
    public async Task Approve_writes_request_approve_by_the_approver_with_grant_id_and_end_date()
    {
        var r = NewRig();
        var dto = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);
        r.Log!.Events.Clear();
        r.Current.UserId = Owner; // the product's owner decides
        var until = DateTime.UtcNow.AddDays(5);

        var done = await r.Requests.ApproveAsync(r.User, dto.Id, until, null, default);

        var e = r.Log.Events.Should().ContainSingle().Subject;
        e.Action.Should().Be("request.approve");
        e.UserId.Should().Be(Owner).And.NotBe(Requester);
        e.ResourceId.Should().Be(r.ProductA.ToString());
        e.GrantId.Should().Be(done.GrantId).And.NotBeNull();
        e.Detail.Should().Contain($"request #{dto.Id}").And.Contain(until.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task Reject_writes_request_reject_by_the_decider_with_the_note()
    {
        var r = NewRig();
        var dto = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);
        r.Log!.Events.Clear();
        r.Current.UserId = Owner;

        await r.Requests.RejectAsync(r.User, dto.Id, "  Ask your lead first.  ", default);

        var e = r.Log.Events.Should().ContainSingle().Subject;
        e.Action.Should().Be("request.reject");
        e.UserId.Should().Be(Owner);
        e.Detail.Should().Be($"request #{dto.Id}: Ask your lead first.");
    }

    [Fact]
    public async Task Repeated_requests_each_write_an_event_that_is_never_collapsed()
    {
        var r = NewRig();
        var first = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);
        await r.Requests.WithdrawAsync(r.User, first.Id, default); // so a second pending request is allowed
        var second = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);

        var creates = r.Log!.Events.Where(e => e.Action == "request.create").ToList();
        creates.Should().HaveCount(2);
        creates.Should().OnlyContain(e => !e.Collapse);
        creates.Select(e => e.Detail).Should().OnlyHaveUniqueItems();
        second.Id.Should().NotBe(first.Id);
    }

    [Fact]
    public async Task Refused_actions_keep_their_errors_and_write_no_event()
    {
        var r = NewRig();

        // too short a justification, unknown product, unknown request
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.CreateAsync(r.User, r.ProductA, "short", 7, default))).Status.Should().Be(400);
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.CreateAsync(r.User, 9999, Why, 7, default))).Status.Should().Be(404);
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.WithdrawAsync(r.User, 9999, default))).Status.Should().Be(404);

        var dto = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);
        // a second pending request on the same product
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default))).Status.Should().Be(409);
        // deciding your own request
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.RejectAsync(r.User, dto.Id, "no", default))).Status.Should().Be(403);
        // withdrawing someone else's request
        r.Current.UserId = Other;
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.WithdrawAsync(r.User, dto.Id, default))).Status.Should().Be(403);
        // a decision without a note, then on a request that is no longer pending
        r.Current.UserId = Owner;
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.RejectAsync(r.User, dto.Id, "  ", default))).Status.Should().Be(400);
        await r.Requests.RejectAsync(r.User, dto.Id, "Not now.", default);
        r.Log!.Events.Clear();
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.RejectAsync(r.User, dto.Id, "again", default))).Status.Should().Be(409);
        r.Current.UserId = Requester;
        (await Assert.ThrowsAsync<DataAccessException>(() => r.Requests.WithdrawAsync(r.User, dto.Id, default))).Status.Should().Be(409);

        r.Log.Events.Should().BeEmpty();
        r.Db.Workflows.Count(w => w.Type == "access").Should().Be(1);
    }

    [Fact]
    public async Task A_failing_audit_write_does_not_break_the_request_actions()
    {
        // the real AccessEventLog on a disposed context: every write throws inside it, and must be swallowed
        var r = NewRig(captureEvents: false);

        var created = await r.Requests.CreateAsync(r.User, r.ProductA, Why, 7, default);
        created.Status.Should().Be("pending");

        var other = await r.Requests.CreateAsync(r.User, r.ProductB, Why, 7, default);
        (await r.Requests.WithdrawAsync(r.User, other.Id, default)).Status.Should().Be("withdrawn");

        r.Current.UserId = Owner;
        var approved = await r.Requests.ApproveAsync(r.User, created.Id, DateTime.UtcNow.AddDays(3), null, default);
        approved.Status.Should().Be("approved");
        approved.GrantId.Should().NotBeNull();

        r.Current.UserId = Requester;
        var again = await r.Requests.CreateAsync(r.User, r.ProductB, Why, 7, default);
        r.Current.UserId = Owner;
        (await r.Requests.RejectAsync(r.User, again.Id, "No.", default)).Status.Should().Be("rejected");
        r.Db.AccessEvents.Should().BeEmpty("no audit write got through, so this run really is the failing case");
    }

    /// <summary>The Audit log page's sentence says it was a request: never that the product was created or approved.</summary>
    [Theory]
    [InlineData("request.create", "Requested access to the product “Sales”")]
    [InlineData("request.withdraw", "Withdrew an access request for the product “Sales”")]
    [InlineData("request.approve", "Approved an access request for the product “Sales”")]
    [InlineData("request.reject", "Rejected an access request for the product “Sales”")]
    public void The_audit_log_sentence_names_the_request(string action, string sentence) =>
        AuditSentence.Of(action, "product", "Sales", "5").Should().Be(sentence);

    /// <summary>An AI agent's events hold references, never free text (the reason or the rejection note).</summary>
    [Theory]
    [InlineData("request.create", "request #5: 7 days · factory-test reason", "request #5: 7 days")]
    [InlineData("request.withdraw", "request #5", "request #5")]
    [InlineData("request.approve", "request #5: access until 2027-01-02 10:00 UTC", "request #5: access until 2027-01-02 10:00 UTC")]
    [InlineData("request.reject", "request #5: 30 days is too long", "request #5")]
    public void An_agents_request_event_keeps_the_references_and_drops_free_text(string action, string detail, string kept) =>
        AgentActionScope.SafeDetail(action, "change", detail).Should().Be(kept);
}
