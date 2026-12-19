using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// run_query end to end up to the data source: the caps (200 rows, 256 KB), what the guard lets through for people who
/// may not see everything, owners-only columns, and that nothing reaches the source when a call is refused. The graph
/// database is replaced by a fixed scope and the data source by a fake that records what it was asked to run.
/// </summary>
public class AgentToolsQueryTests
{
    private const long Company = 10, Tempo = 110; // own rate allowance: the limiter is shared across test classes running in parallel

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Tempo;
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    private sealed class Allow : IResourceAccessEvaluator
    {
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i, _ => (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool>()));
    }

    /// <summary>
    /// The data source: offers the rows it is given to the budget one by one, as a streaming source does, stops when the
    /// budget says so, and remembers every statement it was asked to run and how many rows it produced.
    /// </summary>
    public class Source : DispatchProxy
    {
        public List<string> Ran { get; } = new();
        public int Rows = 0, Width = 1, Produced;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IOntologyGraphExplorerService.RunReadOnlyAsync)) throw new NotSupportedException(method?.Name);
            Ran.Add((string)args![1]!);
            var budget = (AgentQueryBudget)args[2]!;
            budget.Start(new[] { "id", "note" });
            for (var i = 0; i < Rows && !budget.Done; i++)
            {
                Produced++;
                budget.Add(new List<object?> { i, new string('x', Width) });
            }
            return Task.CompletedTask;
        }
    }

    private sealed class Tools : AgentToolService
    {
        public Tools(AppDbContext db, IServiceProvider sp, ICurrentUserContext me) : base(db, new Allow(), sp, me) { }
        public bool SeesEverything;
        public List<string> Hidden = new();
        protected override Task<McpWidgetSql.Scope> ScopeAsync(long productId, bool manager, CancellationToken ct) =>
            Task.FromResult(new McpWidgetSql.Scope(new[] { "db.public.sales" }, SeesEverything, new[] { "id", "region", "salary" }));
        protected override Task<List<string>> OwnersOnlyAsync(long productId, bool manager) => Task.FromResult(Hidden);
        protected override Task<string?> ProductPlatformAsync(long productId, CancellationToken ct) => Task.FromResult<string?>("postgres");
        protected override Task<bool> StrictReadOnlyAsync(string sql, string dialect, CancellationToken ct) => Task.FromResult(true);
    }

    private static async Task<(Tools Tools, Source Source, long Product)> MakeAsync(int rows, int width = 1)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var source = DispatchProxy.Create<IOntologyGraphExplorerService, Source>();
        var proxy = (Source)(object)source;
        proxy.Rows = rows; proxy.Width = width;
        services.AddSingleton(source);
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var product = new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = 1 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Tempo);
        return (new Tools(db, sp, new Ctx()), proxy, product.Id);
    }

    private static readonly ClaimsPrincipal Agent = new(new ClaimsIdentity(new[] { new Claim("scope", "products:productQuery") }, "test"));

    private static Task<AgentToolOutcome> Run(Tools t, long product, string sql) =>
        t.CallAsync("run_query", JsonSerializer.SerializeToElement(new { product_id = product, sql }), Agent, default);

    [Fact]
    public async Task A_query_over_a_large_table_returns_200_rows_and_says_it_was_cut()
    {
        var (tools, source, product) = await MakeAsync(rows: 5000);
        var r = await Run(tools, product, "SELECT id, region FROM sales");
        r.Ok.Should().BeTrue();
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("rowCount").GetInt32().Should().Be(200);
        json.GetProperty("rows").GetArrayLength().Should().Be(200);
        json.GetProperty("truncated").GetBoolean().Should().BeTrue();
        json.GetProperty("note").GetString().Should().Contain("cut").And.Contain("200");
        r.Detail.Should().Be($"code=ok · product {product} · rows 200 · truncated yes");
        source.Ran.Should().ContainSingle();
    }

    [Fact]
    public async Task A_short_result_is_returned_whole_and_not_marked_cut()
    {
        var (tools, _, product) = await MakeAsync(rows: 7);
        var r = await Run(tools, product, "select id from sales;");
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("rowCount").GetInt32().Should().Be(7);
        json.GetProperty("truncated").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task The_answer_is_capped_at_256_KB_even_under_200_rows()
    {
        var (tools, _, product) = await MakeAsync(rows: 150, width: 3000); // about 450 KB
        var r = await Run(tools, product, "SELECT id, region FROM sales");
        r.Ok.Should().BeTrue();
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("truncated").GetBoolean().Should().BeTrue();
        json.GetProperty("rowCount").GetInt32().Should().BeLessThan(150).And.BeGreaterThan(0);
        json.GetProperty("note").GetString().Should().Contain("256 KB");
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxBytes);
    }

    [Theory]
    [InlineData("SELECT * FROM sales")]
    [InlineData("select s.* from sales s")]
    public async Task Select_star_is_refused_for_a_caller_who_may_not_see_every_column(string sql)
    {
        var (tools, source, product) = await MakeAsync(rows: 5);
        var r = await Run(tools, product, sql);
        (r.Code, r.Result).Should().Be(("invalid_query", "failed"));
        r.Message.Should().Contain("List the columns");
        source.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task A_column_only_owners_may_see_is_refused_before_anything_runs()
    {
        var (tools, source, product) = await MakeAsync(rows: 5);
        tools.Hidden = new() { "salary" };
        var r = await Run(tools, product, "SELECT region, salary FROM sales");
        (r.Code, r.Result).Should().Be(("not_permitted", "denied"));
        r.Message.Should().NotContain("salary").And.Contain("owners");
        source.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task A_table_outside_the_product_is_refused_and_the_readable_tables_are_named()
    {
        var (tools, source, product) = await MakeAsync(rows: 5);
        var r = await Run(tools, product, "SELECT id FROM payroll");
        r.Code.Should().Be("invalid_query");
        r.Message.Should().Contain("Tables you can read: db.public.sales").And.Contain("Nothing was run");
        source.Ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData("SELECT id FROM sales; DROP TABLE sales")]
    [InlineData("SELECT id INTO copy FROM sales")]
    [InlineData("SELECT pg_sleep(10)")]
    [InlineData("SELECT id FROM sales -- and more")]
    public async Task Other_tricks_never_reach_the_data_source(string sql)
    {
        var (tools, source, product) = await MakeAsync(rows: 5);
        var r = await Run(tools, product, sql);
        r.Ok.Should().BeFalse();
        r.Code.Should().BeOneOf("write_not_allowed", "invalid_query");
        source.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task A_person_who_may_see_everything_can_use_select_star_within_the_caps()
    {
        var (tools, _, product) = await MakeAsync(rows: 3);
        tools.SeesEverything = true;
        (await Run(tools, product, "SELECT * FROM sales")).Ok.Should().BeTrue();
    }
}
