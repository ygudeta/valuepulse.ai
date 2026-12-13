using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// A8: GET and PUT /explorer/{id}/grid keep their permission behaviour (403 without permission, success with it).
/// In-memory database, so they run without Postgres.
/// </summary>
public class ExplorerGridPermissionTests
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
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        {
            Keys.Add(permissionKey);
            return Task.FromResult(_allow);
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
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("explorer-grid-" + Guid.NewGuid()).Options);

    private static async Task<long> SeedAsync(AppDbContext db, string? grid)
    {
        var e = new ExplorerDb { Name = "factory-test grid", Input = "SELECT 1", SourceFrom = "product", SourceEntity = "1", CompanyId = 1, OwnerId = 10, Grid = grid };
        db.Explorers.Add(e);
        await db.SaveChangesAsync();
        return e.Id;
    }

    private static ExplorerController NewController(AppDbContext db, FixedAccess access) =>
        new(null!, db, null!, null!, null!, new FakeUser(), null!, null!, access, null!, null)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    [Fact]
    public async Task GetGrid_WithoutPermission_Forbids()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, "{\"steps\":[]}");
        var access = new FixedAccess(false);

        var result = await NewController(db, access).GetGrid(id);

        result.Should().BeAssignableTo<ForbidResult>();
        access.Keys.Should().Equal("queriesList");
    }

    [Fact]
    public async Task GetGrid_WithPermission_ReturnsSavedGrid()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, "{\"steps\":[]}");

        var result = await NewController(db, new FixedAccess(true)).GetGrid(id);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("{\"steps\":[]}");
    }

    [Fact]
    public async Task SaveGrid_WithoutPermission_Forbids_AndGridUnchanged()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, null);
        var access = new FixedAccess(false);

        var result = await NewController(db, access).SaveGrid(id, JsonDocument.Parse("{\"steps\":[1]}").RootElement);

        result.Should().BeAssignableTo<ForbidResult>();
        access.Keys.Should().Equal("querySave");
        (await db.Explorers.AsNoTracking().SingleAsync(e => e.Id == id)).Grid.Should().BeNull();
    }

    [Fact]
    public async Task SaveGrid_WithPermission_Saves()
    {
        await using var db = NewDb();
        var id = await SeedAsync(db, null);

        var result = await NewController(db, new FixedAccess(true)).SaveGrid(id, JsonDocument.Parse("{\"steps\":[1]}").RootElement);

        result.Should().BeOfType<NoContentResult>();
        (await db.Explorers.AsNoTracking().SingleAsync(e => e.Id == id)).Grid.Should().Be("{\"steps\":[1]}");
    }
}
