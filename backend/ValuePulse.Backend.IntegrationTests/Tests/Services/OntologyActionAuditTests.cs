using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// OntologyActionService writes one product audit event per action step (request, approve, reject, undo, failed), whatever the
/// transport, never collapses them, never writes one for a refused request, and never lets a failing audit change the action.
/// In-memory database; the graph store, the data source and the audit sink are test doubles.
/// </summary>
public class OntologyActionAuditTests
{
    private const long Co = 1, Product = 295, Owner = 10, Requester = 20;

    // ---- doubles -----------------------------------------------------------------------------------------------

    private sealed class FakeArango : ArangoGraphService
    {
        public OntologyVertex? Ontology;
        public readonly Dictionary<string, OntologyActionRunDoc> Runs = new();
        public FakeArango() : base("http://localhost:1", "db", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task CreateCollectionAsync(string collectionName) => Task.CompletedTask;
        public override Task<OntologyVertex> GetOntologyByProductIdAsync(string productId) => Task.FromResult(Ontology!);
        public override Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document)
        {
            if (document is OntologyActionRunDoc r) Runs[key] = r;
            return Task.FromResult(key);
        }
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            var key = bindVars.TryGetValue("k", out var k) ? k as string : null;
            var hits = Runs.Values.Where(r => key == null || r.Key == key || r.KeyValue == key).Cast<T>().ToList();
            return Task.FromResult(hits);
        }
    }

    /// <summary>The data source: one row, changed by ApplyActionAsync, or failing when asked to.</summary>
    public class FakeSource : DispatchProxy
    {
        public Dictionary<string, object> Row = new(StringComparer.OrdinalIgnoreCase) { ["status"] = "Active" };
        public bool FailWrites;

        protected override object? Invoke(MethodInfo? m, object?[]? a)
        {
            object? value = m!.Name switch
            {
                "ActionTargetAsync" => new OntologyGraphExplorerService.ActionTarget(new ConnectionDB { Id = 1 }, "postgres", "t1", "aircraft", new List<ColumnVertex>(), "tail_no"),
                "ReadActionRowAsync" => new Dictionary<string, object>(Row, StringComparer.OrdinalIgnoreCase),
                "ApplyActionAsync" => Apply((IReadOnlyDictionary<string, string>)a![2]!),
                _ => throw new NotSupportedException(m.Name),
            };
            var t = m.ReturnType.GetGenericArguments()[0];
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(t).Invoke(null, new[] { value });
        }

        private (string, string) Apply(IReadOnlyDictionary<string, string> values)
        {
            if (FailWrites) throw new InvalidOperationException("source refused the write");
            foreach (var kv in values) Row[kv.Key] = kv.Value;
            return ("UPDATE aircraft SET ...", "direct");
        }
    }

    private sealed class RecordingLog : AccessEventLog
    {
        public readonly List<(long Company, string Kind, string Resource, long? User, string Action, bool Allowed, string? Detail, bool Collapse)> Events = new();
        public bool Throw;
        public RecordingLog(AppDbContext db) : base(db, new Microsoft.AspNetCore.Http.HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            if (Throw) throw new InvalidOperationException("audit store is down");
            Events.Add((companyId, kind, resourceId, userId, action, allowed, detail, collapse));
            return Task.CompletedTask;
        }
    }

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; set; } = Requester;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public FakeArango Arango = null!;
        public FakeSource Source = null!;
        public RecordingLog Log = null!;
        public Me User = null!;
        public OntologyActionService Svc = null!;
    }

    private static Rig NewRig(bool requiresApproval = true)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = Product, CompanyId = Co, Name = "factory-test fleet", Kit = "360", Status = "active", OwnerId = Owner });
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Co, RoleId = 1, Status = "active", Kind = "person", Name = "Owner", Email = "owner@example.test" });
        db.Users.Add(new UserDB { Id = Requester, CompanyId = Co, RoleId = 1, Status = "active", Kind = "person", Name = "Requester", Email = "req@example.test" });
        db.SaveChanges();

        var arango = new FakeArango
        {
            Ontology = new OntologyVertex
            {
                ProductId = Product.ToString(),
                Content = new BusinessOntology
                {
                    Entities = new() { new BusinessEntity { Id = "e1", Name = "Aircraft" } },
                    Actions = new()
                    {
                        new OntologyAction
                        {
                            Id = "action.ground-aircraft", Name = "Ground aircraft", EntityId = "e1", KeyColumn = "tail_no", RequiresApproval = requiresApproval,
                            Fields = new() { new OntologyActionField { Column = "status", Required = true, Allowed = new() { "Active", "Grounded" } } },
                        },
                    },
                },
            },
        };
        var source = DispatchProxy.Create<IOntologyGraphExplorerService, FakeSource>();
        var log = new RecordingLog(db);
        var user = new Me();
        var mail = new CollabMailService(db, new ConfigurationBuilder().Build(), NullLogger<CollabMailService>.Instance, new ServiceCollection().BuildServiceProvider());
        var svc = new OntologyActionService(arango, db, source, user, mail, new ConfigurationBuilder().Build(), NullLogger<OntologyActionService>.Instance, log);
        return new Rig { Db = db, Arango = arango, Source = (FakeSource)(object)source, Log = log, User = user, Svc = svc };
    }

    private static ActionRunRequest Ask(string status = "Grounded", string key = "N123") =>
        new() { Key = key, Values = new() { ["status"] = status }, Reason = "factory-test" };

    // ---- A1, A3 ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Pending_request_writes_an_action_request_event_for_the_requester()
    {
        var r = NewRig();
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);

        run.Status.Should().Be("pending");
        var e = r.Log.Events.Should().ContainSingle().Subject;
        e.Action.Should().Be("action.request");
        e.Kind.Should().Be("product");
        e.Resource.Should().Be(Product.ToString());
        e.User.Should().Be(Requester);
        e.Allowed.Should().BeTrue();
        e.Collapse.Should().BeFalse();
        e.Detail.Should().Contain("pending").And.Contain("Ground aircraft").And.Contain("N123").And.Contain("status").And.Contain(run.Key);
        e.Detail.Should().NotContain("Grounded").And.NotContain("Active");
    }

    [Fact]
    public async Task Auto_applied_request_writes_an_event_and_still_the_write_back_row()
    {
        var r = NewRig(requiresApproval: false);
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);

        run.Status.Should().Be("applied");
        r.Log.Events.Should().ContainSingle(e => e.Action == "action.request" && e.Detail!.Contains("auto-applied") && !e.Collapse && e.User == Requester);
        r.Db.WriteBacks.Count(w => w.Kind == "action").Should().Be(1);
    }

    // ---- A2 ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Approving_by_another_user_writes_action_approve_by_the_approver()
    {
        var r = NewRig();
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        r.User.UserId = Owner;
        var done = await r.Svc.ApproveAsync(Product, run.Key, new ActionDecision(), default);

        done.Status.Should().Be("applied");
        var e = r.Log.Events.Should().Contain(x => x.Action == "action.approve").Subject;
        e.User.Should().Be(Owner);
        e.Kind.Should().Be("product");
        e.Collapse.Should().BeFalse();
        e.Detail.Should().Contain("approved").And.NotContain("Grounded");
    }

    [Fact]
    public async Task Rejecting_writes_action_reject_by_the_decider()
    {
        var r = NewRig();
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        r.User.UserId = Owner;
        var done = await r.Svc.RejectAsync(Product, run.Key, new ActionDecision { Note = "no" }, default);

        done.Status.Should().Be("rejected");
        r.Log.Events.Should().Contain(x => x.Action == "action.reject" && x.User == Owner && x.Kind == "product" && x.Resource == Product.ToString() && !x.Collapse);
    }

    // ---- A4 ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Undo_writes_action_undo_by_the_acting_user()
    {
        var r = NewRig(requiresApproval: false);
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        r.User.UserId = Owner;
        var undone = await r.Svc.UndoAsync(Product, run.Key, default);

        undone.Status.Should().Be("reverted");
        r.Log.Events.Should().Contain(x => x.Action == "action.undo" && x.User == Owner && x.Kind == "product" && !x.Collapse);
    }

    // ---- A5 ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Failed_write_ends_failed_as_before_and_adds_action_failed()
    {
        var r = NewRig(requiresApproval: false);
        r.Source.FailWrites = true;
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);

        run.Status.Should().Be("failed");
        run.Error.Should().Contain("refused");
        r.Log.Events.Select(e => e.Action).Should().Equal("action.request", "action.failed");
        r.Log.Events.Last().Detail.Should().Contain("failed");
        r.Log.Events.Last().Collapse.Should().BeFalse();
    }

    [Fact]
    public async Task Approved_run_whose_write_fails_ends_failed_and_adds_action_failed()
    {
        var r = NewRig();
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        r.Source.FailWrites = true;
        r.User.UserId = Owner;
        var done = await r.Svc.ApproveAsync(Product, run.Key, new ActionDecision(), default);

        done.Status.Should().Be("failed");
        r.Log.Events.Select(e => e.Action).Should().Equal("action.request", "action.approve", "action.failed");
    }

    // ---- A6 ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Two_identical_requests_both_reach_the_log_uncollapsed()
    {
        var r = NewRig();
        await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);

        r.Log.Events.Where(e => e.Action == "action.request").Should().HaveCount(2).And.OnlyContain(e => e.Collapse == false);
    }

    // ---- A8 ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Exploded", "N123", "action.ground-aircraft", 400)]   // value not allowed
    [InlineData("", "N123", "action.ground-aircraft", 400)]           // required field missing
    [InlineData("Grounded", "N123", "action.nope", 404)]              // unknown action
    [InlineData("Active", "N123", "action.ground-aircraft", 400)]     // nothing to change
    public async Task Refused_requests_keep_their_status_and_write_no_event(string status, string key, string action, int expected)
    {
        var r = NewRig();
        var ex = await Assert.ThrowsAsync<ActionException>(() => r.Svc.RequestAsync(Product, action, Ask(status, key), default));

        ex.Status.Should().Be(expected);
        r.Log.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Approving_your_own_request_or_a_decided_run_is_refused_without_a_new_event()
    {
        var r = NewRig();
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        var before = r.Log.Events.Count;

        var self = NewRig();
        self.User.UserId = Owner; // the owner may decide, but not on their own request
        var own = await self.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);
        (await Assert.ThrowsAsync<ActionException>(() => self.Svc.ApproveAsync(Product, own.Key, new ActionDecision(), default))).Status.Should().Be(403);
        self.Log.Events.Should().ContainSingle(e => e.Action == "action.request");

        r.User.UserId = Owner;
        await r.Svc.ApproveAsync(Product, run.Key, new ActionDecision(), default);
        var after = r.Log.Events.Count;
        (await Assert.ThrowsAsync<ActionException>(() => r.Svc.ApproveAsync(Product, run.Key, new ActionDecision(), default))).Status.Should().Be(409);
        (await Assert.ThrowsAsync<ActionException>(() => r.Svc.RejectAsync(Product, run.Key, new ActionDecision(), default))).Status.Should().Be(409);
        r.Log.Events.Count.Should().Be(after).And.BeGreaterThan(before);
    }

    // ---- A9 ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_failing_audit_store_does_not_change_the_pending_request()
    {
        var r = NewRig();
        r.Log.Throw = true;
        var run = await r.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default);

        run.Status.Should().Be("pending");
        r.Arango.Runs.Should().ContainKey(run.Key);
    }

    [Fact]
    public async Task A_failing_audit_store_does_not_change_an_applied_or_failed_run()
    {
        var ok = NewRig(requiresApproval: false);
        ok.Log.Throw = true;
        (await ok.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default)).Status.Should().Be("applied");
        ok.Source.Row["status"].Should().Be("Grounded");

        var bad = NewRig(requiresApproval: false);
        bad.Log.Throw = true;
        bad.Source.FailWrites = true;
        (await bad.Svc.RequestAsync(Product, "action.ground-aircraft", Ask(), default)).Status.Should().Be("failed");
    }
}
