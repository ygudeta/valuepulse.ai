using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.AppBuilder;
using ValuePulse.Backend.API.Services.ObjectExplorer;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;
using T = ValuePulse.Backend.IntegrationTests.Tests.Services.AppBuilderTests;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// App access through the controller (A32): every way into an app (list, open, block data, run, history) applies the same rule. A
/// product reader the app wasn't shared with gets "not found" everywhere and doesn't see it listed; a shared reader and an editor get
/// in; a shared reader who loses product read is refused at once on all of them; running needs the action's own permission as well.
/// The product permissions are a test double the test changes between requests, as an admin revoking a grant would.
/// </summary>
public class AppBuilderAccessTests
{
    private const string Read = "productOntologyRead", Edit = "productUpdate", Query = "productQuery";

    /// <summary>The product permissions of one person, changeable mid-test.</summary>
    private sealed class Perms : IResourceAccessEvaluator
    {
        public readonly HashSet<string> Has;
        public Perms(params string[] perms) { Has = new(perms); }
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(productId == T.Product && Has.Contains(permissionKey));
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(new Dictionary<string, IReadOnlyDictionary<string, bool>>());
    }

    private const long Bea = 16; // a product reader nobody shared the app with

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new UserDB { Id = T.Owner, Name = "Owner", Email = "o@x", CompanyId = T.Co, RoleId = 1, Status = "active" },
            new UserDB { Id = T.Ana, Name = "Ana", Email = "a@x", CompanyId = T.Co, RoleId = 2, Status = "active" },
            new UserDB { Id = Bea, Name = "Bea", Email = "b@x", CompanyId = T.Co, RoleId = 2, Status = "active" });
        db.SaveChanges();
        return db;
    }

    private static (AppBuilderController Api, Perms Perms) As(long user, AppDbContext db, params string[] perms)
    {
        var scopes = new ServiceCollection().AddSingleton<IExplorerReadCheck, T.FakeReadCheck>().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var me = new T.User(user);
        var explorer = new T.FakeExplorer { ViewerIsOwner = user == T.Owner };
        var arango = new T.FakeArango();
        var actions = new OntologyActionService(arango, db, null!, me, null!, new ConfigurationBuilder().Build(), NullLogger<OntologyActionService>.Instance);
        var sets = new ObjectExplorerService(db, me, explorer, actions, scopes, arango);
        var svc = new AppBuilderService(db, me, explorer, sets, actions, arango, scopes);
        var access = new Perms(perms);
        var api = new AppBuilderController(svc, access) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        return (api, access);
    }

    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 200,
    };

    private static T2 Body<T2>(IActionResult r) => (T2)((ObjectResult)r).Value!;

    /// <summary>A published app with a table and the "Flag" action, shared with Ana only.</summary>
    private static async Task<long> PublishedAppSharedWithAna(AppDbContext db)
    {
        var (owner, _) = As(T.Owner, db, Read, Edit, Query);
        var layout = new AppLayout { Name = "factory-test access", Entity = "customer" };
        layout.Blocks.Add(new AppBlock { Id = "t1", Type = "table", Title = "Queue", Properties = new() { "Name", "Status" } });
        layout.Blocks.Add(new AppBlock { Id = "a1", Type = "action", Title = "Flag", ActionId = "a1", Label = "Flag" });
        var created = Body<AppInfo>(await owner.Create(T.Product, new AppSaveRequest { Name = "factory-test access", Layout = layout }, default));
        Assert.Equal(200, Status(await owner.Publish(T.Product, created.Id, default)));
        Assert.Equal(200, Status(await owner.Share(T.Product, created.Id, new AppShareRequest { UserIds = { T.Ana } }, default)));
        return created.Id;
    }

    private static Task<IActionResult> Run(AppBuilderController api, long appId) =>
        api.Run(T.Product, appId, "a1", new AppActionRunRequest { Keys = { "C1" }, Values = new() { ["status"] = "flagged" } }, default);

    [Fact]
    public async Task A_product_reader_the_app_was_not_shared_with_gets_not_found_everywhere_and_does_not_see_it_listed()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        // Bea can read the product and even run actions on it, but the app wasn't shared with her
        var (bea, _) = As(Bea, db, Read, Query);
        Assert.Empty(Body<List<AppInfo>>(await bea.List(T.Product, default)));
        Assert.Equal(404, Status(await bea.Open(T.Product, appId, false, null, default)));
        Assert.Equal(404, Status(await bea.Block(T.Product, appId, "t1", new AppBlockRequest(), default)));
        Assert.Equal(404, Status(await Run(bea, appId)));
        Assert.Equal(404, Status(await bea.History(T.Product, appId, default)));
        // the same answer as an app that doesn't exist
        Assert.Equal(404, Status(await bea.Open(T.Product, appId + 1000, false, null, default)));
    }

    [Fact]
    public async Task A_shared_reader_and_an_editor_get_in_and_running_also_needs_the_actions_own_permission()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        var (ana, anaPerms) = As(T.Ana, db, Read);
        Assert.Single(Body<List<AppInfo>>(await ana.List(T.Product, default)));
        Assert.Equal(200, Status(await ana.Open(T.Product, appId, false, null, default)));
        Assert.Equal(200, Status(await ana.Block(T.Product, appId, "t1", new AppBlockRequest(), default)));
        Assert.Equal(200, Status(await ana.History(T.Product, appId, default)));
        // shared, but without the permission running an action needs anywhere: refused
        Assert.Equal(403, Status(await Run(ana, appId)));
        // with it, the run reaches the ordinary action request (the test ontology can't apply it, so the item reports why)
        anaPerms.Has.Add(Query);
        var run = await Run(ana, appId);
        Assert.Equal(200, Status(run));
        Assert.Equal(1, Body<BulkRunResult>(run).Requested);

        // an editor (another builder) sees and opens it without being on the share list
        var (editor, _) = As(Bea, db, Read, Edit);
        Assert.Single(Body<List<AppInfo>>(await editor.List(T.Product, default)));
        Assert.Equal(200, Status(await editor.Open(T.Product, appId, false, null, default)));
        Assert.Equal(200, Status(await editor.Block(T.Product, appId, "t1", new AppBlockRequest(), default)));
        Assert.Equal(200, Status(await editor.History(T.Product, appId, default)));
    }

    [Fact]
    public async Task A_shared_reader_who_loses_product_read_is_refused_at_once_on_open_block_run_history_and_list()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        var (ana, perms) = As(T.Ana, db, Read, Query);
        Assert.Equal(200, Status(await ana.Open(T.Product, appId, false, null, default)));
        Assert.Equal(200, Status(await ana.Block(T.Product, appId, "t1", new AppBlockRequest(), default)));
        Assert.Equal(200, Status(await ana.History(T.Product, appId, default)));

        // an admin revokes Ana's read access to the product; she is still on the app's share list and still holds productQuery
        perms.Has.Remove(Read);
        Assert.True(await db.AppShares.AnyAsync(s => s.AppId == appId && s.UserId == T.Ana));
        Assert.Equal(403, Status(await ana.Open(T.Product, appId, false, null, default)));
        Assert.Equal(403, Status(await ana.Block(T.Product, appId, "t1", new AppBlockRequest(), default)));
        Assert.Equal(403, Status(await Run(ana, appId)));
        Assert.Equal(403, Status(await ana.History(T.Product, appId, default)));
        Assert.Equal(403, Status(await ana.List(T.Product, default)));
    }

    [Fact]
    public async Task The_service_fails_closed_without_product_read_even_for_an_editor()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        var noRead = new AppCaller(false, true, true);
        var svc = new AppBuilderService(db, new T.User(T.Owner), new T.FakeExplorer(), null!, null!, new T.FakeArango(), null!);
        Assert.Empty(await svc.ListAsync(T.Product, noRead, default));
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.OpenAsync(T.Product, appId, false, null, noRead, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.BlockAsync(T.Product, appId, "t1", new AppBlockRequest(), noRead, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(T.Product, appId, "a1", new AppActionRunRequest { Keys = { "C1" } }, noRead, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.HistoryAsync(T.Product, appId, noRead, default))).Status);
    }

    [Fact]
    public void A_duplicate_version_number_is_recognised_so_publish_retries_instead_of_failing()
    {
        var dup = new DbUpdateException("save failed", new FakeDbException("23505"));
        Assert.True(AppBuilderService.IsDuplicate(dup));
        Assert.False(AppBuilderService.IsDuplicate(new DbUpdateException("save failed", new FakeDbException("23503"))));
        Assert.False(AppBuilderService.IsDuplicate(new InvalidOperationException()));
    }

    private sealed class FakeDbException(string state) : System.Data.Common.DbException("db")
    {
        public override string SqlState => state;
    }
}
