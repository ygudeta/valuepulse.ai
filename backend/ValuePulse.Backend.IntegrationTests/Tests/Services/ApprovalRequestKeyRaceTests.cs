using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Two creates with the same requestKey can both pass the lookup; the unique index refuses the second save.</summary>
public class ApprovalRequestKeyRaceTests
{
    private const long Co = 1, Owner = 1, Agent = 100;

    /// <summary>The in-memory database has no unique indexes, so this plays the index: the other call saves first, ours fails.</summary>
    private sealed class LosingSave(DbContextOptions<AppDbContext> other) : SaveChangesInterceptor
    {
        public string? OtherKey;
        public bool Armed;
        public long OtherId;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Armed || !e.Context!.ChangeTracker.Entries<ApprovalRequestDb>().Any(x => x.State == EntityState.Added)) return result;
            Armed = false;
            if (OtherKey != null)
            {
                await using var db = new AppDbContext(other);
                var row = new ApprovalRequestDb
                {
                    Id = 5000, CompanyId = Co, RequesterUserId = Agent, Title = "factory-test first", Why = "w", Kind = "merge", Risk = "low",
                    Action = "a", EvidenceJson = "[]", ExpiresAt = DateTime.UtcNow.AddHours(1), RequestKey = OtherKey,
                };
                db.ApprovalRequests.Add(row);
                await db.SaveChangesAsync(ct);
                OtherId = row.Id;
            }
            throw new DbUpdateException("duplicate key");
        }
    }

    private sealed class People : IApprovalPeople
    {
        private readonly Dictionary<long, ApprovalPerson> _all = new()
        {
            [Owner] = new ApprovalPerson(Owner, "owner", "person", true, false, true, Array.Empty<long>()),
            [Agent] = new ApprovalPerson(Agent, "agent", "service", true, true, false, Array.Empty<long>()),
        };
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null) =>
            Task.FromResult(_all.Where(x => only == null || only.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));
    }

    private sealed class Notifier : IApprovalNotifier
    {
        public int Sent;
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) { Sent++; return Task.FromResult<string?>(null); }
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) { Sent++; return Task.FromResult<string?>(null); }
    }

    private sealed class Evidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) => Task.FromResult(true);
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) =>
            Task.FromResult(new EvidenceState(true, "/open", "name"));
    }

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private readonly LosingSave _race;
    private readonly AppDbContext _db;
    private readonly Notifier _notify = new();
    private readonly ApprovalService _svc;

    public ApprovalRequestKeyRaceTests()
    {
        var name = Guid.NewGuid().ToString();
        var root = new InMemoryDatabaseRoot();
        DbContextOptionsBuilder<AppDbContext> Options() => new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name, root);
        _race = new LosingSave(Options().Options);
        _db = new AppDbContext(Options().AddInterceptors(_race).Options);
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Co, ClientId = "a", OwnerUserId = Owner });
        _db.SaveChanges();
        _svc = new ApprovalService(_db, new People(), _notify, new Evidence(), new Audit(_db), new ConfigurationBuilder().Build());
    }

    private Task<(long Id, bool Created)> Create(string? key) => _svc.CreateAsync(new ApprovalCaller(Agent, Co, true, new ClaimsPrincipal()),
        new ApprovalInput("factory-test merge", "because", "merge", "low", "merge branch x", null, null, null, DateTime.UtcNow.AddHours(1), key), default);

    [Fact]
    public async Task LosingTheRace_ReturnsTheOtherRequest_WithoutASecondRowOrNotice()
    {
        _race.Armed = true;
        _race.OtherKey = "k1";

        var (id, created) = await Create("k1");

        Assert.False(created);
        Assert.Equal(_race.OtherId, id);
        Assert.Equal(1, await _db.ApprovalRequests.CountAsync());
        Assert.Equal(0, _notify.Sent);
        // the refused row must not linger and be saved by the next write
        await _db.SaveChangesAsync();
        Assert.Equal(1, await _db.ApprovalRequests.CountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("k1")]
    public async Task AFailedSave_ThatIsNotADuplicateKey_IsStillAnError(string? key)
    {
        _race.Armed = true;

        await Assert.ThrowsAsync<DbUpdateException>(() => Create(key));
    }
}
