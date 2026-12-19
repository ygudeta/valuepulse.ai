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
    private const long Zed = 77, OtherCo = 2; // a person in another company

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new UserDB { Id = T.Owner, Name = "Owner", Email = "o@x", CompanyId = T.Co, RoleId = 1, Status = "active" },
            new UserDB { Id = T.Ana, Name = "Ana", Email = "a@x", CompanyId = T.Co, RoleId = 2, Status = "active" },
            new UserDB { Id = Bea, Name = "Bea", Email = "b@x", CompanyId = T.Co, RoleId = 2, Status = "active" },
            new UserDB { Id = T.Outsider, Name = "Otto", Email = "ot@x", CompanyId = T.Co, RoleId = 3, Status = "active" }, // same company, can't read the product
            new UserDB { Id = Zed, Name = "Zed", Email = "z@x", CompanyId = OtherCo, RoleId = 2, Status = "active" });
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

    // ------------------------------------------------------------------ share management (list shares, share, unshare, candidates)

    [Fact]
    public async Task Share_endpoints_answer_not_found_for_an_app_of_another_product_or_another_company()
    {
        var db = NewDb();
        await PublishedAppSharedWithAna(db);
        var otherProduct = new AppDb { CompanyId = T.Co, ProductId = T.Product + 1, EntityId = "customer", Name = "other product", CreatedById = T.Owner };
        var otherCompany = new AppDb { CompanyId = OtherCo, ProductId = T.Product, EntityId = "customer", Name = "other company", CreatedById = Zed };
        db.Apps.AddRange(otherProduct, otherCompany);
        await db.SaveChangesAsync();
        db.AppShares.Add(new AppShareDb { AppId = otherProduct.Id, UserId = T.Ana, SharedById = T.Owner });
        db.AppShares.Add(new AppShareDb { AppId = otherCompany.Id, UserId = Zed, SharedById = Zed });
        await db.SaveChangesAsync();
        var sharesBefore = await db.AppShares.CountAsync();

        // an editor of this product, asking through this product for an app that isn't on it
        var (editor, _) = As(T.Owner, db, Read, Edit, Query);
        foreach (var appId in new[] { otherProduct.Id, otherCompany.Id })
        {
            Assert.Equal(404, Status(await editor.Shares(T.Product, appId, default)));
            Assert.Equal(404, Status(await editor.Candidates(T.Product, appId, default)));
            Assert.Equal(404, Status(await editor.Share(T.Product, appId, new AppShareRequest { UserIds = { Bea } }, default)));
            Assert.Equal(404, Status(await editor.Unshare(T.Product, appId, T.Ana, default)));
            Assert.Equal(404, Status(await editor.Unshare(T.Product, appId, Zed, default)));
        }
        Assert.Equal(sharesBefore, await db.AppShares.CountAsync());
        Assert.False(await db.AppShares.AnyAsync(s => s.UserId == Bea));
    }

    [Fact]
    public async Task Someone_without_builder_rights_cannot_see_or_change_who_an_app_is_shared_with()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        // Ana: the app is shared with her and she can read and run, but she doesn't build on the product
        var (ana, _) = As(T.Ana, db, Read, Query);
        Assert.Equal(403, Status(await ana.Shares(T.Product, appId, default)));
        Assert.Equal(403, Status(await ana.Candidates(T.Product, appId, default)));
        Assert.Equal(403, Status(await ana.Share(T.Product, appId, new AppShareRequest { UserIds = { Bea } }, default)));
        Assert.Equal(403, Status(await ana.Unshare(T.Product, appId, T.Ana, default)));
        // nobody at all on the product
        var (otto, _) = As(T.Outsider, db);
        Assert.Equal(403, Status(await otto.Shares(T.Product, appId, default)));
        Assert.Equal(403, Status(await otto.Share(T.Product, appId, new AppShareRequest { UserIds = { T.Outsider } }, default)));
        Assert.Equal(new[] { T.Ana }, await db.AppShares.Where(s => s.AppId == appId).Select(s => s.UserId).ToListAsync());

        // the service refuses the same without the controller's check (edit without read, or read without edit)
        var svc = new AppBuilderService(db, new T.User(T.Owner), new T.FakeExplorer(), null!, null!, new T.FakeArango(), null!);
        foreach (var who in new[] { new AppCaller(false, true, true), new AppCaller(true, false, true) })
        {
            Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.SharesAsync(T.Product, appId, who, default))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.CandidatesAsync(T.Product, appId, who, default))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.ShareAsync(T.Product, appId, new AppShareRequest { UserIds = { Bea } }, who, default))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => svc.UnshareAsync(T.Product, appId, T.Ana, who, default))).Status);
        }
    }

    [Fact]
    public async Task Sharing_is_refused_for_anyone_who_cannot_read_the_product_or_is_in_another_company()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        var (owner, _) = As(T.Owner, db, Read, Edit, Query);
        Assert.Equal(400, Status(await owner.Share(T.Product, appId, new AppShareRequest { UserIds = { T.Outsider } }, default)));
        Assert.Equal(400, Status(await owner.Share(T.Product, appId, new AppShareRequest { UserIds = { Zed } }, default)));
        // one non-reader in a list shares with nobody
        Assert.Equal(400, Status(await owner.Share(T.Product, appId, new AppShareRequest { UserIds = { Bea, T.Outsider } }, default)));
        Assert.Equal(new[] { T.Ana }, await db.AppShares.Where(s => s.AppId == appId).Select(s => s.UserId).ToListAsync());
    }

    [Fact]
    public async Task Candidates_are_only_product_readers_in_the_same_company_not_yet_on_the_list()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        var (owner, _) = As(T.Owner, db, Read, Edit, Query);
        var people = Body<List<AppPerson>>(await owner.Candidates(T.Product, appId, default)).Select(p => p.UserId).ToList();
        Assert.Equal(new[] { Bea }, people); // not Otto (no product read), Zed (other company), Ana (already shared) or the caller
    }

    [Fact]
    public async Task Another_editor_of_the_product_can_manage_who_an_app_is_shared_with()
    {
        var db = NewDb();
        var appId = await PublishedAppSharedWithAna(db);
        // Bea didn't make the app but can edit the product: every builder of the product manages its apps
        var (bea, _) = As(Bea, db, Read, Edit);
        Assert.Equal(new[] { T.Ana }, Body<List<AppPerson>>(await bea.Shares(T.Product, appId, default)).Select(p => p.UserId));
        Assert.Equal(204, Status(await bea.Unshare(T.Product, appId, T.Ana, default)));
        Assert.Empty(Body<List<AppPerson>>(await bea.Shares(T.Product, appId, default)));
        Assert.Contains(Body<List<AppPerson>>(await bea.Candidates(T.Product, appId, default)), p => p.UserId == T.Ana);
        var after = await bea.Share(T.Product, appId, new AppShareRequest { UserIds = { T.Ana } }, default);
        Assert.Equal(200, Status(after));
        Assert.Equal(new[] { T.Ana }, Body<List<AppPerson>>(after).Select(p => p.UserId));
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
