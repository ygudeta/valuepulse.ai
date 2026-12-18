using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ObjectExplorer;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Object explorer saved sets and bulk action runs: a set stores filters or keys (never values), sharing is only with people who
/// can read the product, a set reopened by someone who can't see a field drops that condition without naming it, and an
/// action runs on at most 1,000 objects as one ordinary request per object. In-memory database; the explorer reads, the
/// graph store and the access check are test doubles.
/// </summary>
public class ObjectExplorerSetsTests
{
    private const long Co = 1, Product = 295, Owner = 10, Ana = 15, Outsider = 99;
    private sealed class User(long id) : ICurrentUserContext { public long UserId => id; public long CompanyId => Co; public long RoleId => 1; }

    /// <summary>Everyone can read the product except the outsider.</summary>
    private sealed class FakeReadCheck : IExplorerReadCheck
    {
        public Task<bool> CanReadAsync(long productId, long userId, long roleId, CancellationToken ct) => Task.FromResult(userId != Outsider);
    }

    /// <summary>The explorer reads: 1,500 customers, one hidden property "Credit score" that only the owner can use.</summary>
    private sealed class FakeExplorer : IObjectExplorerQueries
    {
        public bool ViewerIsOwner = true;
        public long Matching = 3;
        public ExploreQuery? LastKeysQuery;
        public Task<List<ExploreType>> ExploreTypesAsync(string productId) => Task.FromResult(new List<ExploreType> { new("customer-id", "customer", "Customer", null) });
        public Task<string> EntityIdAsync(string productId, string entityKey) =>
            entityKey is "customer" or "customer-id" ? Task.FromResult("customer-id") : throw new ExploreException(404, "This object type isn't available.");
        public Task<ExploreMeta> ExploreMetaAsync(string productId, string entityKey)
        {
            var props = new List<ExploreProperty> { new("Name", "text") };
            if (ViewerIsOwner) props.Add(new("Credit score", "number"));
            return Task.FromResult(new ExploreMeta("customer-id", "Customer", props, new List<ExploreLinkInfo>(), "id"));
        }
        public Task<ExploreResult> ExploreAsync(string productId, string entityKey, ExploreQuery q) => throw new NotSupportedException();
        public Task<ExploreFacet> FacetAsync(string productId, string entityKey, string property, ExploreQuery q) => throw new NotSupportedException();
        public Task<ExploreObject> ObjectAsync(string productId, string entityKey, string id) => throw new NotSupportedException();
        public Task<(long Total, List<string> Keys)> SelectKeysAsync(string productId, string entityKey, ExploreQuery q, int max)
        {
            LastKeysQuery = q;
            if (!ViewerIsOwner && q.Filters.Any(f => f.Property == "Credit score")) throw new ExploreException(400, "That property isn't available.");
            return Task.FromResult((Matching, Enumerable.Range(1, (int)Math.Min(Matching, max)).Select(i => $"C{i}").ToList()));
        }
        public Task<List<string>> ActionKeysAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> ids) => Task.FromResult(ids.ToList());
    }

    private sealed class FakeArango : ArangoGraphService
    {
        public OntologyVertex Ontology = new() { Content = new BusinessOntology { Actions = new() { new OntologyAction { Id = "a1", Name = "Flag", EntityId = "customer-id", RequiresApproval = true, Fields = new() { new OntologyActionField { Column = "status", Required = true } } } } } };
        public FakeArango() : base("http://localhost:1", "db", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task<OntologyVertex> GetOntologyByProductIdAsync(string productId) => Task.FromResult(Ontology);
    }

    /// <summary>Records each per-object request the action service receives.</summary>
    private sealed class Requests { public List<string> Keys = new(); }

    private static (ObjectExplorerService Svc, AppDbContext Db, FakeExplorer Explorer, Requests Reqs) Make(long user)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new UserDB { Id = Owner, Name = "Owner", Email = "o@x", CompanyId = Co, RoleId = 1, Status = "active" },
            new UserDB { Id = Ana, Name = "Ana", Email = "a@x", CompanyId = Co, RoleId = 2, Status = "active" },
            new UserDB { Id = Outsider, Name = "Outsider", Email = "x@x", CompanyId = Co, RoleId = 3, Status = "active" });
        db.SaveChanges();
        var services = new ServiceCollection().AddSingleton<IExplorerReadCheck, FakeReadCheck>().BuildServiceProvider();
        var explorer = new FakeExplorer();
        var reqs = new Requests();
        var actions = (OntologyActionService)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(OntologyActionService));
        var svc = new ObjectExplorerService(db, new User(user), explorer, actions, services.GetRequiredService<IServiceScopeFactory>(), new FakeArango());
        return (svc, db, explorer, reqs);
    }

    private static SavedSetRequest Req(string name, string mode = "live", params ExploreFilter[] filters) =>
        new() { Name = name, Entity = "customer", Mode = mode, Query = new ExploreQuery { Filters = filters.ToList() } };

    [Fact]
    public async Task A_live_set_stores_the_filters_and_no_row_values()
    {
        var (svc, db, _, _) = Make(Owner);
        await svc.SaveSetAsync(Product, Req("factory-test late", "live", new ExploreFilter { Property = "Name", Op = "contains", Value = "a" }), default);
        var row = await db.ExplorerSavedSets.SingleAsync();
        Assert.Equal("live", row.Mode);
        Assert.Null(row.KeysJson);
        Assert.Contains("contains", row.QueryJson);
    }

    [Fact]
    public async Task A_snapshot_keeps_the_object_keys_and_a_live_set_does_not()
    {
        var (svc, db, _, _) = Make(Owner);
        var info = await svc.SaveSetAsync(Product, Req("factory-test snap", "snapshot"), default);
        Assert.Equal(3, info.Objects);
        Assert.Equal("[\"C1\",\"C2\",\"C3\"]", (await db.ExplorerSavedSets.SingleAsync()).KeysJson);
    }

    [Fact]
    public async Task A_snapshot_larger_than_the_cap_is_refused_with_advice()
    {
        var (svc, _, explorer, _) = Make(Owner);
        explorer.Matching = ObjectExplorerService.SnapshotMax + 1;
        var ex = await Assert.ThrowsAsync<ExploreException>(() => svc.SaveSetAsync(Product, Req("big", "snapshot"), default));
        Assert.Equal(400, ex.Status);
        Assert.Contains("live filter", ex.Message);
    }

    [Fact]
    public async Task A_set_without_a_name_or_with_a_condition_the_saver_cannot_use_is_refused_and_not_stored()
    {
        var (svc, db, explorer, _) = Make(Owner);
        explorer.ViewerIsOwner = false;
        await Assert.ThrowsAsync<ExploreException>(() => svc.SaveSetAsync(Product, Req("  "), default));
        await Assert.ThrowsAsync<ExploreException>(() => svc.SaveSetAsync(Product, Req("hidden", "live", new ExploreFilter { Property = "Credit score", Op = "gt", Value = "700" }), default));
        Assert.Empty(db.ExplorerSavedSets);
    }

    [Fact]
    public async Task Sharing_with_someone_who_can_read_shows_the_set_to_them_and_with_someone_who_cannot_is_refused()
    {
        var (svc, db, _, _) = Make(Owner);
        var set = await svc.SaveSetAsync(Product, Req("factory-test shared"), default);
        var shared = await svc.ShareSetAsync(Product, set.Id, new SavedSetShareRequest { UserIds = { Ana } }, default);
        Assert.Contains(shared, s => s.UserId == Ana);
        var refused = await Assert.ThrowsAsync<ExploreException>(() => svc.ShareSetAsync(Product, set.Id, new SavedSetShareRequest { UserIds = { Outsider } }, default));
        Assert.Contains("can't read this product", refused.Message);
        Assert.DoesNotContain(db.ExplorerSavedSetShares, s => s.UserId == Outsider);

        // Ana sees it in her list, and may open it but not share, delete or change it
        var anaSvc = new ObjectExplorerService(db, new User(Ana), new FakeExplorer(), null!, null!, new FakeArango());
        Assert.Contains(await anaSvc.ListSetsAsync(Product, default), s => s.Id == set.Id && !s.Mine);
        await anaSvc.OpenSetAsync(Product, set.Id, default);
        await Assert.ThrowsAsync<ExploreException>(() => anaSvc.DeleteSetAsync(Product, set.Id, default));
        await Assert.ThrowsAsync<ExploreException>(() => anaSvc.ShareSetAsync(Product, set.Id, new SavedSetShareRequest { UserIds = { Owner } }, default));
    }

    [Fact]
    public async Task A_set_nobody_shared_is_not_found_for_others()
    {
        var (svc, db, _, _) = Make(Owner);
        var set = await svc.SaveSetAsync(Product, Req("private"), default);
        var other = new ObjectExplorerService(db, new User(Ana), new FakeExplorer(), null!, null!, new FakeArango());
        Assert.Empty(await other.ListSetsAsync(Product, default));
        var ex = await Assert.ThrowsAsync<ExploreException>(() => other.OpenSetAsync(Product, set.Id, default));
        Assert.Equal(404, ex.Status);
    }

    [Fact]
    public async Task A_set_reopened_by_someone_who_cannot_see_a_field_drops_that_filter_and_never_names_it()
    {
        var (svc, db, _, _) = Make(Owner);
        var set = await svc.SaveSetAsync(Product, Req("mixed", "live",
            new ExploreFilter { Property = "Name", Op = "contains", Value = "a" }, new ExploreFilter { Property = "Credit score", Op = "gt", Value = "700" }), default);
        await svc.ShareSetAsync(Product, set.Id, new SavedSetShareRequest { UserIds = { Ana } }, default);
        var restricted = new FakeExplorer { ViewerIsOwner = false };
        var open = await new ObjectExplorerService(db, new User(Ana), restricted, null!, null!, new FakeArango()).OpenSetAsync(Product, set.Id, default);
        Assert.Equal(1, open.Dropped);
        Assert.Single(open.Query.Filters);
        Assert.Equal("Name", open.Query.Filters[0].Property);
        Assert.DoesNotContain("Credit", open.Notice);
        Assert.DoesNotContain("700", System.Text.Json.JsonSerializer.Serialize(open));
    }

    [Fact]
    public async Task Running_on_more_than_the_cap_is_refused_before_any_request_is_made()
    {
        var (svc, _, explorer, _) = Make(Owner);
        explorer.Matching = ObjectExplorerService.BulkRunMax + 1;
        var ex = await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, "customer", new BulkRunRequest { ActionId = "a1", AllMatching = true, Query = new ExploreQuery() }, default));
        Assert.Equal(400, ex.Status);
        Assert.Contains("narrow", ex.Message);
        var many = Enumerable.Range(0, ObjectExplorerService.BulkRunMax + 1).Select(i => $"C{i}").ToList();
        var ex2 = await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, "customer", new BulkRunRequest { ActionId = "a1", Keys = many }, default));
        Assert.Contains("narrow", ex2.Message);
    }

    [Fact]
    public async Task An_action_of_another_object_type_or_an_unknown_action_is_not_available()
    {
        var (svc, _, _, _) = Make(Owner);
        var ex = await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, "customer", new BulkRunRequest { ActionId = "nope", Keys = new() { "C1" } }, default));
        Assert.Equal(404, ex.Status);
        var ex2 = await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, "order", new BulkRunRequest { ActionId = "a1", Keys = new() { "C1" } }, default));
        Assert.Equal(404, ex2.Status);
    }
}
