using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers, the rules for serving an entry in chat and for storing one:
/// a chosen Did-you-mean suggestion runs exactly that entry (scoped to company and product); any block of an entry's own SQL
/// (guard, strict parse, unsupported platform) or a changed product structure sends it to Needs review and it is not served
/// again; "Certified sources only" keeps a verified answer on an uncertified product from being served; deletes are scoped in
/// one query; over-long text is refused with 400 (never cut); a capped preview says "at least".
/// </summary>
public class VerifiedAnswerServeRulesTests
{
    private const long Co = 7, OtherCo = 8, Product = 100, OtherProduct = 101;
    private const string Fp = "fp-now";

    /// <summary>The service with in-memory storage; the structure, certification and strict parse are set by each test.</summary>
    private sealed class Svc : VerifiedAnswerService
    {
        public Svc(SqlExecutionTool? exec = null) : base(null!, exec!, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance) { }
        public List<VerifiedAnswerDoc> Docs { get; } = new();
        public string? CurrentFingerprint { get; set; } = Fp;
        public bool Certified { get; set; }
        /// <summary>null: run the real guard and platform checks and treat the strict parse as passing.</summary>
        public string? ParseResult { get; set; }
        public List<string> Saved { get; } = new();

        public override Task<List<VerifiedAnswerDoc>> ListAsync(long companyId, long productId) =>
            Task.FromResult(Docs.Where(d => d.CompanyId == companyId && d.ProductId == productId).ToList());
        public override async Task<VerifiedAnswerDoc?> GetAsync(long companyId, long productId, string key) =>
            (await ListAsync(companyId, productId)).FirstOrDefault(d => d.Key == key);
        public override Task SetStatusAsync(string key, string status, string? note)
        {
            foreach (var d in Docs.Where(x => x.Key == key)) { d.Status = status; d.StatusNote = note; }
            return Task.CompletedTask;
        }
        public override Task NeedsReviewAsync(VerifiedAnswerDoc v, string? note) => SetStatusAsync(v.Key!, "needs_review", note);
        public override Task<string?> StructureFingerprintAsync(long companyId, long productId) => Task.FromResult(CurrentFingerprint);
        public override Task<bool> ProductCertifiedAsync(long companyId, long productId) => Task.FromResult(Certified);
        public override async Task<string?> ReadOnlyErrorAsync(string sql, OrchestrationContext context)
        {
            var platform = context.Connection?.PlatformName;
            if (ReadOnlySqlGuard.Check(sql, platform) is { } why) return why;
            if (ValuePulse.Backend.Repository.Helper.ReadOnlyExecution.RefusalFor(platform) is { } refused) return refused;
            await Task.Yield();
            return ParseResult;
        }
        public override Task<VerifiedAnswerDoc> SaveAsync(VerifiedAnswerDoc doc, IEnumerable<string>? tables)
        { Saved.Add(doc.Sql); return Task.FromResult(doc); }
        public override Task<OrchestrationContext> ContextAsync(long companyId, long productId, long userId) => Task.FromResult(Ctx("postgres"));
        public override Task<VerifiedRun> RunAsync(string sql, OrchestrationContext context)
        { Saved.Add("run"); return Task.FromResult(new VerifiedRun { Ok = true }); }
        public override Task<List<string>> TablesAsync(string sql, string? platform) => Task.FromResult(new List<string>());
    }

    private static OrchestrationContext Ctx(string platform) => new() { Connection = new ConnectionDB { PlatformName = platform } };

    private static VerifiedAnswerDoc Entry(string key, string question, string sql = "SELECT superhero_name FROM superhero ORDER BY strength DESC",
        long company = Co, long product = Product, string status = "verified", string? fingerprint = Fp) =>
        new() { Key = key, CompanyId = company, ProductId = product, Question = question, Sql = sql, Status = status, StructureFingerprint = fingerprint, ApproverName = "Owner" };

    // ---------------------------------------------------------------- 3. Did you mean: the chosen entry runs

