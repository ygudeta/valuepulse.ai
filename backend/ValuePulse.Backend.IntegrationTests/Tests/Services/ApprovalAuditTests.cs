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

/// <summary>A14: each approval event reaches the audit log, under the person or agent who caused it.</summary>
public class ApprovalAuditTests
{
    private const long Co = 1, Owner = 1, Ana = 15, Agent = 100;

    private sealed class People : IApprovalPeople
    {
        private static ApprovalPerson P(long id, bool decide, bool request, string kind) =>
            new(id, "user" + id, kind, true, request, decide, Array.Empty<long>());
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null) =>
            Task.FromResult(new[] { P(Owner, true, false, "person"), P(Ana, true, false, "person"), P(Agent, false, true, "service") }
                .Where(p => only == null || only.Contains(p.Id)).ToDictionary(p => p.Id));
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Evidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) => Task.FromResult(true);
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) =>
            Task.FromResult(new EvidenceState(true, "/open/" + reference, "name"));
    }

    private sealed class Audit : AccessEventLog
    {
        public readonly List<(string Kind, string Resource, string Action, long? User, bool Allowed)> Rows = new();
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Rows.Add((kind, resourceId, action, userId, allowed));
            return Task.CompletedTask;
        }
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Audit _audit;
    private readonly ApprovalService _svc;

    public ApprovalAuditTests()
    {
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Co, ClientId = "a", OwnerUserId = Owner });
        foreach (var id in new[] { Owner, Ana, Agent })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = "user" + id, Email = $"user{id}@example.test", Status = "active" });
        _db.SaveChanges();
        _audit = new Audit(_db);
        _svc = new ApprovalService(_db, new People(), new Notifier(), new Evidence(), _audit, new ConfigurationBuilder().Build());
    }

    private static ApprovalCaller Person(long id) => new(id, Co, false, new ClaimsPrincipal());
    private static ApprovalCaller Bot() => new(Agent, Co, true, new ClaimsPrincipal());

    private async Task<long> Make(List<EvidenceInput>? evidence = null) => (await _svc.CreateAsync(Bot(),
        new("factory-test merge", "because", "merge", "low", "merge branch x", evidence, new() { Owner, Ana }, null, DateTime.UtcNow.AddHours(1), null), default)).Id;

    private void AssertAudited(long id, string action, long user) =>
        Assert.Contains(("approval", id.ToString(), action, (long?)user, true), _audit.Rows);

    [Fact]
    public async Task DelegateOpenEvidenceApproveDeliverAndUse_AreAudited()
    {
        var id = await Make(new() { new("x", "link", "https://example.test") });
        await _svc.DelegateAsync(Person(Owner), id, Ana, "yours", default);
        await _svc.OpenEvidenceAsync(Person(Ana), id, 0, default);
        await _svc.DecideAsync(Person(Ana), id, true, new("ok"), default);
        await _svc.GetAsync(Bot(), id, 0, default);
        await _svc.UseAsync(Bot(), id, "merge branch x", default);

        AssertAudited(id, "approval.delegated", Owner);
        AssertAudited(id, "approval.evidence_opened", Ana);
        AssertAudited(id, "approval.approved", Ana);
        AssertAudited(id, "approval.decision_delivered", Agent);
        AssertAudited(id, "approval.used", Agent);
    }

    [Fact]
    public async Task Reject_IsAudited()
    {
        var id = await Make();
        await _svc.DecideAsync(Person(Owner), id, false, new("not yet"), default);

        AssertAudited(id, "approval.rejected", Owner);
    }
}
