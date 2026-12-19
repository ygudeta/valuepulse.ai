using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// /pulseiq/verified: 403 for a caller without productUpdate on every route (A5), another company's product gets nothing (A13),
/// entries are read and written only under the caller's company and product (A13), a failing run for a person without
/// access to the data leaves the entry verified (A5) and product changes send answers to Needs review (A10).
/// </summary>
public class VerifiedAnswerEndpointTests
{
    private const long Co = 7, OtherCo = 8, Me = 2, MyProduct = 100, OtherProduct = 200;

    public class FakeAccess : DispatchProxy
    {
        public bool Allow { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Task.FromResult(Allow);
    }

    private sealed class Me_ : ICurrentUserContext
    {
        public long UserId => Me;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    /// <summary>Stands in for the Arango-backed service: keeps entries in memory and records every call.</summary>
    private sealed class SpyVerified : VerifiedAnswerService
    {
        public SpyVerified() : base(null!, null!, null!, null!, null!, null!) { }
        public List<VerifiedAnswerDoc> Docs { get; } = new();
        public List<string> Calls { get; } = new();
        public List<(string Key, string Status)> Statuses { get; } = new();
        public VerifiedRun NextRun { get; set; } = new() { Ok = true };

        public override Task<List<VerifiedAnswerDoc>> ListAsync(long companyId, long productId)
        {
            Calls.Add($"list:{companyId}:{productId}");
            return Task.FromResult(Docs.Where(d => d.CompanyId == companyId && d.ProductId == productId).ToList());
        }
        public override async Task<VerifiedAnswerDoc?> GetAsync(long companyId, long productId, string key) =>
            (await ListAsync(companyId, productId)).FirstOrDefault(d => d.Key == key);
        public override Task<VerifiedAnswerDoc> SaveAsync(VerifiedAnswerDoc doc, IEnumerable<string>? tables)
        {
            Calls.Add($"save:{doc.CompanyId}:{doc.ProductId}");
            doc.Key ??= Guid.NewGuid().ToString("N");
            Docs.RemoveAll(d => d.Key == doc.Key);
            Docs.Add(doc);
            return Task.FromResult(doc);
        }
        public override Task<bool> DeleteAsync(long companyId, long productId, string key)
        {
            Calls.Add("delete:" + key);
            return Task.FromResult(Docs.RemoveAll(d => d.Key == key && d.CompanyId == companyId && d.ProductId == productId) > 0);
        }
        public override Task SetStatusAsync(string key, string status, string? note)
        {
            Statuses.Add((key, status));
            var d = Docs.FirstOrDefault(x => x.Key == key);
            if (d != null) d.Status = status;
            return Task.CompletedTask;
        }
        public override async Task NeedsReviewAsync(VerifiedAnswerDoc v, string? note) => await SetStatusAsync(v.Key!, "needs_review", note);
        public override Task<Valuepulse.Backend.Agents.Pipeline.OrchestrationContext> ContextAsync(long companyId, long productId, long userId)
        { Calls.Add("context"); return Task.FromResult<Valuepulse.Backend.Agents.Pipeline.OrchestrationContext>(null!); }
        public override Task<VerifiedRun> RunAsync(string sql, Valuepulse.Backend.Agents.Pipeline.OrchestrationContext context)
        { Calls.Add("run"); return Task.FromResult(NextRun); }
        public override Task<List<string>> TablesAsync(string sql, string? platform) => Task.FromResult(new List<string> { "heroes" });
    }

    private static VerifiedAnswerDoc Entry(string key, long company = Co, long product = MyProduct, string status = "verified") =>
        new() { Key = key, CompanyId = company, ProductId = product, Question = "How many heroes?", Sql = "select 1", Status = status, ApproverId = Me };

    private static (PulseIqController C, AppDbContext Db) Make(bool allow)
    {
        var access = DispatchProxy.Create<IResourceAccessEvaluator, FakeAccess>();
        ((FakeAccess)(object)access).Allow = allow;
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = MyProduct, CompanyId = Co, OwnerId = 1, Name = "Superhero", Kit = "asset", Status = "active" });
        db.Products.Add(new ProductDB { Id = OtherProduct, CompanyId = OtherCo, OwnerId = 9, Name = "Other company product", Kit = "asset", Status = "active" });
        db.SaveChanges();
        return (new PulseIqController(null!, new Me_(), access), db);
    }

    private static PulseIqController.VerifiedBody Body(long product) => new() { ProductId = product, Question = "How many heroes?", Sql = "select 1" };

    private static void Is(ActionResult r, int status) => r.Should().BeAssignableTo<ObjectResult>().Which.StatusCode.Should().Be(status);