    [Fact]
    public async Task Choosing_a_suggestion_serves_that_entry_by_its_id_even_when_the_text_matches_another()
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "Which superheroes have the highest strength?"));
        s.Docs.Add(Entry("b", "Which superheroes are the strongest?"));

        // the text is entry a's question, but the person chose entry b
        var r = await s.ResolveAsync(Co, Product, "Which superheroes have the highest strength?", "b", false, Ctx("postgres"));
        r.Serve!.Key.Should().Be("b");
        r.Near.Should().BeNull();
    }

    [Fact]
    public async Task A_near_match_is_offered_with_its_entry_and_choosing_it_serves_it()
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "Which superheroes have the highest strength?"));

        var asked = await s.ResolveAsync(Co, Product, "Show the strongest superheroes", null, false, Ctx("postgres"));
        asked.Serve.Should().BeNull();
        asked.Near!.Key.Should().Be("a");

        var chosen = await s.ResolveAsync(Co, Product, asked.Near.Question, asked.Near.Key, false, Ctx("postgres"));
        chosen.Serve!.Key.Should().Be("a");
    }

    [Theory]
    [InlineData(OtherCo, Product)]
    [InlineData(Co, OtherProduct)]
    public async Task A_chosen_id_of_another_company_or_product_serves_nothing(long company, long product)
    {
        var s = new Svc();
        s.Docs.Add(Entry("x", "Which superheroes have the highest strength?", company: company, product: product));
        var r = await s.ResolveAsync(Co, Product, "Which superheroes have the highest strength?", "x", false, Ctx("postgres"));
        r.Should().Be(VerifiedResolution.Nothing);
    }

    [Fact]
    public async Task A_chosen_id_in_needs_review_serves_nothing()
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "q one", status: "needs_review"));
        (await s.ResolveAsync(Co, Product, "q one", "a", false, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
    }

    // ---------------------------------------------------------------- 4. any block of the entry's SQL: Needs review, fall back

    [Theory]
    [InlineData("postgres", "SELECT pg_sleep(10)")]               // guard
    [InlineData("snowflake", "SELECT SYSTEM$WAIT(10)")]           // guard, Snowflake
    [InlineData("databricks", "SELECT main.default.f(x) FROM t")] // guard, Databricks deny-by-default
    [InlineData("trino", "SELECT name FROM superhero")]           // unsupported platform
    public async Task A_blocked_entry_goes_to_needs_review_and_is_not_served_again(string platform, string sql)
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "Which superheroes have the highest strength?", sql));

        var first = await s.ResolveAsync(Co, Product, "which superheroes have the highest strength", null, false, Ctx(platform));
        first.Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("needs_review");

        var again = await s.ResolveAsync(Co, Product, "which superheroes have the highest strength", null, false, Ctx(platform));
        again.Should().Be(VerifiedResolution.Nothing);
        (await s.ResolveAsync(Co, Product, "x", "a", false, Ctx(platform))).Should().Be(VerifiedResolution.Nothing, "not by its id either");
    }

    [Fact]
    public async Task A_strict_parse_refusal_goes_to_needs_review()
    {
        var s = new Svc { ParseResult = "Only read-only SELECT queries can be verified." };
        s.Docs.Add(Entry("a", "q one"));
        (await s.ResolveAsync(Co, Product, "q one", null, false, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("needs_review");
    }

    [Fact]
    public async Task An_unavailable_checker_falls_back_without_blaming_the_entry()
    {
        var s = new Svc { ParseResult = VerifiedAnswerService.CheckUnavailable };
        s.Docs.Add(Entry("a", "q one"));
        (await s.ResolveAsync(Co, Product, "q one", null, false, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("verified");
    }

    [Fact]
    public async Task A_clean_entry_is_served()
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "q one"));
        (await s.ResolveAsync(Co, Product, "q one", null, false, Ctx("postgres"))).Serve!.Key.Should().Be("a");
    }

    // ---------------------------------------------------------------- 6. changed product structure: stale at serve time

    [Theory]
    [InlineData("fp-old")]
    [InlineData(null)] // stored before fingerprints existed
    public async Task A_changed_product_structure_is_stale_even_when_marking_on_change_failed(string? stored)
    {
        var s = new Svc();
        s.Docs.Add(Entry("a", "q one", fingerprint: stored));

        (await s.ResolveAsync(Co, Product, "q one", null, false, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("needs_review");
        s.Docs[0].StatusNote.Should().Be(VerifiedAnswerService.ProductChanged);
    }

    [Fact]
    public async Task An_unreadable_product_structure_falls_back_without_marking()
    {
        var s = new Svc { CurrentFingerprint = null };
        s.Docs.Add(Entry("a", "q one"));
        (await s.ResolveAsync(Co, Product, "q one", null, false, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("verified");
    }

    [Fact]
    public void The_structure_fingerprint_ignores_order_and_changes_with_assets_tables_or_semantics()
    {
        var a = VerifiedAnswerService.StructureFingerprint("360", null, 4, new[] { (1L, (string?)"t1"), (2L, (string?)"t2") }, new[] { "t1=aa", "t2=bb" });
        var reordered = VerifiedAnswerService.StructureFingerprint("360", null, 4, new[] { (2L, (string?)"t2"), (1L, (string?)"t1") }, new[] { "t2=bb", "t1=aa" });
        reordered.Should().Be(a);
        VerifiedAnswerService.StructureFingerprint("360", null, 4, new[] { (1L, (string?)"t1") }, new[] { "t1=aa" }).Should().NotBe(a, "an asset was removed");
        VerifiedAnswerService.StructureFingerprint("360", null, 4, new[] { (1L, (string?)"t1"), (2L, (string?)"t2") }, new[] { "t1=aa", "t2=cc" }).Should().NotBe(a, "a metric changed");
        VerifiedAnswerService.StructureFingerprint("360", null, 5, new[] { (1L, (string?)"t1"), (2L, (string?)"t2") }, new[] { "t1=aa", "t2=bb" }).Should().NotBe(a, "another connection");
    }

    // ---------------------------------------------------------------- 7. Certified sources only

    [Fact]
    public async Task Certified_sources_only_does_not_serve_or_offer_a_verified_answer_on_an_uncertified_product()
    {
        var s = new Svc { Certified = false };
        s.Docs.Add(Entry("a", "Which superheroes have the highest strength?"));

        (await s.ResolveAsync(Co, Product, "Which superheroes have the highest strength?", null, true, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        (await s.ResolveAsync(Co, Product, "Show the strongest superheroes", null, true, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        (await s.ResolveAsync(Co, Product, "x", "a", true, Ctx("postgres"))).Should().Be(VerifiedResolution.Nothing);
        s.Docs[0].Status.Should().Be("verified", "the policy is not a fault of the entry");

        // the policy off, or the product certified: served
        (await s.ResolveAsync(Co, Product, "Which superheroes have the highest strength?", null, false, Ctx("postgres"))).Serve.Should().NotBeNull();
        s.Certified = true;
        (await s.ResolveAsync(Co, Product, "Which superheroes have the highest strength?", null, true, Ctx("postgres"))).Serve.Should().NotBeNull();
    }

    // ---------------------------------------------------------------- 2. delete is scoped in one query

    /// <summary>Applies the delete query to an in-memory collection the way Arango does (every filter applies).</summary>
    private sealed class FakeGraph : ArangoGraphService
    {
        public FakeGraph() : base("http://127.0.0.1:1", "none", "none", "none", NullLogger<ArangoGraphService>.Instance) { }
        public readonly List<VerifiedAnswerDoc> Docs = new();
        public readonly List<string> Queries = new();

        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            Queries.Add(aql);
            if (aql != VerifiedAnswerService.DeleteAql) return Task.FromResult(new List<T>());
            var gone = Docs.Where(d => d.Key == (string)bindVars["key"] && d.CompanyId == (long)bindVars["company"] && d.ProductId == (long)bindVars["product"]).ToList();
            Docs.RemoveAll(gone.Contains);
            return Task.FromResult(gone.Select(d => (T)(object)d.Key!).ToList());
        }
    }

    [Fact]
    public async Task Delete_matches_key_company_and_product_in_the_same_query()
    {
        var g = new FakeGraph();
        g.Docs.Add(Entry("mine", "q"));
        g.Docs.Add(Entry("theirs", "q", company: OtherCo));
        g.Docs.Add(Entry("otherProduct", "q", product: OtherProduct));
        var svc = new VerifiedAnswerService(g, null!, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance);

        (await svc.DeleteAsync(Co, Product, "theirs")).Should().BeFalse();
        (await svc.DeleteAsync(Co, Product, "otherProduct")).Should().BeFalse();
        g.Docs.Should().HaveCount(3);

        (await svc.DeleteAsync(Co, Product, "mine")).Should().BeTrue();
        g.Docs.Select(d => d.Key).Should().BeEquivalentTo("theirs", "otherProduct");

        VerifiedAnswerService.DeleteAql.Should().Contain("v._key == @key").And.Contain("v.companyId == @company")
            .And.Contain("v.productId == @product").And.Contain("REMOVE");
        g.Queries.Should().OnlyContain(q => q == VerifiedAnswerService.DeleteAql);
    }

    // ---------------------------------------------------------------- 5. storage limits: 400, never cut

    public class Allow : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Task.FromResult(true);
    }

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => 2;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    private static (PulseIqController C, AppDbContext Db) Controller()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = Product, CompanyId = Co, OwnerId = 1, Name = "Superhero", Kit = "asset", Status = "active" });
        db.SaveChanges();
        return (new PulseIqController(null!, new Me(), DispatchProxy.Create<IResourceAccessEvaluator, Allow>()), db);
    }

    public static IEnumerable<object[]> TooLongBodies()
    {
        yield return new object[] { new string('q', VerifiedAnswerService.MaxQuestion + 1), new List<string>(), "SELECT 1" };
        yield return new object[] { "q", new List<string>(), "SELECT 1 " + new string(' ', VerifiedAnswerService.MaxSql) };
        yield return new object[] { "q", Enumerable.Range(0, VerifiedAnswerService.MaxPhrasings + 1).Select(i => "p" + i).ToList(), "SELECT 1" };
        yield return new object[] { "q", new List<string> { new string('p', VerifiedAnswerService.MaxPhrasing + 1) }, "SELECT 1" };
    }

    [Theory]
    [MemberData(nameof(TooLongBodies))]
    public async Task Create_and_update_refuse_text_over_the_limits_before_running_or_saving(string question, List<string> phrasings, string sql)
    {
        var (c, db) = Controller();
        var s = new Svc();
        s.Docs.Add(Entry("k1", "q"));
        var body = new PulseIqController.VerifiedBody { ProductId = Product, Question = question, Phrasings = phrasings, Sql = sql };

        (await c.VerifiedCreate(body, db, s)).Should().BeOfType<BadRequestObjectResult>();
        (await c.VerifiedUpdate("k1", body, db, s)).Should().BeOfType<BadRequestObjectResult>();
        s.Saved.Should().BeEmpty("nothing is previewed, run or stored");
    }

    [Fact]
    public async Task Preview_refuses_sql_over_the_limit_and_a_fitting_body_is_stored_unchanged()
    {
        var (c, db) = Controller();
        var s = new Svc();
        var longSql = "SELECT 1 " + new string(' ', VerifiedAnswerService.MaxSql);
        (await c.VerifiedPreview(new PulseIqController.VerifiedBody { ProductId = Product, Sql = longSql }, db, s)).Should().BeOfType<BadRequestObjectResult>();
        s.Saved.Should().BeEmpty();

        var sql = "SELECT superhero_name FROM superhero" + new string(' ', VerifiedAnswerService.MaxSql - 40);
        (await c.VerifiedCreate(new PulseIqController.VerifiedBody { ProductId = Product, Question = "q", Sql = sql }, db, s)).Should().BeOfType<OkObjectResult>();
        s.Saved.Should().Equal("run", sql);
    }

    [Fact]
    public async Task The_service_refuses_to_store_over_long_text_instead_of_cutting_it()
    {
        var svc = new VerifiedAnswerService(null!, null!, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance);
        var act = () => svc.SaveAsync(new VerifiedAnswerDoc { Question = "q", Sql = new string('x', VerifiedAnswerService.MaxSql + 1) }, null);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    // ---------------------------------------------------------------- 8. row count: true total or "at least N (capped)"

    private sealed class FakeExec : SqlExecutionTool
    {
        public FakeExec() : base(null!, null!, null!, null!, null!, null!, null!, null!) { }
        public int Rows { get; set; }
        public string? Total { get; set; }
        public override Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context) =>
            Task.FromResult<object>(new RichAgentResult
            {
                MainOutput = new SqlGenerationResult
                {
                    QueryResult = new QueryModel
                    {
                        Success = true,
                        Output = new OutputModel
                        {
                            Columns = new ColumnDataModel { Data = new List<ColumnInfo> { new() { Name = "n" } } },
                            Rows = new RowDataModel { Total = Total ?? Rows.ToString(), Data = Enumerable.Range(0, Rows).Select(i => new List<object> { i }).ToList() },
                        },
                    },
                },
            });
    }

    private sealed class RunSvc : VerifiedAnswerService
    {
        public RunSvc(SqlExecutionTool exec) : base(null!, exec, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance) { }
        public override Task<string?> ReadOnlyErrorAsync(string sql, OrchestrationContext context) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task Row_count_is_exact_below_the_cap_and_labelled_at_least_at_the_cap()
    {
        var exec = new FakeExec { Rows = 42 };
        var svc = new RunSvc(exec);
        var small = await svc.RunAsync("SELECT 1", Ctx("postgres"));
        small.RowCount.Should().Be(42);
        small.RowCountCapped.Should().BeFalse();
        small.Rows.Should().HaveCount(20, "the preview shows the first rows only");

        exec.Rows = SqlAgent.PageCap;
        var capped = await svc.RunAsync("SELECT 1", Ctx("postgres"));
        capped.RowCount.Should().Be(SqlAgent.PageCap);
        capped.RowCountCapped.Should().BeTrue();

        exec.Total = "5000";
        var known = await svc.RunAsync("SELECT 1", Ctx("postgres"));
        known.RowCount.Should().Be(5000, "an engine-reported total is the true count");
        known.RowCountCapped.Should().BeFalse();
    }
}
