using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// search_glossary, search_kpis, list_dashboard_tiles and get_tile_data: allowed, denied and another company's
/// resource. The search index and the graph store are replaced by fixed answers; the permission check is switchable.
/// </summary>
public class AgentToolsSearchTests
{
    private const long Company = 10, Other = 20, Tempo = 111; // own rate allowance: the limiter is shared across test classes running in parallel

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Tempo;
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    private sealed class Gate : IResourceAccessEvaluator
    {
        public bool Allowed = true;
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allowed);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i, _ => (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool>()));
    }

    private sealed class Tools : AgentToolService
    {
        public EverythingResults Found = new();
        public Models.Graph.BoardVertex? Board;
        public Tools(AppDbContext db, IServiceProvider sp, Gate gate) : base(db, gate, sp, new Ctx()) { }
        public HashSet<string> AllowedTables = new() { "T1" };
        protected override Task<bool> KpiTableAllowedAsync(string tableKey, ClaimsPrincipal user, CancellationToken ct) => Task.FromResult(AllowedTables.Contains(tableKey));
        public bool Boom;
        protected override Task<EverythingResults> SearchAsync(string query, CancellationToken ct) => Boom ? throw new InvalidOperationException("boom") : Task.FromResult(Found);
        protected override Task<Models.Graph.BoardVertex?> LoadBoardAsync(string key) => Task.FromResult(Board);
    }

    private static readonly ClaimsPrincipal Agent = new(new ClaimsIdentity(new[] { new Claim("scope", "products:productGlossaryRead"), new Claim("scope", "repositories:repositoryDetailsRead") }, "test"));
    private static readonly ClaimsPrincipal NoScopes = new(new ClaimsIdentity(new Claim[0], "test"));

    private static async Task<(Tools Tools, Gate Gate, long Mine, long Theirs)> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var mine = new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = 1, Glossary = "Net revenue: sales after returns\nChurn: customers lost in a month" };
        var theirs = new ProductDB { CompanyId = Other, Name = "factory-test other", Kit = "asset", Status = "active", OwnerId = 1, Glossary = "Net revenue: their secret definition" };
        db.Products.AddRange(mine, theirs);
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Tempo);
        var gate = new Gate();
        var tools = new Tools(db, sp, gate);
        tools.Found.Terms = new List<string> { "revenue" };
        tools.Found.Groups = new()
        {
            ("products", "Products", new List<EverythingHit>
            {
                new() { Kind = "product", Id = mine.Id.ToString(), Name = mine.Name },
                new() { Kind = "product", Id = theirs.Id.ToString(), Name = theirs.Name },
            }),
            ("kpis", "KPIs", new List<EverythingHit>
            {
                new() { Kind = "kpi", Id = "T1", Name = "Net revenue", Snippet = "sales after returns", Subtitle = "sales" },
            }),
        };
        return (tools, gate, mine.Id, theirs.Id);
    }

    private static Task<AgentToolOutcome> Call(Tools t, string tool, object args) =>
        t.CallAsync(tool, JsonSerializer.SerializeToElement(args), Agent, default);

    [Fact]
    public async Task Glossary_search_returns_matching_lines_of_this_company_only()
    {
        var (tools, _, mine, theirs) = await MakeAsync();
        var r = await Call(tools, "search_glossary", new { query = "revenue" });
        r.Ok.Should().BeTrue();
        var text = JsonSerializer.Serialize(r.Value);
        text.Should().Contain("sales after returns").And.NotContain("secret definition").And.NotContain("Churn");
        text.Should().Contain($"\"productId\":{mine}").And.NotContain($"\"productId\":{theirs}");
    }

    [Fact]
    public async Task Glossary_search_with_a_one_letter_query_is_refused_as_invalid()
    {
        var (tools, _, _, _) = await MakeAsync();
        var r = await Call(tools, "search_glossary", new { query = "a" });
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("invalid_input");
    }

    [Fact]
    public async Task Kpi_search_returns_the_definition_and_does_not_fail_when_formulas_are_unavailable()
    {
        var (tools, _, _, _) = await MakeAsync();
        var r = await Call(tools, "search_kpis", new { query = "revenue" });
        r.Ok.Should().BeTrue();
        JsonSerializer.Serialize(r.Value).Should().Contain("Net revenue").And.Contain("sales after returns");
        r.Detail.Should().Be("code=ok · hits 1");
    }

    [Theory]
    [InlineData("search_glossary")]
    [InlineData("search_kpis")]
    public async Task Search_tools_are_refused_without_the_role_scope(string tool)
    {
        var (tools, _, _, _) = await MakeAsync();
        var r = await tools.CallAsync(tool, JsonSerializer.SerializeToElement(new { query = "revenue" }), NoScopes, default);
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("not_permitted");
        r.Result.Should().Be("denied");
    }

    [Fact]
    public async Task Kpi_search_leaves_out_tables_of_another_company_or_not_readable()
    {
        var (tools, _, _, _) = await MakeAsync();
        tools.AllowedTables.Clear();
        var r = await Call(tools, "search_kpis", new { query = "revenue" });
        r.Ok.Should().BeTrue();
        JsonSerializer.Serialize(r.Value).Should().NotContain("Net revenue");
        r.Detail.Should().Be("code=ok · hits 0");
    }

    [Fact]
    public async Task An_unexpected_failure_comes_back_as_a_coded_failed_outcome()
    {
        var (tools, _, _, _) = await MakeAsync();
        tools.Boom = true;
        var r = await Call(tools, "search_glossary", new { query = "revenue" });
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("failed");
        r.Result.Should().Be("failed");
        r.Message.Should().NotContain("boom");
    }

    [Fact]
    public async Task Dashboard_tiles_are_listed_for_a_permitted_dashboard()
    {
        var (tools, _, _, _) = await MakeAsync();
        tools.Board = new Models.Graph.BoardVertex
        {
            Key = "b1", CompanyId = Company, Name = "factory-test board",
            Widgets = new List<WidgetCommon> { new WidgetKpi { Id = "w1", Name = "Revenue", Type = "kpi" } },
        };
        var r = await Call(tools, "list_dashboard_tiles", new { dashboard_id = "b1" });
        r.Ok.Should().BeTrue();
        JsonSerializer.Serialize(r.Value).Should().Contain("w1").And.Contain("Revenue");
    }

    [Fact]
    public async Task Dashboard_tiles_are_refused_when_the_role_cannot_view_the_dashboard()
    {
        var (tools, gate, _, _) = await MakeAsync();
        tools.Board = new Models.Graph.BoardVertex { Key = "b1", CompanyId = Company, Name = "factory-test private", Widgets = new() };
        gate.Allowed = false;
        var r = await Call(tools, "list_dashboard_tiles", new { dashboard_id = "b1" });
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("not_permitted");
        r.Result.Should().Be("denied");
    }

    [Fact]
    public async Task Another_companys_dashboard_answers_not_found_and_is_never_listed()
    {
        var (tools, _, _, _) = await MakeAsync();
        tools.Board = new Models.Graph.BoardVertex { Key = "b9", CompanyId = Other, Name = "factory-test theirs", Widgets = new() };
        var r = await Call(tools, "list_dashboard_tiles", new { dashboard_id = "b9" });
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task A_missing_dashboard_answers_not_found_and_tile_data_refuses_the_same_way()
    {
        var (tools, _, _, _) = await MakeAsync();
        var r = await Call(tools, "get_tile_data", new { dashboard_id = "nope", tile_id = "w1" });
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task Tile_data_is_refused_when_the_dashboard_is_not_permitted()
    {
        var (tools, gate, _, _) = await MakeAsync();
        tools.Board = new Models.Graph.BoardVertex { Key = "b1", CompanyId = Company, Name = "factory-test private", Widgets = new() };
        gate.Allowed = false;
        var r = await Call(tools, "get_tile_data", new { dashboard_id = "b1", tile_id = "w1" });
        r.Code.Should().Be("not_permitted");
    }
}
