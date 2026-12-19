using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// S1: the product glossary endpoints follow the product's own productGlossaryRead rule (403 without it, 200 with it,
/// 404 for another company's product). In-memory database, so they run without Postgres.
/// </summary>
public class ProductGlossaryPermissionTests
{
    private sealed class FakeUser : ICurrentUserContext
    {
        public long UserId { get; init; } = 10;
        public long CompanyId { get; init; } = 1;
        public long RoleId { get; init; } = 1;
    }

    private sealed class FixedAccess : IResourceAccessEvaluator
    {
        private readonly bool _allow;
        public readonly List<string> Keys = new();
        public FixedAccess(bool allow) => _allow = allow;
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        {
            Keys.Add(permissionKey);
            return Task.FromResult(_allow);
        }
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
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
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("product-glossary-" + Guid.NewGuid()).Options);

    private static async Task<long> SeedAsync(AppDbContext db, long companyId = 1)
    {
        var p = new ProductDB { Name = "factory-test glossary", Kit = "asset", Status = "active", CompanyId = companyId, OwnerId = 10, Glossary = "secret glossary text" };
        db.Products.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static ProductsController NewController(AppDbContext db, FixedAccess access) =>
        new(null!, db, null!, null!, null!, null!, null!, new FakeUser(), null!, null!, access, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    [Fact]
    public async Task GetGlossary_WithoutPermission_Returns403_WithNoGlossaryText()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db);
        var access = new FixedAccess(false);

        var result = await NewController(db, access).GetGlossary(id);

        var obj = result.Result.Should().BeOfType<ObjectResult>().Subject;
        obj.StatusCode.Should().Be(403);
        System.Text.Json.JsonSerializer.Serialize(obj.Value).Should().NotContain("secret glossary text");
        access.Keys.Should().Equal("productGlossaryRead");
    }

    [Fact]
    public async Task GetGlossary_WithPermission_Returns200_WithText()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db);

        var result = await NewController(db, new FixedAccess(true)).GetGlossary(id);

        var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        System.Text.Json.JsonSerializer.Serialize(ok.Value).Should().Contain("secret glossary text");
    }

    [Fact]
    public async Task GetGlossary_OtherCompanyOrUnknown_Returns404_NotForbidden()
    {
        await using var db = NewDb();
        var other = await SeedAsync(db, companyId: 2);

        (await NewController(db, new FixedAccess(false)).GetGlossary(other)).Result.Should().BeOfType<NotFoundResult>();
        (await NewController(db, new FixedAccess(false)).GetGlossary(9999)).Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GlossarySuggestion_WithoutPermission_Returns403_AndNothingChanges()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db);
        var access = new FixedAccess(false);

        var result = await NewController(db, access).GlossarySuggestion(id, new GlossarySuggestionInput { Action = "accept" });

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        access.Keys.Should().Equal("productGlossaryRead");
        (await db.Products.AsNoTracking().SingleAsync(p => p.Id == id)).Glossary.Should().Be("secret glossary text");
    }

    [Fact]
    public async Task GlossarySuggestion_WithPermission_PassesTheCheck()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db);

        var result = await NewController(db, new FixedAccess(true)).GlossarySuggestion(id, new GlossarySuggestionInput { Action = "dismiss" });

        // no held-back suggestion on this product: the existing 400, not a 403
        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task UpdateGlossary_WithoutReadPermission_Returns403_AndGlossaryUnchanged()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db);

        var result = await NewController(db, new FixedAccess(false)).UpdateGlossary(id, new GlossaryUpdatePayload { Content = "changed" });

        result.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        (await db.Products.AsNoTracking().SingleAsync(p => p.Id == id)).Glossary.Should().Be("secret glossary text");
    }
}