    [Fact]
    public async Task A5_without_productUpdate_every_route_returns_403_and_touches_nothing()
    {
        var (c, db) = Make(allow: false);
        var spy = new SpyVerified();
        spy.Docs.Add(Entry("k1"));

        Is(await c.VerifiedList(MyProduct, db, spy), 403);
        Is(await c.VerifiedPreview(Body(MyProduct), db, spy), 403);
        Is(await c.VerifiedCreate(Body(MyProduct), db, spy), 403);
        Is(await c.VerifiedUpdate("k1", Body(MyProduct), db, spy), 403);
        Is(await c.VerifiedDelete("k1", MyProduct, db, spy), 403);
        Is(await c.VerifiedRecheck("k1", MyProduct, db, spy), 403);

        spy.Calls.Should().BeEmpty();
        spy.Docs.Should().ContainSingle().Which.Status.Should().Be("verified");
    }

    [Fact]
    public async Task A13_another_companys_product_returns_404_on_every_route_even_for_a_manager()
    {
        var (c, db) = Make(allow: true);
        var spy = new SpyVerified();
        spy.Docs.Add(Entry("other", OtherCo, OtherProduct));

        (await c.VerifiedList(OtherProduct, db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedPreview(Body(OtherProduct), db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedCreate(Body(OtherProduct), db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedUpdate("other", Body(OtherProduct), db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedDelete("other", OtherProduct, db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedRecheck("other", OtherProduct, db, spy)).Should().BeOfType<NotFoundObjectResult>();

        spy.Calls.Should().BeEmpty();
        spy.Docs.Should().ContainSingle("the other company's entry is untouched");
    }

    [Fact]
    public async Task A13_a_manager_sees_and_changes_only_entries_of_their_own_company_and_product()
    {
        var (c, db) = Make(allow: true);
        var spy = new SpyVerified();
        spy.Docs.Add(Entry("mine"));
        spy.Docs.Add(Entry("sameKeyOtherProduct", Co, 101));
        spy.Docs.Add(Entry("otherCompany", OtherCo, MyProduct));

        var list = (OkObjectResult)await c.VerifiedList(MyProduct, db, spy);
        System.Text.Json.JsonSerializer.Serialize(list.Value).Should().Contain("mine").And.NotContain("otherCompany").And.NotContain("sameKeyOtherProduct");

        // an entry of another company cannot be deleted or re-checked by key, even on the caller's own product
        (await c.VerifiedDelete("otherCompany", MyProduct, db, spy)).Should().BeOfType<NotFoundObjectResult>();
        (await c.VerifiedRecheck("otherCompany", MyProduct, db, spy)).Should().BeOfType<NotFoundObjectResult>();
        spy.Docs.Should().HaveCount(3);

        (await c.VerifiedCreate(Body(MyProduct), db, spy)).Should().BeOfType<OkObjectResult>();
        spy.Calls.Should().Contain($"save:{Co}:{MyProduct}");
    }

    [Fact]
    public async Task A5_a_run_that_fails_for_lack_of_access_is_not_a_fault_of_the_answer_but_a_real_failure_is()
    {
        VerifiedAnswerService.LooksLikeAccess("ERROR: permission denied for table heroes").Should().BeTrue();
        VerifiedAnswerService.LooksLikeAccess("Insufficient privileges to operate on table").Should().BeTrue();
        VerifiedAnswerService.LooksLikeAccess("column \"power\" does not exist").Should().BeFalse();
        VerifiedAnswerService.LooksLikeAccess("timeout").Should().BeFalse();

        // re-check by a manager: a failing run sends the entry to Needs review; a working one returns it to verified
        var (c, db) = Make(allow: true);
        var spy = new SpyVerified { NextRun = new VerifiedRun { Ok = false, Error = "column x does not exist" } };
        spy.Docs.Add(Entry("k1"));
        await c.VerifiedRecheck("k1", MyProduct, db, spy);
        spy.Docs[0].Status.Should().Be("needs_review");

        spy.NextRun = new VerifiedRun { Ok = true };
        await c.VerifiedRecheck("k1", MyProduct, db, spy);
        spy.Docs[0].Status.Should().Be("verified");
    }

    [Fact]
    public async Task A10_a_product_change_sends_only_that_products_verified_answers_to_needs_review()
    {
        var spy = new SpyVerified();
        spy.Docs.Add(Entry("a"));
        spy.Docs.Add(Entry("b", status: "needs_review"));
        spy.Docs.Add(Entry("c", Co, 101));
        spy.Docs.Add(Entry("d", OtherCo, MyProduct));

        var flagged = await spy.FlagProductChangedAsync(Co, MyProduct, "The product's tables changed.");

        flagged.Select(f => f.Key).Should().Equal("a");
        spy.Docs.Single(d => d.Key == "a").Status.Should().Be("needs_review");
        spy.Docs.Single(d => d.Key == "c").Status.Should().Be("verified");
        spy.Docs.Single(d => d.Key == "d").Status.Should().Be("verified");
    }
}
