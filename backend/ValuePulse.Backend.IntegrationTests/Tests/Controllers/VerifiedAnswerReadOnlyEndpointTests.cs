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
/// /pulseiq/verified (A5, security): SQL that is not one read-only query gets a 400 before anything runs or is stored, even
/// for a data owner, and a stored entry that fails the check is never run again on Re-check (it goes to Needs review).
/// </summary>
public class VerifiedAnswerReadOnlyEndpointTests
{
    private const long Co = 7, Me = 2, Product = 100;

    public class AllowAll : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Task.FromResult(true);
    }

    private sealed class Owner : ICurrentUserContext
    {
        public long UserId => Me;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    private sealed class Spy : VerifiedAnswerService
    {
        public Spy() : base(null!, null!, null!, null!, null!, null!) { }
        public List<VerifiedAnswerDoc> Docs { get; } = new();
        public List<string> Calls { get; } = new();

        public override Task<List<VerifiedAnswerDoc>> ListAsync(long companyId, long productId) =>
            Task.FromResult(Docs.Where(d => d.CompanyId == companyId && d.ProductId == productId).ToList());
        public override async Task<VerifiedAnswerDoc?> GetAsync(long companyId, long productId, string key) =>
            (await ListAsync(companyId, productId)).FirstOrDefault(d => d.Key == key);
        public override Task<VerifiedAnswerDoc> SaveAsync(VerifiedAnswerDoc doc, IEnumerable<string>? tables)
        { Calls.Add("save"); doc.Key ??= "new"; Docs.Add(doc); return Task.FromResult(doc); }
        public override Task SetStatusAsync(string key, string status, string? note)
        { Calls.Add("status:" + status); var d = Docs.FirstOrDefault(x => x.Key == key); if (d != null) d.Status = status; return Task.CompletedTask; }
        public override Task NeedsReviewAsync(VerifiedAnswerDoc v, string? note) => SetStatusAsync(v.Key!, "needs_review", note);
        public override Task<Valuepulse.Backend.Agents.Pipeline.OrchestrationContext> ContextAsync(long companyId, long productId, long userId)
        { Calls.Add("context"); return Task.FromResult<Valuepulse.Backend.Agents.Pipeline.OrchestrationContext>(null!); }
        public override Task<VerifiedRun> RunAsync(string sql, Valuepulse.Backend.Agents.Pipeline.OrchestrationContext context)
        { Calls.Add("run"); return Task.FromResult(new VerifiedRun { Ok = true }); }
        public override Task<List<string>> TablesAsync(string sql, string? platform) => Task.FromResult(new List<string>());
    }

    private static (PulseIqController C, AppDbContext Db) Make()
    {
        var access = DispatchProxy.Create<IResourceAccessEvaluator, AllowAll>();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new ProductDB { Id = Product, CompanyId = Co, OwnerId = Me, Name = "Superhero", Kit = "asset", Status = "active" });
        db.SaveChanges();
        return (new PulseIqController(null!, new Owner(), access), db);
    }

    private static PulseIqController.VerifiedBody Body(string sql) => new() { ProductId = Product, Question = "How many heroes?", Sql = sql };

    private static string Message(ActionResult r) =>
        System.Text.Json.JsonSerializer.Serialize(r.Should().BeOfType<BadRequestObjectResult>().Which.Value);

    [Theory]
    [InlineData("SELECT 1; /**/DELETE/**/ FROM x")]
    [InlineData("select pg_/**/sleep(5)")]
    [InlineData("SELECT 1 -- \n; drop table t")]
    [InlineData("SELECT '--', pg_sleep(5)")]
    [InlineData("SELECT 1; SELECT 2")]
    public async Task Create_update_and_preview_refuse_unsafe_sql_with_400_before_running_or_saving(string sql)
    {
        var (c, db) = Make();
        var spy = new Spy();
        spy.Docs.Add(new VerifiedAnswerDoc { Key = "k1", CompanyId = Co, ProductId = Product, Question = "q", Sql = "select 1" });

        Message(await c.VerifiedCreate(Body(sql), db, spy)).Should().Contain("Only read-only SELECT queries can be verified");
        Message(await c.VerifiedUpdate("k1", Body(sql), db, spy)).Should().Contain("Only read-only SELECT queries can be verified");
        Message(await c.VerifiedPreview(Body(sql), db, spy)).Should().Contain("Only read-only SELECT queries can be verified");

        spy.Calls.Should().BeEmpty("nothing is run or stored");
        spy.Docs.Should().ContainSingle().Which.Sql.Should().Be("select 1");
    }

    [Theory]
    [InlineData("SELECT count(*) FROM superhero")]
    [InlineData("WITH t AS (SELECT * FROM superhero) SELECT count(*) FROM t;")]
    public async Task A_plain_select_or_cte_is_run_then_saved(string sql)
    {
        var (c, db) = Make();
        var spy = new Spy();

        (await c.VerifiedCreate(Body(sql), db, spy)).Should().BeOfType<OkObjectResult>();

        spy.Calls.Should().Equal("context", "run", "save");
        spy.Docs.Should().ContainSingle().Which.Sql.Should().Be(sql);
    }

    [Fact]
    public async Task Recheck_never_runs_a_stored_entry_that_fails_the_check_and_sends_it_to_needs_review()
    {
        var (c, db) = Make();
        var spy = new Spy();
        spy.Docs.Add(new VerifiedAnswerDoc { Key = "bad", CompanyId = Co, ProductId = Product, Question = "q", Sql = "SELECT 1; DELETE FROM superhero", Status = "verified" });

        Message(await c.VerifiedRecheck("bad", Product, db, spy)).Should().Contain("one statement");

        spy.Calls.Should().Equal("status:needs_review");
        spy.Docs.Single().Status.Should().Be("needs_review");
    }
}
