using System.Reflection;
using System.Text.Json;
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
/// GET /pulseiq/insights: who may call it (A1), whose products it answers for (A10) and what leaves the server (A8).
/// The controller is called directly with an in-memory product table and a recording stand-in for the insights service.
/// </summary>
public class PulseIqInsightsEndpointTests
{
    private const long Co = 7, OtherCo = 8, Me = 2, MyProduct = 100, OtherProduct = 200;

    /// <summary>Answers every permission check with a fixed value and remembers what was asked.</summary>
    public class FakeAccess : DispatchProxy
    {
        public bool Allow { get; set; }
        public List<string> Asked { get; } = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Asked.Add($"{method!.Name}:{args![0]}:{args[1]}");
            return Task.FromResult(Allow);
        }
    }

    private sealed class Me_ : ICurrentUserContext
    {
        public long UserId => Me;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    /// <summary>Stands in for the Arango-backed service: records the call, returns an empty result.</summary>
    private sealed class SpyInsights : PulseIqInsightsService
    {
        public int Calls;
        public (long Company, long Product, long Viewer)? Last;

        public SpyInsights() : base(null!, null!) { }

        public override Task<AnswerInsights> GetAsync(long companyId, long productId, long viewerId, int days, string? glossary, string? productName)
        {
            Calls++;
            Last = (companyId, productId, viewerId);
            return Task.FromResult(AnswerInsightsBuilder.Build(new List<InsightRow>(), new List<AnswerFeedbackDoc>(), new HashSet<string>(), glossary, productName, days, DateTime.UtcNow));
        }
    }

    private static (PulseIqController Controller, FakeAccess Access, AppDbContext Db) Make(bool allow)
    {
        var access = DispatchProxy.Create<IResourceAccessEvaluator, FakeAccess>();
        ((FakeAccess)(object)access).Allow = allow;
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = MyProduct, CompanyId = Co, OwnerId = 1, Name = "Superhero", Kit = "asset", Status = "active", Glossary = "Hero: a person" });
        db.Products.Add(new ProductDB { Id = OtherProduct, CompanyId = OtherCo, OwnerId = 9, Name = "Other company product", Kit = "asset", Status = "active" });
        db.SaveChanges();
        return (new PulseIqController(null!, new Me_(), access), (FakeAccess)(object)access, db);
    }

    [Fact]
    public async Task A1_a_reader_without_manage_rights_gets_403_and_the_service_is_never_called()
    {
        var (c, access, db) = Make(allow: false);
        var spy = new SpyInsights();

        var result = await c.Insights(MyProduct, 30, db, spy);

        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        spy.Calls.Should().Be(0);
        access.Asked.Should().ContainSingle().Which.Should().Be($"HasProductPermissionAsync:{MyProduct}:productUpdate");
    }

    [Fact]
    public async Task A10_another_companys_product_returns_404_with_no_data_even_for_someone_who_may_manage_it()
    {
        // the permission check passes (it is keyed on the product id), so the company scope is what must stop it
        var (c, _, db) = Make(allow: true);
        var spy = new SpyInsights();

        var result = await c.Insights(OtherProduct, 30, db, spy);

        result.Should().BeOfType<NotFoundObjectResult>();
        JsonSerializer.Serialize(((NotFoundObjectResult)result).Value).Should().NotContain("Other company product");
        spy.Calls.Should().Be(0);
    }

    [Fact]
    public async Task A10_a_product_that_does_not_exist_returns_404()
    {
        var (c, _, db) = Make(allow: true);
        var spy = new SpyInsights();
        (await c.Insights(999, 30, db, spy)).Should().BeOfType<NotFoundObjectResult>();
        spy.Calls.Should().Be(0);
    }

    [Fact]
    public async Task A8_a_manager_of_the_own_company_product_gets_data_scoped_to_company_product_and_themselves()
    {
        var (c, _, db) = Make(allow: true);
        var spy = new SpyInsights();

        var result = await c.Insights(MyProduct, 0, db, spy);

        result.Should().BeOfType<OkObjectResult>();
        spy.Last.Should().Be((Co, MyProduct, Me));
    }
}
