using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// search_glossary shows what the Glossary tab would: the role needs productGlossaryRead (product access alone is not
/// enough), each product's own access decides on productGlossaryRead, archived/deleted products and the AI suggestion
/// held back for review are never searched, and another company's glossary never appears.
/// search_kpis never reveals how many other tables carry the same KPI.
/// </summary>
public class AgentGlossarySearchAccessTests
{
    private const long Company = 10, Other = 20, Me = 301;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId => Me;
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    /// <summary>Per product, which permission keys its access opens; records every check asked.</summary>
    private sealed class Gate : IResourceAccessEvaluator
    {
        public readonly Dictionary<long, HashSet<string>> Product = new();
        public readonly List<(long Id, string Key)> Asked = new();
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        {
            Asked.Add((productId, permissionKey));
            return Task.FromResult(Product.TryGetValue(productId, out var keys) && keys.Contains(permissionKey));
        }
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i, _ => (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool>()));
    }

    private sealed class Tools : AgentToolService
    {
        public EverythingResults Found = new();
        public Tools(AppDbContext db, IServiceProvider sp, Gate gate) : base(db, gate, sp, new Ctx()) { }
        protected override Task<EverythingResults> SearchAsync(string query, CancellationToken ct) => Task.FromResult(Found);
        protected override Task<bool> KpiTableAllowedAsync(string tableKey, ClaimsPrincipal user, CancellationToken ct) => Task.FromResult(tableKey == "T1");
    }

    private static ClaimsPrincipal Role(params string[] scopes) => new(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test"));

    private static readonly ClaimsPrincipal ProductsOnly = Role("products:productsList", "products:productDetailsRead");
    private static readonly ClaimsPrincipal GlossaryReader = Role("products:productsList", "products:productDetailsRead", "products:productGlossaryRead");

    private sealed record World(Tools Tools, Gate Gate, long Open, long Restricted, long Archived, long Deleted, long Suggested, long Theirs);

    private static async Task<World> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        ProductDB P(long company, string name, string status, string glossary) =>
            new() { CompanyId = company, Name = name, Kit = "asset", Status = status, OwnerId = 1, Glossary = glossary };
        var open = P(Company, "factory-test open", "active", "Revenue: open definition");
        var restricted = P(Company, "factory-test restricted", "active", "Revenue: restricted definition");
        var archived = P(Company, "factory-test archived", "archived", "Revenue: archived definition");
        var deleted = P(Company, "factory-test deleted", "deleted", "Revenue: deleted definition");
        var suggested = P(Company, "factory-test suggested", "active", "Margin: published definition");
        suggested.GlossaryGovernance = new GlossaryGovernance { Suggestion = new GlossarySuggestion { Content = "Revenue: held-back AI suggestion", At = DateTime.UtcNow } };
        var theirs = P(Other, "factory-test theirs", "active", "Revenue: another company's definition");
        db.Products.AddRange(open, restricted, archived, deleted, suggested, theirs);
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Me);

        var gate = new Gate();
        var all = new HashSet<string> { "productsList", "productDetailsRead", "productGlossaryRead" };
        foreach (var p in new[] { open, archived, deleted, suggested, theirs }) gate.Product[p.Id] = all;
        // findable and its details readable, but its glossary is not opened to this role
        gate.Product[restricted.Id] = new HashSet<string> { "productsList", "productDetailsRead" };

        var tools = new Tools(db, sp, gate);
        tools.Found.Terms = new List<string> { "revenue" };
        tools.Found.Groups = new()
        {
            ("products", "Products", new[] { open, restricted, archived, deleted, suggested, theirs }
                .Select(p => new EverythingHit { Kind = "product", Id = p.Id.ToString(), Name = p.Name }).ToList()),
            ("kpis", "KPIs", new List<EverythingHit>
            {
                new() { Kind = "kpi", Id = "T1", Name = "Net revenue", Snippet = "sales after returns", Subtitle = "KPI · sales (+2 more tables)" },
            }),
        };
        return new World(tools, gate, open.Id, restricted.Id, archived.Id, deleted.Id, suggested.Id, theirs.Id);
    }

    private static Task<AgentToolOutcome> Search(World w, ClaimsPrincipal who) =>
        w.Tools.CallAsync("search_glossary", JsonSerializer.SerializeToElement(new { query = "revenue" }), who, default);

    [Fact]
    public async Task A_role_with_product_access_but_not_glossary_read_is_refused_and_nothing_is_read()
    {
        var w = await MakeAsync();
        var r = await Search(w, ProductsOnly);
        r.Ok.Should().BeFalse();
        r.Code.Should().Be("not_permitted");
        r.Result.Should().Be("denied");
        r.Message.Should().Contain("productGlossaryRead");
        w.Gate.Asked.Should().BeEmpty("the role is refused before any product is looked at");
    }

    [Fact]
    public async Task A_glossary_reader_sees_only_glossaries_the_glossary_tab_would_show()
    {
        var w = await MakeAsync();
        var r = await Search(w, GlossaryReader);
        r.Ok.Should().BeTrue();
        var text = JsonSerializer.Serialize(r.Value);
        text.Should().Contain("open definition").And.Contain($"\"productId\":{w.Open}");
        // product access without productGlossaryRead on that product
        text.Should().NotContain("restricted definition").And.NotContain($"\"productId\":{w.Restricted}");
        // not live products
        text.Should().NotContain("archived definition").And.NotContain("deleted definition");
        // the AI regeneration held back for review is not the glossary
        text.Should().NotContain("held-back AI suggestion").And.NotContain($"\"productId\":{w.Suggested}");
        r.Detail.Should().Be("code=ok · hits 1");
    }

    [Fact]
    public async Task Each_product_is_checked_on_the_glossary_permission_not_on_product_listing()
    {
        var w = await MakeAsync();
        await Search(w, GlossaryReader);
        w.Gate.Asked.Should().NotBeEmpty();
        w.Gate.Asked.Select(x => x.Key).Distinct().Should().BeEquivalentTo(new[] { "productGlossaryRead" });
    }

    [Fact]
    public async Task Another_companys_glossary_never_appears_even_when_its_access_would_open()
    {
        var w = await MakeAsync();
        var r = await Search(w, GlossaryReader);
        var text = JsonSerializer.Serialize(r.Value);
        text.Should().NotContain("another company's definition").And.NotContain($"\"productId\":{w.Theirs}");
        w.Gate.Asked.Should().NotContain(x => x.Id == w.Theirs, "another company's product is never even evaluated");
    }

    [Fact]
    public void The_tools_panel_names_the_glossary_permission() =>
        AgentToolCatalogue.Unavailable("search_glossary", new Dictionary<string, List<string>> { ["products"] = new() { "productsList", "productDetailsRead" } })
            .Should().Be("the agent's role does not include productGlossaryRead");

    [Fact]
    public async Task Kpi_search_does_not_reveal_how_many_other_tables_carry_the_kpi()
    {
        var w = await MakeAsync();
        var r = await w.Tools.CallAsync("search_kpis", JsonSerializer.SerializeToElement(new { query = "revenue" }), Role("repositories:repositoryDetailsRead"), default);
        r.Ok.Should().BeTrue();
        var text = JsonSerializer.Serialize(r.Value);
        text.Should().Contain("\"table\":\"sales\"").And.NotContain("more table");
    }
}
