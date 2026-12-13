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
/// DELETE /explorer through the REAL ResourceAccessEvaluator (in-memory database, real grants and users), so the
/// second-user 403 is proven against the same access decision production uses, not a stub.
/// </summary>
public class ExplorerDeleteRealEvaluatorTests
{
    private const long Co = 7, OwnerId = 1, Alice = 2, Bob = 3, RoleId = 50;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Co;
        public long RoleId => ExplorerDeleteRealEvaluatorTests.RoleId;
    }

    private static ClaimsPrincipal WithQuerySave() => new(new ClaimsIdentity(new[] { new Claim("scope", "explorer:querySave") }, "test"));
    private static ClaimsPrincipal WithoutQuerySave() => new(new ClaimsIdentity(new[] { new Claim("scope", "explorer:queriesList") }, "test"));

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("explorer-delete-real-" + Guid.NewGuid()).Options);
        foreach (var (id, name) in new[] { (OwnerId, "Owner"), (Alice, "Alice"), (Bob, "Bob") })
            db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Email = $"{name.ToLower()}@example.test", Status = "active", RoleId = RoleId });
        db.SaveChanges();
        return db;
    }

    private static long Query(AppDbContext db)
    {
        var e = new ExplorerDb { Name = "factory-test delete-guard", Input = "SELECT 1", SourceFrom = "product", SourceEntity = "1", CompanyId = Co, OwnerId = OwnerId };
        db.Explorers.Add(e);
        db.SaveChanges();
        return e.Id;
    }

    /// <summary>Restricts the query to one named person (the first grant closes it to everyone else).</summary>
    private static void GrantTo(AppDbContext db, long queryId, long userId)
    {
        var g = new ResourceGrantDb { Id = Guid.NewGuid(), CompanyId = Co, ResourceKind = ResourceGrantKinds.Explorer, ResourceId = queryId.ToString(), Name = "grant", Status = "active", OwnerUserId = OwnerId };
        g.Permissions.Add(new ResourceGrantPermissionDb { GrantId = g.Id, PermissionKey = "querySave" });
        g.Principals.Add(new ResourceGrantPrincipalDb { GrantId = g.Id, PrincipalKind = "user", PrincipalId = userId });
        db.ResourceGrants.Add(g);
        db.SaveChanges();
    }

    private static async Task<IActionResult> DeleteAs(AppDbContext db, long caller, ClaimsPrincipal principal, params long[] ids)
    {
        var me = new Me { UserId = caller };
        var controller = new ExplorerController(null!, db, null!, null!, null!, me, null!, null!, new ResourceAccessEvaluator(db, me), null!, null)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } },
        };
        return await controller.Delete(new ExplorerDeleteModel { Queries = ids.Select(i => i.ToString()).ToList() });
    }

    [Fact]
    public async Task SecondUser_NotGranted_Gets403_AndQueryRemains()
    {
        var db = NewDb();
        var id = Query(db);
        GrantTo(db, id, Alice);   // only Alice (and the owner) hold it

        var result = await DeleteAs(db, Bob, WithQuerySave(), id);

        result.Should().BeAssignableTo<ForbidResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeTrue("Bob owns nothing and holds no grant on it");
    }

    [Fact]
    public async Task Owner_DeletesOwn_EvenWhenSharedWithSomeoneElse()
    {
        var db = NewDb();
        var id = Query(db);
        GrantTo(db, id, Alice);

        var result = await DeleteAs(db, OwnerId, WithQuerySave(), id);

        result.Should().BeOfType<NoContentResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeFalse();
    }

    [Fact]
    public async Task GrantedUser_CanDelete()
    {
        var db = NewDb();
        var id = Query(db);
        GrantTo(db, id, Alice);

        var result = await DeleteAs(db, Alice, WithQuerySave(), id);

        result.Should().BeOfType<NoContentResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeFalse();
    }

    [Fact]
    public async Task RoleWithoutQuerySave_Gets403_EvenOnAnUnsharedQuery()
    {
        var db = NewDb();
        var id = Query(db);

        var result = await DeleteAs(db, Bob, WithoutQuerySave(), id);

        result.Should().BeAssignableTo<ForbidResult>();
        (await db.Explorers.AnyAsync(e => e.Id == id)).Should().BeTrue();
    }

    [Fact]
    public async Task BulkMix_RealEvaluator_DeletesOnlyTheCallersOwnOrGranted()
    {
        var db = NewDb();
        var shared = Query(db); GrantTo(db, shared, Alice);   // closed to Bob
        var open = Query(db); GrantTo(db, open, Bob);          // Bob is granted

        var result = await DeleteAs(db, Bob, WithQuerySave(), shared, open);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value!;
        ((List<long>)body.GetType().GetProperty("deleted")!.GetValue(body)!).Should().Equal(open);
        ((List<long>)body.GetType().GetProperty("failed")!.GetValue(body)!).Should().Equal(shared);
        (await db.Explorers.AnyAsync(e => e.Id == shared)).Should().BeTrue();
        (await db.Explorers.AnyAsync(e => e.Id == open)).Should().BeFalse();
    }
}
