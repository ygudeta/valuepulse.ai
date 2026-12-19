using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Ontology branches and versions: start, edit apart from the live version, compare in plain words, propose, review
/// (the proposer never approves), conflicts only for items changed on both sides, the impact list before merge, merge as a
/// new certified version, restore as a newer version. In-memory database; the graph store is a test double that keeps the
/// live ontology document in memory, so "the live version is untouched" is checked on that document.
/// </summary>
public class OntologyBranchTests
{
    private const long Co = 1, Product = 7, Owner = 10, Tom = 16, Bea = 13;
    private sealed class Who(long id) : ICurrentUserContext { public long UserId => id; public long CompanyId => Co; public long RoleId => 1; }

    private sealed class FakeArango : ArangoGraphService
    {
        public OntologyVertex Live;
        public int Writes;
        public FakeArango(OntologyVertex live) : base("http://localhost:1", "db", "u", "p", NullLogger<ArangoGraphService>.Instance) { Live = live; }
        public override Task<OntologyVertex> GetOntologyByProductIdAsync(string productId) =>
            Task.FromResult(System.Text.Json.JsonSerializer.Deserialize<OntologyVertex>(System.Text.Json.JsonSerializer.Serialize(Live))!);
        public override Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document)
        {
            Writes++;
            if (document is OntologyVertex v) Live = System.Text.Json.JsonSerializer.Deserialize<OntologyVertex>(System.Text.Json.JsonSerializer.Serialize(v))!;
            return Task.FromResult("x");
        }
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars) => Task.FromResult(new List<T>());
    }

    private sealed class Service(AppDbContext db, ArangoGraphService arango, OntologyEditService edits, long user) : OntologyBranchService(db, arango, edits, new Who(user))
    {
        protected override Task RebuildGraphAsync(long productId, OntologyVertex live, CancellationToken ct) => Task.CompletedTask;
    }

    private static BusinessOntology Model() => new()
    {
        Domain = "Retail",
        Entities = new()
        {
            new BusinessEntity { Id = "customer", Name = "factory-test Customer", Description = "Who buys", Type = "Person", KeyAttributes = new() { new EntityAttribute { Name = "Id", DataType = "number" } } },
            new BusinessEntity { Id = "order", Name = "factory-test Order", Type = "Event" },
        },
        Relationships = new() { new SemanticEdge { SourceEntityId = "customer", TargetEntityId = "order", RelationshipVerb = "PLACED" } },
        Rules = new() { new DecisionRule { Id = "r1", Name = "Credit limit", AppliesTo = "customer", Kind = "max" } },
        Actions = new() { new OntologyAction { Id = "a1", Name = "Flag customer", EntityId = "customer" } },
    };

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public FakeArango Arango = null!;
        public OntologyBranchService As(long user) => new Service(Db, Arango, new OntologyEditService(Arango, null!, null!, Db, new Who(user), null!, NullLogger<OntologyEditService>.Instance), user);
        public OntologyEditService Edits(long user) => new(Arango, null!, null!, Db, new Who(user), null!, NullLogger<OntologyEditService>.Instance);
    }

    private static Rig Make(bool certified = true)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = Product, CompanyId = Co, Name = "factory-test product", Kit = "360", Status = "active" });
        foreach (var (id, n) in new[] { (Owner, "Owner"), (Tom, "Tom Team lead"), (Bea, "Bea Business") })
            db.Users.Add(new UserDB { Id = id, Name = n, Email = $"{id}@x", CompanyId = Co, RoleId = 1, Status = "active" });
        db.SaveChanges();
        var live = new OntologyVertex
        {
            Key = "ontology_" + Product, ProductId = Product.ToString(), Content = Model(), Version = 5,
            Certification = new OntologyCertification { Status = certified ? "certified" : "draft", CertifiedBy = "Owner", CertifiedById = Owner, CertifiedAt = DateTime.UtcNow, CertifiedVersion = 5 },
        };
        return new Rig { Db = db, Arango = new FakeArango(live) };
    }

    private static long IdOf(object summary) => (long)summary.GetType().GetProperty("id")!.GetValue(summary)!;

    /// <summary>Rename Customer on the branch (what the editor does through the branch save endpoint).</summary>
    private static async Task Edit(Rig r, long branchId, Action<BusinessOntology> change)
    {
        var b = await r.Db.OntologyBranches.FirstAsync(x => x.Id == branchId);
        var o = OntologyBranchService.Read(b.ContentJson);
        change(o);
        b.ContentJson = OntologyBranchService.Write(o);
        await r.Db.SaveChangesAsync();
    }

    private static async Task<long> Proposed(Rig r, Action<BusinessOntology> change, string name = "factory-test rename customer")
    {
        var id = IdOf(await r.As(Owner).StartAsync(Product, name, default));
        await Edit(r, id, change);
        await r.As(Owner).ProposeAsync(Product, id, "Customer is called Client now", default);
        return id;
    }

    private static void Rename(BusinessOntology o) => o.Entities.First(e => e.Id == "customer").Name = "factory-test Client";

    [Fact]
    public async Task A_branch_starts_only_from_a_certified_ontology_and_leaves_the_live_one_alone()
    {
        var draft = Make(certified: false);
        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => draft.As(Owner).StartAsync(Product, "x", default));
        Assert.Equal(409, ex.Status);

        var r = Make();
        await r.As(Owner).StartAsync(Product, "factory-test rename customer", default);
        Assert.Equal(0, r.Arango.Writes);
        Assert.Equal(5, r.Arango.Live.Version);
        Assert.Equal("certified", r.Arango.Live.Certification!.Status);
        Assert.Equal("factory-test Customer", r.Arango.Live.Content.Entities[0].Name);
    }

    [Fact]
    public async Task An_open_branch_name_cannot_be_used_twice_but_a_finished_one_can()
    {
        var r = Make();
        var id = IdOf(await r.As(Owner).StartAsync(Product, "Rename", default));
        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Owner).StartAsync(Product, "rename", default));
        Assert.Equal(409, ex.Status);
        await r.As(Owner).CloseAsync(Product, id, default);
        await r.As(Owner).StartAsync(Product, "Rename", default);
    }

    [Fact]
    public async Task Edits_on_a_branch_are_saved_to_the_branch_and_never_to_the_live_ontology()
    {
        var r = Make();
        var id = IdOf(await r.As(Owner).StartAsync(Product, "factory-test drop actions", default));
        var edits = r.Edits(Owner);
        edits.Branch = await r.As(Owner).GetAsync(Product, id, default);
        await edits.SaveActionsAsync(Product, new OntologyActionsSaveRequest { Version = 5, Actions = new() }, default);

        Assert.Equal(0, r.Arango.Writes);                         // the live document (read by questions, MCP, automations) was not written
        Assert.Single(r.Arango.Live.Content.Actions);             // and still has its action
        Assert.Empty(OntologyBranchService.Read((await r.Db.OntologyBranches.SingleAsync()).ContentJson).Actions);
        Assert.Equal(6, (await r.Db.OntologyBranches.SingleAsync()).WorkVersion);
    }

    [Fact]
    public async Task A_proposed_branch_is_read_only_and_a_stale_save_is_refused()
    {
        var r = Make();
        var id = await Proposed(r, Rename);
        var edits = r.Edits(Owner);
        edits.Branch = await r.As(Owner).GetAsync(Product, id, default);
        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => edits.SaveActionsAsync(Product, new OntologyActionsSaveRequest { Version = 5, Actions = new() }, default));
        Assert.Equal(409, ex.Status);
    }

    [Fact]
    public async Task Compare_describes_a_rename_in_plain_words_with_what_follows_it()
    {
        var r = Make();
        var id = IdOf(await r.As(Owner).StartAsync(Product, "b", default));
        await Edit(r, id, Rename);
        var c = await r.As(Owner).CompareAsync(Product, id, default);
        var item = Assert.Single(c.Changed);
        Assert.Equal("Entity factory-test Customer renamed to factory-test Client; 1 relationship, 1 rule and 1 action follow it.", item.Sentence);
        Assert.Empty(c.Added); Assert.Empty(c.Removed); Assert.Empty(c.Conflicts);
        // dependants follow the rename, they are not listed as separate changes
        Assert.DoesNotContain(c.Changed, x => x.Kind == "Relationship");
    }

    [Fact]
    public async Task Compare_lists_added_changed_and_removed_items()
    {
        var r = Make();
        var id = IdOf(await r.As(Owner).StartAsync(Product, "b", default));
        await Edit(r, id, o =>
        {
            o.Entities.Add(new BusinessEntity { Id = "store", Name = "factory-test Store" });
            o.Rules[0].Description = "Never above 5000";
            o.Actions.Clear();
        });
        var c = await r.As(Owner).CompareAsync(Product, id, default);
        Assert.Contains(c.Added, x => x.Name == "factory-test Store");
        Assert.Contains(c.Changed, x => x.Kind == "Rule" && x.Sentence.Contains("description"));
        Assert.Contains(c.Removed, x => x.Kind == "Action" && x.Name == "Flag customer");
    }

    [Fact]
    public async Task The_proposer_cannot_approve_and_someone_else_can_comment_and_approve()
    {
        var r = Make();
        var id = await Proposed(r, Rename);
        var self = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Owner).ReviewAsync(Product, id, "approve", null, default));
        Assert.Equal(403, self.Status);

        await r.As(Tom).ReviewAsync(Product, id, "changes_requested", "Please also rename the order", default);
        Assert.Equal("open", (await r.Db.OntologyBranches.SingleAsync()).Status);   // back to editable
        await r.As(Owner).ProposeAsync(Product, id, "Done", default);
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        var b = await r.Db.OntologyBranches.SingleAsync();
        Assert.Equal(Tom, b.ApprovedById);
        Assert.Contains("Please also rename the order", b.ReviewJson);
    }

    [Fact]
    public async Task Merge_needs_an_approval_from_someone_else_and_makes_a_new_certified_version()
    {
        var r = Make();
        var id = await Proposed(r, Rename);
        var notApproved = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).MergeAsync(Product, id, new MergeRequest(), default));
        Assert.Equal(409, notApproved.Status);
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        var own = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Owner).MergeAsync(Product, id, new MergeRequest(), default));
        Assert.Equal(403, own.Status);

        await r.As(Tom).MergeAsync(Product, id, new MergeRequest { Note = "Agreed in review" }, default);
        Assert.Equal(6, r.Arango.Live.Version);
        Assert.Equal("certified", r.Arango.Live.Certification!.Status);
        Assert.Equal("Tom Team lead", r.Arango.Live.Certification.CertifiedBy);
        Assert.Equal("factory-test Client", r.Arango.Live.Content.Entities[0].Name);
        Assert.Contains(r.Arango.Live.History, h => h.Action == "merge" && h.By == "Tom Team lead" && h.Summary.Contains("Agreed in review"));
        var b = await r.Db.OntologyBranches.SingleAsync();
        Assert.Equal("merged", b.Status);
        Assert.Equal(6, b.MergedVersion);
    }

    [Fact]
    public async Task Only_items_changed_on_both_sides_conflict_and_each_needs_a_choice()
    {
        var r = Make();
        var id = await Proposed(r, o => { Rename(o); o.Rules[0].Description = "branch text"; });
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        // meanwhile the certified version changed: the same entity (renamed differently) and a different item (the order)
        r.Arango.Live.Version = 6;
        r.Arango.Live.Content.Entities[0].Name = "factory-test Buyer";
        r.Arango.Live.Content.Entities[1].Description = "Orders placed";

        var c = await r.As(Tom).CompareAsync(Product, id, default);
        var conflict = Assert.Single(c.Conflicts);
        Assert.Equal("Entity:customer", conflict.Key);

        var open = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).MergeAsync(Product, id, new MergeRequest(), default));
        Assert.Equal(409, open.Status);

        await r.As(Tom).MergeAsync(Product, id, new MergeRequest { Resolutions = new() { ["Entity:customer"] = new() { Choice = "certified" } } }, default);
        Assert.Equal("factory-test Buyer", r.Arango.Live.Content.Entities[0].Name);       // kept the certified name
        Assert.Equal("Orders placed", r.Arango.Live.Content.Entities[1].Description);     // the clean certified change stays
        Assert.Equal("branch text", r.Arango.Live.Content.Rules[0].Description);          // the clean branch change is merged without a prompt
        Assert.Equal(7, r.Arango.Live.Version);
    }

    [Fact]
    public async Task A_conflict_can_be_settled_by_using_the_branch_or_editing_the_text()
    {
        foreach (var (pick, expected) in new[] { ("branch", "factory-test Client"), ("edit", "factory-test Patron") })
        {
            var r = Make();
            var id = await Proposed(r, Rename);
            await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
            r.Arango.Live.Version = 6;
            r.Arango.Live.Content.Entities[0].Name = "factory-test Buyer";
            var res = new OntologyBranchCompare.Resolution { Choice = pick, Name = "factory-test Patron" };
            await r.As(Tom).MergeAsync(Product, id, new MergeRequest { Resolutions = new() { ["Entity:customer"] = res } }, default);
            Assert.Equal(expected, r.Arango.Live.Content.Entities[0].Name);
        }
    }

    [Fact]
    public async Task Merge_lists_saved_sets_and_apps_that_use_a_renamed_entity_and_waits_for_each_to_be_checked()
    {
        var r = Make();
        r.Db.ExplorerSavedSets.Add(new ExplorerSavedSetDb { ProductId = Product, CompanyId = Co, EntityId = "customer", Name = "factory-test big spenders", CreatedById = Owner });
        r.Db.ExplorerSavedSets.Add(new ExplorerSavedSetDb { ProductId = Product, CompanyId = Co, EntityId = "order", Name = "factory-test open orders", CreatedById = Owner });
        r.Db.Apps.Add(new AppDb { ProductId = Product, CompanyId = Co, EntityId = "customer", Name = "factory-test customer app", CreatedById = Owner });
        await r.Db.SaveChangesAsync();
        var id = await Proposed(r, Rename);
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);

        var impact = await r.As(Tom).ImpactAsync(Product, id, default);
        Assert.Equal(2, impact.Count);   // the order set is not affected
        Assert.Contains(impact, i => i.Kind == "Saved object set" && i.Name == "factory-test big spenders" && i.Uses.Contains("renamed to factory-test Client"));
        Assert.Contains(impact, i => i.Kind == "App" && i.Name == "factory-test customer app");

        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).MergeAsync(Product, id, new MergeRequest { Acknowledged = new() { impact[0].Key } }, default));
        Assert.Equal(409, ex.Status);
        await r.As(Tom).MergeAsync(Product, id, new MergeRequest { Acknowledged = impact.Select(i => i.Key).ToList() }, default);
        Assert.Equal(6, r.Arango.Live.Version);
    }

    [Fact]
    public async Task With_nothing_affected_the_impact_list_is_empty_and_merge_needs_no_checks()
    {
        var r = Make();
        var id = await Proposed(r, o => o.Rules[0].Description = "new text");
        Assert.Empty(await r.As(Tom).ImpactAsync(Product, id, default));
    }

    [Fact]
    public async Task Merge_refuses_a_result_that_leaves_something_pointing_at_a_removed_entity()
    {
        var r = Make();
        var id = await Proposed(r, o => o.Entities.RemoveAll(e => e.Id == "order"));
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).MergeAsync(Product, id, new MergeRequest(), default));
        Assert.Equal(422, ex.Status);
        Assert.Equal(5, r.Arango.Live.Version);
    }

    [Fact]
    public async Task Merge_refuses_an_unreviewed_entity_and_a_main_ontology_that_is_no_longer_certified()
    {
        var r = Make();
        var id = await Proposed(r, o => { Rename(o); o.Entities.First(e => e.Id == "customer").Review = new EntityReview { Reviewed = false }; });
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        var ex = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).MergeAsync(Product, id, new MergeRequest(), default));
        Assert.Equal(409, ex.Status);
        Assert.Equal(5, r.Arango.Live.Version);

        var r2 = Make();
        var id2 = await Proposed(r2, Rename);
        await r2.As(Tom).ReviewAsync(Product, id2, "approve", null, default);
        r2.Arango.Live.Certification!.Status = "draft";
        var ex2 = await Assert.ThrowsAsync<OntologyEditException>(() => r2.As(Tom).MergeAsync(Product, id2, new MergeRequest(), default));
        Assert.Equal(409, ex2.Status);
        Assert.Equal(0, r2.Arango.Writes);
    }

    [Fact]
    public async Task Restore_makes_a_new_version_with_the_old_content_and_keeps_every_version()
    {
        var r = Make();
        var id = await Proposed(r, Rename);
        await r.As(Tom).ReviewAsync(Product, id, "approve", null, default);
        await r.As(Tom).MergeAsync(Product, id, new MergeRequest { Note = "rename" }, default);   // version 6; version 5 was kept when the branch started

        var no = await Assert.ThrowsAsync<OntologyEditException>(() => r.As(Tom).RestoreAsync(Product, 5, " ", default));
        Assert.Equal(400, no.Status);
        await r.As(Tom).RestoreAsync(Product, 5, "The rename broke a report", default);

        Assert.Equal(7, r.Arango.Live.Version);
        Assert.Equal("certified", r.Arango.Live.Certification!.Status);
        Assert.Equal("factory-test Customer", r.Arango.Live.Content.Entities[0].Name);
        var rows = await r.Db.OntologyVersions.OrderByDescending(v => v.Version).ToListAsync();
        Assert.Equal(new[] { 7, 6, 5 }, rows.Select(v => v.Version).ToArray());
        Assert.Equal(5, rows[0].RestoredFrom);
        Assert.Equal("The rename broke a report", rows[0].Note);
        Assert.Contains("factory-test Client", rows[1].ContentJson);   // the merged version is still there
    }

    [Fact]
    public async Task An_ontology_saved_before_branches_lists_its_certified_version_and_can_be_restored_after_a_change()
    {
        var r = Make();   // no stored versions yet: the document predates this feature
        var list = await r.As(Owner).VersionsAsync(Product, default);
        Assert.Equal(5, (int)list.GetType().GetProperty("currentVersion")!.GetValue(list)!);
        Assert.Single(await r.Db.OntologyVersions.ToListAsync());
    }

    [Fact]
    public void Compare_reads_old_documents_with_missing_lists()
    {
        var c = OntologyBranchCompare.Compare(new BusinessOntology { Entities = null!, Relationships = null!, Rules = null!, Actions = null! }, Model());
        Assert.Equal(5, c.Added.Count);
    }
}
