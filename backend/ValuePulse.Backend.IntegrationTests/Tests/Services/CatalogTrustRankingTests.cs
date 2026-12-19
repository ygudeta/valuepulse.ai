using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Catalog trust signals, review fixes: usage counts only the company's own people, each query is credited to one
/// product, the trust-ranked picker scores a bounded head and pages correctly past it, deprecated search hits rank
/// below every other hit after a rerank, and the "Use this instead" link opens in the app like other result links.
/// </summary>
public class CatalogTrustRankingTests
{
    private const long Co = 1, Other = 2;
    private const long Asset = 100, Semantic = 101, Product360 = 102, Elsewhere = 900;

    private static AppDbContext Db()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new UserDB { Id = 10, CompanyId = Co, RoleId = 1, Name = "factory-test Ana", Email = "ana@factory-test.local", Status = "active" });
        db.Users.Add(new UserDB { Id = 11, CompanyId = Co, RoleId = 1, Name = "factory-test Ben", Email = "ben@factory-test.local", Status = "active" });
        db.Users.Add(new UserDB { Id = 20, CompanyId = Other, RoleId = 1, Name = "factory-test Zed", Email = "zed@factory-test.local", Status = "active" });
        // two products on the same table: the asset (owner of the table's own queries) and a later one built on it
        db.Products.Add(new ProductDB { Id = Asset, CompanyId = Co, OwnerId = 10, Name = "factory-test crew", Kit = "asset", Status = "active", RepositoryId = "Table/crew_member" });
        db.Products.Add(new ProductDB { Id = Semantic, CompanyId = Co, OwnerId = 10, Name = "factory-test crew view", Kit = "semantic", Status = "active", RepositoryId = "Table/crew_member" });
        db.Products.Add(new ProductDB { Id = Product360, CompanyId = Co, OwnerId = 10, Name = "factory-test ops 360", Kit = "360", Status = "active" });
        // another company with a table of the same name
        db.Products.Add(new ProductDB { Id = Elsewhere, CompanyId = Other, OwnerId = 20, Name = "factory-test crew (other co)", Kit = "asset", Status = "active", RepositoryId = "Table/crew_member" });
        db.SaveChanges();
        return db;
    }

    private static CatalogTrustService Service(AppDbContext db) => new(db, null!, null!, NullLogger<CatalogTrustService>.Instance);

    private static readonly HashSet<string> OurPeople = new() { "10", "11" };

    [Fact]
    public void Logs_from_another_company_on_a_same_named_table_are_not_counted()
    {
        var owners = new Dictionary<string, long> { ["crew_member"] = Asset };
        var logs = new[]
        {
            new CatalogTrustService.LogRow { T = "Table/crew_member", U = "10", N = 3 },
            new CatalogTrustService.LogRow { T = "Table/crew_member", U = "20", N = 50 },   // the other company's user
            new CatalogTrustService.LogRow { T = "crew_member", U = "anonymous", N = 7 },    // no person: not use
            new CatalogTrustService.LogRow { T = "crew_member", U = "ValueDictionary", N = 9 }, // background read
        };
        var credit = CatalogTrustService.Credit(new[] { Asset }, logs, OurPeople, owners);
        credit[Asset].Queries.Should().Be(3);
        credit[Asset].People.Should().BeEquivalentTo(new[] { "10" });
    }

    [Fact]
    public void A_query_is_credited_to_one_product_only()
    {
        var owners = new Dictionary<string, long> { ["crew_member"] = Asset };
        var logs = new[]
        {
            // table-only: the table's asset product, not every product on the table
            new CatalogTrustService.LogRow { T = "Table/crew_member", U = "10", N = 4 },
            // run inside the semantic product: that product only, even though it names the same table
            new CatalogTrustService.LogRow { T = "Table/crew_member", P = Semantic.ToString(), U = "11", N = 2 },
            // run inside the 360: the 360 only
            new CatalogTrustService.LogRow { T = "Table/crew_member", P = Product360.ToString(), U = "11", N = 5 },
        };
        var credit = CatalogTrustService.Credit(new[] { Asset, Semantic, Product360 }, logs, OurPeople, owners);
        credit[Asset].Queries.Should().Be(4);
        credit[Semantic].Queries.Should().Be(2);
        credit[Product360].Queries.Should().Be(5);
        credit.Values.Sum(c => c.Queries).Should().Be(11, "every query counts once");

        // asking only for the semantic product: the table's own queries are the asset's, not its
        var alone = CatalogTrustService.Credit(new[] { Semantic }, logs, OurPeople, owners);
        alone.Should().ContainKey(Semantic).And.HaveCount(1);
        alone[Semantic].Queries.Should().Be(2);
    }

    [Fact]
    public async Task The_table_owner_is_the_company_asset_product()
    {
        using var db = Db();
        var owners = await Service(db).TableOwnersAsync(Co, new[] { "crew_member" }, default);
        owners["crew_member"].Should().Be(Asset, "the asset product, never the other company's same-named table");

        // without an asset product the oldest product on the table owns its queries
        db.Products.Remove(db.Products.Find(Asset)!);
        db.SaveChanges();
        (await Service(db).TableOwnersAsync(Co, new[] { "crew_member" }, default))["crew_member"].Should().Be(Semantic);
    }

    private static TrustSignals Sig(bool certified = false, bool deprecated = false, int queries = 0) =>
        new(certified, deprecated ? new TrustDeprecation(DateTime.UtcNow, "old", null, null, null) : null, new TrustUsage(queries, 0, 0));

    [Fact]
    public void The_ranked_picker_scores_only_a_bounded_head()
    {
        // 500 products in the usual order; only the first `cap` are reordered
        const int cap = 50;
        var usual = Enumerable.Range(1, 500).Select(i => (long)i).ToList();
        var signals = new Dictionary<long, TrustSignals>
        {
            [7] = Sig(deprecated: true),
            [30] = Sig(certified: true),
            [40] = Sig(queries: 9),
            [300] = Sig(certified: true), // past the head: never read, never moved
        };

        var (head, tailSkip, tailTake) = CatalogTrustService.RankedPage(usual, signals, 0, 3, cap);
        head.Should().Equal(30, 40, 1);
        (tailSkip, tailTake).Should().Be((cap, 0));

        // paging through the whole list gives every product exactly once, deprecated last of the head
        var seen = new List<long>();
        for (var skip = 0; skip < usual.Count; skip += 7)
        {
            var (h, ts, tt) = CatalogTrustService.RankedPage(usual.Take(cap).ToList(), signals, skip, 7, cap);
            seen.AddRange(h);
            seen.AddRange(usual.Skip(ts).Take(tt));
        }
        seen.Should().HaveCount(usual.Count).And.OnlyHaveUniqueItems();
        seen.IndexOf(7).Should().Be(cap - 1, "deprecated goes to the end of the scored head");
        seen.IndexOf(300).Should().Be(299, "past the head the usual order is kept");

        // a page straddling the head's end takes its rest from the usual order
        var (h2, ts2, tt2) = CatalogTrustService.RankedPage(usual.Take(cap).ToList(), signals, cap - 2, 5, cap);
        h2.Should().HaveCount(2);
        (ts2, tt2).Should().Be((cap, 3));

        // a short list is the whole list: nothing follows it
        var (h3, ts3, tt3) = CatalogTrustService.RankedPage(new long[] { 1, 2 }, signals, 0, 10, cap);
        h3.Should().Equal(1L, 2L);
        (ts3, tt3).Should().Be((0, 0));
        CatalogTrustService.RankCandidates.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(500);
    }

    private static EverythingHit Hit(string kind, string id, double score, bool deprecated = false) =>
        new() { Kind = kind, Id = id, Name = "factory-test " + id, Score = score, Trust = deprecated ? Sig(deprecated: true) : null };

    [Fact]
    public void Deprecated_hits_rank_below_every_other_hit_after_a_rerank()
    {
        // as the rerank leaves them: the model's order as scores 100, 99, ... with a deprecated pick on top
        var dep = Hit("product", "1", 100.01, deprecated: true);
        var r = new EverythingResults();
        r.Groups.Add(("products", "Data products", new List<EverythingHit> { dep, Hit("product", "2", 99.0), Hit("product", "3", 98.0) }));
        r.Groups.Add(("tables", "Tables & columns", new List<EverythingHit> { Hit("table", "t1", 2.0, deprecated: true), Hit("table", "t2", 1.5) }));
        r.Groups.Add(("dashboards", "Dashboards", new List<EverythingHit> { Hit("dashboard", "d1", 0.4) }));

        InternalSearchService.PlaceDeprecatedLast(r);

        r.Groups[0].Hits.Select(h => h.Id).Should().Equal("2", "3", "1");
        r.Groups[1].Hits.Select(h => h.Id).Should().Equal("t2", "t1");
        var flat = r.Groups.SelectMany(g => g.Hits).OrderByDescending(h => h.Score).Select(h => h.Id).ToList();
        flat.TakeLast(2).Should().Equal("1", "t1"); // both deprecated last of the whole list, in their own order
        flat.Take(4).Should().BeEquivalentTo(new[] { "2", "3", "t2", "d1" });
    }

    [Fact]
    public void The_use_instead_link_opens_in_the_app_like_other_result_links()
    {
        var hit = Hit("product", "1", 1, deprecated: true);
        hit.Trust = new TrustSignals(false, new TrustDeprecation(DateTime.UtcNow, "old", null, "42", "factory-test orders"), TrustUsage.None);
        var r = new EverythingResults();
        r.Groups.Add(("products", "Data products", new List<EverythingHit> { hit }));
        var html = EverythingRenderer.Render(r);
        html.Should().Contain("data-use-instead href=\"/products/42\" data-open=\"product\" data-id=\"42\" data-name=\"factory-test orders\" data-tab=\"details\"");
        EverythingRenderer.DeprecationWarning(new[] { hit }).Should().Contain("data-open=\"product\" data-id=\"42\"");
    }
}
