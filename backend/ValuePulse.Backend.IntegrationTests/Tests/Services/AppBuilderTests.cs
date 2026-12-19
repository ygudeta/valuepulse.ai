using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.AppBuilder;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ObjectExplorer;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// App builder (A32): draft and published copies are separate, an earlier version can be restored, sharing is limited to people who
/// can read the product, every block reads through the explorer as the viewer (a restricted viewer gets no hidden field), and an
/// action the viewer may not run is shown disabled and refused. In-memory database; the explorer, the graph store and the access
/// check are test doubles.
/// </summary>
public class AppBuilderTests
{
    internal const long Co = 1, Product = 295, Owner = 10, Ana = 15, Outsider = 99;
    private static readonly AppCaller Editor = new(true, true, true), Reader = new(true, false, false), ReaderWhoRuns = new(true, false, true);
    internal sealed class User(long id) : ICurrentUserContext { public long UserId => id; public long CompanyId => Co; public long RoleId => 1; }

    /// <summary>Everyone can read except the outsider; only the owner can run actions.</summary>
    internal sealed class FakeReadCheck : IExplorerReadCheck
    {
        public Task<bool> CanReadAsync(long productId, long userId, long roleId, CancellationToken ct) => Task.FromResult(userId != Outsider);
        public Task<bool> CanAsync(long productId, long userId, long roleId, string permission, CancellationToken ct) =>
            Task.FromResult(permission == "productQuery" ? userId == Owner : userId != Outsider);
    }

