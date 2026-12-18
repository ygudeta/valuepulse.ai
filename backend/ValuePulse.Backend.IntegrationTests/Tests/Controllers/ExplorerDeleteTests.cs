using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// DELETE /explorer must delete only queries the caller owns or may change. These run the real controller
/// action against an in-memory database, with the permission evaluator and current user stubbed, so two
/// different users can be played against the same data.
/// </summary>
public class ExplorerDeleteTests
{
    private const long Company = 1, OtherCompany = 2, Owner = 10, Other = 20;

    private sealed class FakeUser : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId { get; init; } = Company;
        public long RoleId { get; init; } = 1;
    }

    /// <summary>Allows a permission check only when the caller owns the query or has been listed as permitted.</summary>
    private sealed class FakeAccess : IResourceAccessEvaluator
    {
        private readonly AppDbContext _db;
        private readonly long _caller;
        private readonly HashSet<long> _permitted;
        public readonly List<(long Id, string Key)> Checks = new();
        public FakeAccess(AppDbContext db, long caller, IEnumerable<long>? permitted = null)
        {
            _db = db; _caller = caller; _permitted = (permitted ?? Array.Empty<long>()).ToHashSet();
        }
        public async Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        {
            Checks.Add((explorerId, permissionKey));
            var e = await _db.Explorers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == explorerId, ct);
            return e != null && (e.OwnerId == _caller || _permitted.Contains(explorerId));
        }
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(
            string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("explorer-delete-" + Guid.NewGuid()).Options);

    private static async Task<long> SeedAsync(AppDbContext db, long owner, long company = Company, string name = "factory-test delete-guard")
    {
        var e = new ExplorerDb { Name = name, Input = "SELECT 1", SourceFrom = "product", SourceEntity = "1", CompanyId = company, OwnerId = owner };
        db.Explorers.Add(e);
        await db.SaveChangesAsync();
        return e.Id;
    }

    /// <summary>Records audit writes instead of inserting them (the real log uses raw SQL).</summary>
    private sealed class CapturingLog : AccessEventLog
    {
        public readonly List<(long Company, string Kind, string ResourceId, long? User, string Action, bool Allowed)> Events = new();
        public CapturingLog() : base(null!, null!, null!, null!) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Events.Add((companyId, kind, resourceId, userId, action, allowed));
            return Task.CompletedTask;
        }
    }

    private static ExplorerController NewController(AppDbContext db, long caller, FakeAccess access, AccessEventLog? log = null) =>
        new(null!, db, null!, null!, null!, new FakeUser { UserId = caller }, null!, null!, access, null!, log)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static ExplorerDeleteModel Ids(params long[] ids) => new() { Queries = ids.Select(i => i.ToString()).ToList() };

    [Fact]
    public async Task NonOwnerWithoutPermission_Gets403_AndQueryRemains()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, Owner);

        var result = await NewController(db, Other, new FakeAccess(db, Other)).Delete(Ids(id));

        result.Should().BeAssignableTo<ForbidResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeTrue("a user with no rights must not delete someone else's query");
    }

    [Fact]
    public async Task Owner_CanDeleteOwnQuery()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, Owner);

        var result = await NewController(db, Owner, new FakeAccess(db, Owner)).Delete(Ids(id));

        result.Should().BeOfType<NoContentResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeFalse();
    }

    [Fact]
    public async Task SuccessfulDelete_WritesAuditEvent_NamingActorAndQuery_AndDeniedWritesNone()
    {
        await using var db = NewDb();
        var mine = await SeedAsync(db, Other, name: "factory-test mine");
        var theirs = await SeedAsync(db, Owner, name: "factory-test theirs");
        var log = new CapturingLog();

        await NewController(db, Other, new FakeAccess(db, Other), log).Delete(Ids(mine, theirs));

        log.Events.Should().ContainSingle();
        log.Events[0].Should().Be((Company, "explorer", mine.ToString(), (long?)Other, "explorer.delete", true));
    }

    [Fact]
    public async Task UserWithQuerySavePermission_CanDeleteOthersQuery()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, Owner);
        var access = new FakeAccess(db, Other, new[] { id });

        var result = await NewController(db, Other, access).Delete(Ids(id));

        result.Should().BeOfType<NoContentResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeFalse();
        access.Checks.Should().Contain((id, "querySave"));
        access.Checks.Should().NotContain(c => c.Key == "queryDelete");
    }

    [Fact]
    public async Task BulkMix_DeletesOnlyPermittedIds_AndReportsTheRestAsFailed()
    {
        await using var db = NewDb();
        var mine = await SeedAsync(db, Other, name: "factory-test mine");
        var theirs = await SeedAsync(db, Owner, name: "factory-test theirs");

        var result = await NewController(db, Other, new FakeAccess(db, Other)).Delete(Ids(mine, theirs));

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"deleted\":[" + mine + "]").And.Contain("\"failed\":[" + theirs + "]");
        (await db.Explorers.AnyAsync(e => e.Id == mine)).Should().BeFalse();
        (await db.Explorers.AnyAsync(e => e.Id == theirs)).Should().BeTrue();
    }

    [Fact]
    public async Task IdFromAnotherCompany_IsNeverDeleted_AndLooksLikeAnyOtherNonDeletableId()
    {
        await using var db = NewDb();
        var foreign = await SeedAsync(db, Other, company: OtherCompany);
        var access = new FakeAccess(db, Other, new[] { foreign }); // even a permissive evaluator must not matter across companies

        var result = await NewController(db, Other, access).Delete(Ids(foreign));

        result.Should().BeAssignableTo<ForbidResult>();
        (await db.Explorers.AnyAsync(e => e.Id == foreign)).Should().BeTrue();
    }

    [Fact]
    public async Task EmptyOrNonNumericList_StillReturns400()
    {
        await using var db = NewDb();
        var c = NewController(db, Owner, new FakeAccess(db, Owner));

        (await c.Delete(new ExplorerDeleteModel { Queries = new() })).Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().Be("A list of query IDs must be provided.");
        (await c.Delete(new ExplorerDeleteModel { Queries = new() { "abc" } })).Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().Be("No valid query IDs were provided.");
    }
}
