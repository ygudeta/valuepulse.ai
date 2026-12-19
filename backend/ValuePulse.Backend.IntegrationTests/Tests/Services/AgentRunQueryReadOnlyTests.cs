using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// run_query takes the read-only path verified answers use: the lexical guard for the product's platform, refusal for a
/// platform with no read-only run, then the strict sqlglot parse in that platform's dialect (refused when the checker is
/// down), and only then a read-only run at the source. The checker here is the real SqlGlotClient over a fake HTTP
/// handler, and the source is a fake that records what it was asked to run.
/// </summary>
public class AgentRunQueryReadOnlyTests
{
    private const long Company = 10, Tempo = 113; // own rate allowance: the limiter is shared across test classes running in parallel

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Tempo;
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    private sealed class Allow : IResourceAccessEvaluator
    {
        public bool Products = true;
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Products);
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

    /// <summary>The product's source: answers its platform and records every statement it was asked to run.</summary>
    public class Source : DispatchProxy
    {
        public string? Platform = "postgres";
        public List<string> Ran { get; } = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case nameof(IOntologyGraphExplorerService.GetProductPlatformAsync):
                    return Task.FromResult(Platform!);
                case nameof(IOntologyGraphExplorerService.RunReadOnlyAsync):
                    Ran.Add((string)args![1]!);
                    var budget = (AgentQueryBudget)args[2]!;
                    budget.Start(new[] { "id" });
                    budget.Add(new List<object?> { 1 });
                    return Task.CompletedTask;
                default:
                    throw new NotSupportedException(method?.Name);
            }
        }
    }

    /// <summary>The sqlglot service: says read-only or not, fails with 500, or can't be reached; records each check.</summary>
    private sealed class Checker : HttpMessageHandler
    {
        public string Mode = "read-only"; // read-only, not-read-only, error, down
        public List<(string Sql, string Dialect)> Checked { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            Checked.Add((body.GetProperty("sql").GetString()!, body.GetProperty("dialect").GetString()!));
            return Mode switch
            {
                "down" => throw new HttpRequestException("connection refused"),
                "error" => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("boom") },
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{{\"is_read_only\": {(Mode == "read-only" ? "true" : "false")}, \"message\": \"\"}}", Encoding.UTF8, "application/json"),
                },
            };
        }
    }

    private sealed class Tools : AgentToolService
    {
        public Tools(AppDbContext db, IResourceAccessEvaluator access, IServiceProvider sp, ICurrentUserContext me) : base(db, access, sp, me) { }
        protected override Task<McpWidgetSql.Scope> ScopeAsync(long productId, bool manager, CancellationToken ct) =>
            Task.FromResult(new McpWidgetSql.Scope(new[] { "db.public.sales" }, true, new[] { "id", "region" }));
        protected override Task<List<string>> OwnersOnlyAsync(long productId, bool manager) => Task.FromResult(new List<string>());
    }

    private sealed record Rig(Tools Tools, Source Source, Checker Checker, Allow Access, long Product);

    private static async Task<Rig> MakeAsync(string? platform = "postgres", bool withChecker = true)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var source = DispatchProxy.Create<IOntologyGraphExplorerService, Source>();
        var proxy = (Source)(object)source;
        proxy.Platform = platform;
        services.AddSingleton(source);
        var checker = new Checker();
        if (withChecker)
            services.AddSingleton(new SqlGlotClient(new HttpClient(checker) { BaseAddress = new Uri("http://sqlglot.test") }, NullLogger<SqlGlotClient>.Instance));
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var product = new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = 1 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Tempo);
        var access = new Allow();
        return new Rig(new Tools(db, access, sp, new Ctx()), proxy, checker, access, product.Id);
    }

    private static readonly ClaimsPrincipal Agent = new(new ClaimsIdentity(new[] { new Claim("scope", "products:productQuery") }, "test"));

    private static Task<AgentToolOutcome> Run(Rig rig, string sql, ClaimsPrincipal? who = null) =>
        rig.Tools.CallAsync("run_query", JsonSerializer.SerializeToElement(new { product_id = rig.Product, sql }), who ?? Agent, default);

    [Theory]
    [InlineData("postgres", "INSERT INTO sales (id) VALUES (1)")]
    [InlineData("postgres", "UPDATE sales SET region = 'x'")]
    [InlineData("postgres", "SELECT id FROM sales; DELETE FROM sales")]
    [InlineData("postgres", "SELECT id FROM sales /* ; */ ; SELECT 2")]
    [InlineData("postgres", "SELECT pg_sleep(10)")]
    [InlineData("postgres", "SELECT set_config('statement_timeout', '0', false)")]
    [InlineData("postgres", "SELECT nextval('sales_id_seq')")]
    [InlineData("postgres", "SELECT id FROM sales FOR UPDATE")]
    [InlineData("postgres", "WITH d AS (DELETE FROM sales RETURNING id) SELECT id FROM d")]
    [InlineData("snowflake", "SELECT SYSTEM$CANCEL_ALL_QUERIES(1)")]
    [InlineData("snowflake", "SELECT system$wait(10)")]
    [InlineData("mssql", "SELECT NEXT VALUE FOR dbo.seq")]
    [InlineData("databricks", "SELECT main.default.send_mail(id) FROM sales")]
    public async Task Writes_multiple_statements_and_side_effect_functions_are_refused_and_never_run(string platform, string sql)
    {
        var rig = await MakeAsync(platform);
        var r = await Run(rig, sql);
        (r.Code, r.Result).Should().Be(("write_not_allowed", "denied"));
        r.Message.Should().Contain("Nothing was run");
        r.Message.Should().StartWith("Only one read-only SELECT is allowed");
        rig.Source.Ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData("down")]
    [InlineData("error")]
    public async Task When_the_strict_checker_is_unavailable_the_query_is_refused(string mode)
    {
        var rig = await MakeAsync();
        rig.Checker.Mode = mode;
        var r = await Run(rig, "SELECT id FROM sales");
        (r.Ok, r.Code).Should().Be((false, "unavailable"));
        r.Message.Should().Contain("couldn't be checked").And.Contain("wasn't run");
        rig.Checker.Checked.Should().ContainSingle();
        rig.Source.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_strict_checker_on_the_server_the_query_is_refused()
    {
        var rig = await MakeAsync(withChecker: false);
        var r = await Run(rig, "SELECT id FROM sales");
        (r.Ok, r.Code).Should().Be((false, "unavailable"));
        rig.Source.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task What_the_strict_parse_says_is_not_read_only_is_refused()
    {
        var rig = await MakeAsync();
        rig.Checker.Mode = "not-read-only";
        var r = await Run(rig, "SELECT id FROM sales");
        (r.Code, r.Result).Should().Be(("write_not_allowed", "denied"));
        rig.Source.Ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData(null)]
    public async Task A_source_with_no_read_only_run_is_refused_before_the_checker_is_asked(string? platform)
    {
        var rig = await MakeAsync(platform);
        var r = await Run(rig, "SELECT id FROM sales");
        (r.Code, r.Result).Should().Be(("not_permitted", "denied"));
        r.Message.Should().Contain("no read-only run");
        rig.Checker.Checked.Should().BeEmpty();
        rig.Source.Ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData("postgres", "postgres")]
    [InlineData("mysql", "mysql")]
    [InlineData("mssql", "tsql")]
    [InlineData("oracledb", "oracle")]
    [InlineData("snowflake", "snowflake")]
    [InlineData("bigquery", "bigquery")]
    [InlineData("databricks", "databricks")]
    public async Task A_read_is_checked_in_the_platforms_own_dialect_and_then_run(string platform, string dialect)
    {
        var rig = await MakeAsync(platform);
        var r = await Run(rig, "SELECT id, region FROM sales WHERE region = 'north';");
        r.Ok.Should().BeTrue(r.Message);
        rig.Checker.Checked.Should().ContainSingle().Which.Should().Be(("SELECT id, region FROM sales WHERE region = 'north'", dialect));
        rig.Source.Ran.Should().ContainSingle();
        JsonSerializer.SerializeToElement(r.Value).GetProperty("rowCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task The_per_tool_permission_check_still_comes_first()
    {
        var rig = await MakeAsync();
        rig.Access.Products = false;
        var r = await Run(rig, "SELECT id FROM sales");
        r.Code.Should().Be("not_permitted");
        rig.Checker.Checked.Should().BeEmpty();
        rig.Source.Ran.Should().BeEmpty();
    }

    [Fact]
    public void The_source_runs_the_query_as_a_read_only_run()
    {
        var request = OntologyGraphExplorerService.ReadOnlyRequest("SELECT 1", "postgres", 201);
        request.ReadOnlyTransaction.Should().BeTrue();
        (request.Input, request.Dialect, request.Limit).Should().Be(("SELECT 1", "postgres", 201));
    }

    [Fact]
    public void The_source_run_refuses_platforms_without_a_read_only_run_and_never_uses_an_engine()
    {
        // the run itself fails closed too (read from the code: the explorer needs a database and graph to construct)
        var code = File.ReadAllText(Code("Service", "OntologyGraphExplorerService.cs"));
        var run = code[code.IndexOf("public async Task RunReadOnlyAsync(", StringComparison.Ordinal)..];
        run = run[..run.IndexOf("private async Task<QueryModel> ExecuteRawSqlAsync", StringComparison.Ordinal)];
        run.Should().Contain("ReadOnlyExecution.RefusalFor(connection.PlatformName) != null");
        run.Should().Contain("ReadOnlyRequest(sql,").And.Contain("readOnly: true");
        run.Should().NotContain("EngineKey");
    }

    private static string Code(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "ValuePulse.Backend"))) dir = dir.Parent;
        return Path.Combine(new[] { dir!.FullName, "ValuePulse.Backend" }.Concat(parts).ToArray());
    }
}