    /// <summary>Customers with "Name", "Status" and a hidden-from-others "Credit score".</summary>
    internal sealed class FakeExplorer : IObjectExplorerQueries
    {
        public bool ViewerIsOwner = true;
        public long? ViewedAs;
        private bool Owner_ => ViewerIsOwner && (ViewedAs == null || ViewedAs == Owner);
        public void ViewAs(long? userId) => ViewedAs = userId;
        public Task<List<ExploreType>> ExploreTypesAsync(string productId) => Task.FromResult(new List<ExploreType> { new("customer-id", "customer", "Customer", null) });
        public Task<string> EntityIdAsync(string productId, string entityKey) =>
            entityKey is "customer" or "customer-id" ? Task.FromResult("customer-id") : throw new ExploreException(404, "This object type isn't available.");
        public Task<ExploreMeta> ExploreMetaAsync(string productId, string entityKey)
        {
            var props = new List<ExploreProperty> { new("Name", "text"), new("Status", "text") };
            if (Owner_) props.Add(new("Credit score", "number"));
            return Task.FromResult(new ExploreMeta("customer-id", "Customer", props, new List<ExploreLinkInfo>(), "id"));
        }
        public Task<ExploreResult> ExploreAsync(string productId, string entityKey, ExploreQuery q)
        {
            var cols = new List<string> { "Name", "Status" };
            if (Owner_) cols.Add("Credit score");
            var rows = new List<ExploreRow> { new("C1", "Ada", cols.Select(c => (object?)(c == "Credit score" ? 710 : c == "Name" ? "Ada" : "open")).ToList()) };
            return Task.FromResult(new ExploreResult(1, 0, 25, cols, rows, 0, null));
        }
        public Task<ExploreFacet> FacetAsync(string productId, string entityKey, string property, ExploreQuery q) =>
            Owner_ || property != "Credit score" ? Task.FromResult(new ExploreFacet(property, "values", 1, 0, 0, new())) : throw new ExploreException(400, "That property isn't available.");
        public Task<ExploreObject> ObjectAsync(string productId, string entityKey, string id)
        {
            var props = new List<ExploreObjectProperty> { new("Name", "Ada"), new("Status", "open") };
            if (Owner_) props.Add(new("Credit score", 710));
            return Task.FromResult(new ExploreObject(id, "Ada", "customer-id", "Customer", props, new(), new(), new()));
        }
        public Task<(long Total, List<string> Keys)> SelectKeysAsync(string productId, string entityKey, ExploreQuery q, int max) => Task.FromResult((1L, new List<string> { "C1" }));
        public Task<List<string>> ActionKeysAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> ids) => Task.FromResult(ids.ToList());
        /// <summary>The action touches "status"; the second one touches the hidden column.</summary>
        public Task<bool> ActionVisibleAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> fieldColumns) =>
            Task.FromResult(Owner_ || !fieldColumns.Contains("credit_score"));
    }

    internal class FakeArango : ArangoGraphService
    {
        public OntologyVertex Ontology = new()
        {
            Content = new BusinessOntology
            {
                Actions = new()
                {
                    new OntologyAction { Id = "a1", Name = "Flag", EntityId = "customer-id", Enabled = true, Fields = new() { new OntologyActionField { Column = "status" } } },
                    new OntologyAction { Id = "a2", Name = "Raise limit", EntityId = "customer-id", Enabled = true, Fields = new() { new OntologyActionField { Column = "credit_score" } } },
                },
            },
        };
        public FakeArango() : base("http://localhost:1", "db", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task<OntologyVertex> GetOntologyByProductIdAsync(string productId) => Task.FromResult(Ontology);
        // no graph store: the run collection "exists" and holds no runs
        public override Task CreateCollectionAsync(string collectionName) => Task.CompletedTask;
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars) => Task.FromResult(new List<T>());
    }

    private static (AppBuilderService Svc, AppDbContext Db, FakeExplorer Explorer) Make(long user, AppDbContext? shared = null)
    {
        var db = shared ?? new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        if (shared == null)
        {
            db.Users.AddRange(new UserDB { Id = Owner, Name = "Owner", Email = "o@x", CompanyId = Co, RoleId = 1, Status = "active" },
                new UserDB { Id = Ana, Name = "Ana", Email = "a@x", CompanyId = Co, RoleId = 2, Status = "active" },
                new UserDB { Id = Outsider, Name = "Outsider", Email = "x@x", CompanyId = Co, RoleId = 3, Status = "active" });
            db.SaveChanges();
        }
        var scopes = new ServiceCollection().AddSingleton<IExplorerReadCheck, FakeReadCheck>().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var explorer = new FakeExplorer { ViewerIsOwner = user == Owner };
        var actions = (OntologyActionService)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(OntologyActionService));
        var arango = new FakeArango();
        var sets = new ObjectExplorerService(db, new User(user), explorer, actions, scopes, arango);
        return (new AppBuilderService(db, new User(user), explorer, sets, actions, arango, scopes), db, explorer);
    }

    private static AppSaveRequest Layout(string title = "Queue", params AppBlock[] extra)
    {
        var l = new AppLayout { Name = "factory-test app", Entity = "customer" };
        l.Blocks.Add(new AppBlock { Id = "t1", Type = "table", Title = title, Properties = new() { "Name", "Status", "Credit score" }, FilterProps = new() { "Name" } });
        l.Blocks.Add(new AppBlock { Id = "d1", Type = "detail", Title = "Detail" });
        l.Blocks.AddRange(extra);
        return new AppSaveRequest { Name = "factory-test app", Layout = l };
    }

    private static async Task<AppInfo> Published(AppBuilderService svc, string title = "Queue", params AppBlock[] extra)
    {
        var app = await svc.CreateAsync(Product, Layout(title, extra), default);
        return await svc.PublishAsync(Product, app.Id, default);
    }

    [Fact]
    public async Task Editing_the_draft_never_changes_the_published_copy_until_publish()
    {
        var (svc, _, _) = Make(Owner);
        var app = await Published(svc, "Queue");
        await svc.UpdateAsync(Product, app.Id, Layout("Queue v2"), default);
        var published = await svc.OpenAsync(Product, app.Id, false, null, Editor, default);
        Assert.Equal("Queue", published.Layout.Blocks[0].Title);
        var preview = await svc.OpenAsync(Product, app.Id, true, null, Editor, default);
        Assert.Equal("Queue v2", preview.Layout.Blocks[0].Title);
        Assert.True((await svc.ListAsync(Product, Editor, default)).Single().Unpublished);
        await svc.PublishAsync(Product, app.Id, default);
        Assert.Equal("Queue v2", (await svc.OpenAsync(Product, app.Id, false, null, Editor, default)).Layout.Blocks[0].Title);
    }

    [Fact]
    public async Task An_app_that_was_never_published_cannot_be_opened_by_a_viewer_but_can_be_previewed_by_a_builder()
    {
        var (svc, _, _) = Make(Owner);
        var app = await svc.CreateAsync(Product, Layout(), default);
        var ex = await Assert.ThrowsAsync<ExploreException>(() => svc.OpenAsync(Product, app.Id, false, null, Editor, default));
        Assert.Equal(404, ex.Status);
        Assert.Equal("Draft", (await svc.OpenAsync(Product, app.Id, true, null, Editor, default)).Status);
        var (anaSvc, _, _) = Make(Ana, (await Task.FromResult(GetDb(svc))));
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => anaSvc.OpenAsync(Product, app.Id, true, null, ReaderWhoRuns, default))).Status);
    }

    private static AppDbContext GetDb(AppBuilderService svc) =>
        (AppDbContext)typeof(AppBuilderService).GetField("_db", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(svc)!;

    [Fact]
    public async Task Restore_publishes_an_earlier_version_again_and_only_ten_are_kept()
    {
        var (svc, _, _) = Make(Owner);
        var app = await Published(svc, "One");
        await svc.UpdateAsync(Product, app.Id, Layout("Two"), default);
        await svc.PublishAsync(Product, app.Id, default);
        Assert.Equal("Two", (await svc.OpenAsync(Product, app.Id, false, null, Editor, default)).Layout.Blocks[0].Title);
        await svc.RestoreAsync(Product, app.Id, 1, default);
        Assert.Equal("One", (await svc.OpenAsync(Product, app.Id, false, null, Editor, default)).Layout.Blocks[0].Title);
        Assert.Equal(3, (await svc.VersionsAsync(Product, app.Id, default)).Count);
        for (var i = 0; i < 12; i++) await svc.PublishAsync(Product, app.Id, default);
        var versions = await svc.VersionsAsync(Product, app.Id, default);
        Assert.Equal(AppBuilderService.MaxVersions, versions.Count);
        Assert.True(versions[0].Current);
        await Assert.ThrowsAsync<ExploreException>(() => svc.RestoreAsync(Product, app.Id, 1, default));
    }

    [Fact]
    public async Task Sharing_is_limited_to_people_who_can_read_the_product_and_only_they_can_open_it()
    {
        var (svc, db, _) = Make(Owner);
        var app = await Published(svc);
        var refused = await Assert.ThrowsAsync<ExploreException>(() => svc.ShareAsync(Product, app.Id, new AppShareRequest { UserIds = { Outsider } }, AppCaller.Builder, default));
        Assert.Equal(400, refused.Status);
        Assert.Empty(await db.AppShares.ToListAsync());
        Assert.DoesNotContain(await svc.CandidatesAsync(Product, app.Id, AppCaller.Builder, default), p => p.UserId == Outsider);
        // Ana isn't shared yet: same answer as "no such app"
        var (ana, _, _) = Make(Ana, db);
        Assert.Equal(404, (await Assert.ThrowsAsync<ExploreException>(() => ana.OpenAsync(Product, app.Id, false, null, Reader, default))).Status);
        await svc.ShareAsync(Product, app.Id, new AppShareRequest { UserIds = { Ana } }, AppCaller.Builder, default);
        Assert.Equal(app.Id, (await ana.OpenAsync(Product, app.Id, false, null, Reader, default)).Id);
        Assert.Single(await ana.ListAsync(Product, Reader, default));
    }

    [Fact]
    public async Task A_restricted_viewer_gets_no_hidden_field_in_the_layout_or_in_any_block()
    {
        var (svc, db, _) = Make(Owner);
        var app = await Published(svc, "Queue",
            new AppBlock { Id = "c1", Type = "chart", Title = "By score", Property = "Credit score" },
            new AppBlock { Id = "k1", Type = "tiles", Title = "Tiles", Tiles = new() { new AppTile { Label = "High", Filter = new ExploreFilter { Property = "Credit score", Op = "gt", Value = "700" } }, new AppTile { Label = "All" } } });
        await svc.ShareAsync(Product, app.Id, new AppShareRequest { UserIds = { Ana } }, AppCaller.Builder, default);
        var (ana, _, _) = Make(Ana, db);
        var view = await ana.OpenAsync(Product, app.Id, false, null, Reader, default);
        Assert.DoesNotContain(view.Properties, p => p.Name == "Credit score");
        Assert.DoesNotContain("Credit score", view.Layout.Blocks.SelectMany(b => b.Properties));
        Assert.DoesNotContain(view.Layout.Blocks, b => b.Type == "chart");
        Assert.Single(view.Layout.Blocks.Single(b => b.Type == "tiles").Tiles);
        Assert.All(view.Notices, n => Assert.DoesNotContain("Credit", n));
        var table = await ana.BlockAsync(Product, app.Id, "t1", new AppBlockRequest(), Reader, default);
        Assert.DoesNotContain("Credit score", table.Table!.Columns);
        Assert.All(table.Table.Rows, r => Assert.Equal(table.Table.Columns.Count, r.Values.Count));
        var detail = await ana.BlockAsync(Product, app.Id, "d1", new AppBlockRequest { Key = "C1" }, Reader, default);
        Assert.DoesNotContain(detail.Detail!.Properties, p => p.Name == "Credit score");
        // the owner sees it
        var owner = await svc.BlockAsync(Product, app.Id, "t1", new AppBlockRequest(), Editor, default);
        Assert.Contains("Credit score", owner.Table!.Columns);
        // a chart on a hidden field is refused for the restricted viewer
        await Assert.ThrowsAsync<ExploreException>(() => ana.BlockAsync(Product, app.Id, "c1", new AppBlockRequest(), Reader, default));
    }

    [Fact]
    public async Task A_layout_cannot_name_a_field_or_an_action_the_builder_cannot_see_and_nothing_new_can_be_made()
    {
        var (owner, db, _) = Make(Owner);
        var (ana, _, _) = Make(Ana, db);
        var hidden = await Assert.ThrowsAsync<ExploreException>(() => ana.CreateAsync(Product, Layout(), default));
        Assert.Equal(400, hidden.Status);
        Assert.Contains("Credit score", hidden.Message); // the person typed it; the message only repeats their own input
        var noAction = Layout("Q", new AppBlock { Id = "x", Type = "action", Title = "Raise", ActionId = "a2", Label = "Raise" });
        noAction.Layout.Blocks[0].Properties.Remove("Credit score");
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => ana.CreateAsync(Product, noAction, default))).Status);
        var invented = Layout("Q", new AppBlock { Id = "y", Type = "action", Title = "New", ActionId = "does-not-exist" });
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => owner.CreateAsync(Product, invented, default))).Status);
        var badType = Layout("Q", new AppBlock { Id = "z", Type = "script" });
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => owner.CreateAsync(Product, badType, default))).Status);
        Assert.Empty(await db.Apps.ToListAsync());
    }

    [Fact]
    public async Task An_action_button_is_disabled_with_a_reason_for_someone_who_cannot_run_it_and_a_preview_never_runs()
    {
        var (svc, db, _) = Make(Owner);
        var app = await Published(svc, "Queue", new AppBlock { Id = "a1", Type = "action", Title = "Flag", ActionId = "a1", Label = "Flag" });
        await svc.ShareAsync(Product, app.Id, new AppShareRequest { UserIds = { Ana } }, AppCaller.Builder, default);
        var asOwner = await svc.OpenAsync(Product, app.Id, false, null, Editor, default);
        Assert.True(asOwner.Actions.Single().Enabled);
        var (ana, _, _) = Make(Ana, db);
        var asAna = await ana.OpenAsync(Product, app.Id, false, null, Reader, default);
        Assert.False(asAna.Actions.Single().Enabled);
        Assert.False(string.IsNullOrEmpty(asAna.Actions.Single().Reason));
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, app.Id, "a1", new AppActionRunRequest { Preview = true, Keys = { "C1" } }, Editor, default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, app.Id, "a1", new AppActionRunRequest(), Editor, default))).Status);
        // an action on a field Ana can't see is refused with 403 (and its button is disabled), however she asks
        var hiddenAction = await Published(svc, "Second", new AppBlock { Id = "a2", Type = "action", Title = "Raise", ActionId = "a2", Label = "Raise" });
        await svc.ShareAsync(Product, hiddenAction.Id, new AppShareRequest { UserIds = { Ana } }, AppCaller.Builder, default);
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => ana.RunAsync(Product, hiddenAction.Id, "a2", new AppActionRunRequest { Keys = { "C1" } }, ReaderWhoRuns, default))).Status);
        var anaView = await ana.OpenAsync(Product, hiddenAction.Id, false, null, ReaderWhoRuns, default);
        Assert.False(anaView.Actions.Single().Enabled);
        Assert.Equal("Action", anaView.Layout.Blocks.Single(b => b.Type == "action").Title); // the hidden action isn't named to her
        // a button that isn't in the published app is not a way to run something else
        Assert.Equal(404, (await Assert.ThrowsAsync<ExploreException>(() => svc.RunAsync(Product, app.Id, "t1", new AppActionRunRequest { Keys = { "C1" } }, Editor, default))).Status);
    }

    [Fact]
    public async Task View_as_shows_no_more_than_the_other_person_and_only_for_builders_and_product_readers()
    {
        var (svc, db, explorer) = Make(Owner);
        var app = await Published(svc, "Queue", new AppBlock { Id = "a1", Type = "action", Title = "Flag", ActionId = "a1", Label = "Flag" });
        var view = await svc.OpenAsync(Product, app.Id, true, Ana, Editor, default);
        Assert.Equal(Ana, view.ViewAs!.UserId);
        Assert.Equal(Ana, explorer.ViewedAs);
        Assert.DoesNotContain(view.Properties, p => p.Name == "Credit score");
        Assert.False(view.Actions.Single().Enabled); // Ana can't run actions
        var table = await svc.BlockAsync(Product, app.Id, "t1", new AppBlockRequest { Preview = true, ViewAs = Ana }, Editor, default);
        Assert.DoesNotContain("Credit score", table.Table!.Columns);
        Assert.Equal(400, (await Assert.ThrowsAsync<ExploreException>(() => svc.OpenAsync(Product, app.Id, true, Outsider, Editor, default))).Status);
        await svc.ShareAsync(Product, app.Id, new AppShareRequest { UserIds = { Ana } }, AppCaller.Builder, default);
        var (ana, _, _) = Make(Ana, db);
        Assert.Equal(403, (await Assert.ThrowsAsync<ExploreException>(() => ana.OpenAsync(Product, app.Id, false, Owner, Reader, default))).Status);
        // without View as, the explorer is back to the caller
        await svc.OpenAsync(Product, app.Id, true, null, Editor, default);
        Assert.Null(explorer.ViewedAs);
    }

    [Fact]
    public async Task Describe_proposes_only_known_blocks_and_visible_fields_and_saves_nothing()
    {
        var (owner, db, _) = Make(Owner);
        var draft = await owner.DescribeAsync(Product, new AppDescribeRequest { Text = "A customer queue with a chart by status and a Flag button" }, default);
        Assert.All(draft.Layout.Blocks, b => Assert.Contains(b.Type, AppBuilderService.BlockTypes));
        Assert.Contains(draft.Layout.Blocks, b => b.Type == "action" && b.ActionId == "a1");
        Assert.Empty(await db.Apps.ToListAsync());
        // a person who can't see "Credit score" is never offered it, even when they ask for it by name or for the action on it
        var (ana, _, _) = Make(Ana, db);
        var anaDraft = await ana.DescribeAsync(Product, new AppDescribeRequest { Text = "Show Credit score and a Raise limit button" }, default);
        Assert.DoesNotContain("Credit score", anaDraft.Layout.Blocks.SelectMany(b => b.Properties));
        Assert.DoesNotContain(anaDraft.Layout.Blocks, b => b.ActionId == "a2");
        await Assert.ThrowsAsync<ExploreException>(() => owner.DescribeAsync(Product, new AppDescribeRequest { Text = " " }, default));
    }

    [Fact]
    public async Task A_suggested_layout_covers_table_detail_tiles_chart_and_the_existing_actions()
    {
        var (owner, _, _) = Make(Owner);
        var layout = await owner.SuggestAsync(Product, "customer", default);
        var types = layout.Blocks.Select(b => b.Type).ToList();
        Assert.Contains("table", types); Assert.Contains("detail", types); Assert.Contains("tiles", types); Assert.Contains("chart", types);
        Assert.Equal(2, layout.Blocks.Count(b => b.Type == "action"));
        // saving the suggestion as is must pass the same checks as anything else
        await owner.CreateAsync(Product, new AppSaveRequest { Name = "factory-test suggested", Layout = layout }, default);
    }
}
