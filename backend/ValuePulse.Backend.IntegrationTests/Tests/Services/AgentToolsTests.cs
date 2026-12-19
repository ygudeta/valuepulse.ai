using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The cross-module agent tools: the catalogue (one list for MCP and REST, no delete tool), and per tool the allowed,
/// denied and cross-company answers with their reason codes, the caps, the audit detail and the rate limit. Real services
/// on an in-memory database; the tools that read the graph database or run SQL are covered for their refusals here and
/// end to end on an app slot.
/// </summary>
public class AgentToolsTests
{
    private const long Company = 10, OtherCompany = 20, Tempo = 100, Mate = 101, Bea = 13, Stranger = 200;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; set; } = Tempo;
        public long CompanyId { get; set; } = Company;
        public long RoleId => 2;
    }

    /// <summary>A product-permission evaluator whose answer the test decides.</summary>
    private sealed class Access : IResourceAccessEvaluator
    {
        public bool Allow = true;
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Allow);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i, _ => (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool>()));
    }

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public Ctx Me = new();
        public Access Allowed = new();
        public AgentToolService Tools = null!;
        public AgentContentService Content = null!;
        public Guid Member, Outsider, Foreign;
        public long ProductId, ForeignProduct;

        public static ClaimsPrincipal Scopes(params string[] scopes) => new(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test"));
        public ClaimsPrincipal Full => Scopes("workiq:workiqAccess", "workiq:workiqFileCreate", "collabiq:collabAccess", "products:productQuery");

        public Task<AgentToolOutcome> Call(string tool, object? args = null, ClaimsPrincipal? who = null) =>
            Tools.CallAsync(tool, JsonSerializer.SerializeToElement(args ?? new { }), who ?? Full, default);
    }

    private static async Task<Rig> MakeAsync()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
        var sp = services.BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

        db.Roles.Add(new RoleDB { Id = 2, CompanyId = Company, Name = "Agent · Product", Status = "active", Note = "", Scopes = new() });
        db.Roles.Add(new RoleDB { Id = 3, CompanyId = Company, Name = "Business user", Status = "active", Note = "", Scopes = new() });
        db.Users.Add(new UserDB { Id = Tempo, RoleId = 2, CompanyId = Company, Name = "Tempo (AI agent)", Email = "t@factory-test.local", Status = "active", Kind = "service" });
        db.Users.Add(new UserDB { Id = Mate, RoleId = 2, CompanyId = Company, Name = "Mate (AI agent)", Email = "m@factory-test.local", Status = "active", Kind = "service" });
        db.Users.Add(new UserDB { Id = Bea, RoleId = 3, CompanyId = Company, Name = "Bea Business", Email = "b@factory-test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Stranger, RoleId = 2, CompanyId = OtherCompany, Name = "Stranger (AI agent)", Email = "s@factory-test.local", Status = "active", Kind = "service" });

        var member = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "ai-factory", CreatedBy = Bea };
        var outsider = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "board", Private = true, CreatedBy = Bea };
        var foreign = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = OtherCompany, Kind = "channel", Name = "other-company", CreatedBy = Stranger };
        db.CollabChannels.AddRange(member, outsider, foreign);
        db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = member.Id, UserId = Tempo });
        db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = outsider.Id, UserId = Bea });
        db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = foreign.Id, UserId = Stranger });

        var product = new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = Bea, Certification = new() { Status = "certified", Created = new DateTime(2026, 12, 1), Note = "Checked twice" } };
        var foreignProduct = new ProductDB { CompanyId = OtherCompany, Name = "factory-test other", Kit = "asset", Status = "active", OwnerId = Stranger };
        db.Products.AddRange(product, foreignProduct);
        await db.SaveChangesAsync();

        var rig = new Rig { Db = db, Member = member.Id, Outsider = outsider.Id, Foreign = foreign.Id, ProductId = product.Id, ForeignProduct = foreignProduct.Id };
        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WorkIq:LocalRoot"] = Path.Combine(Path.GetTempPath(), "factory-test-agent-tools-" + name),
        }).Build();
        var files = new WorkIqService(db, config, null!, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance));
        var wiki = new WikiService(db, scopes, NullLogger<WikiService>.Instance);
        var chat = new CollabChatService(db, sp.GetRequiredService<IHubContext<CollabHub>>(), files, new CollabChatIndexer(scopes, NullLogger<CollabChatIndexer>.Instance), sp);
        var audit = new AccessEventLog(db, new Microsoft.AspNetCore.Http.HttpContextAccessor(), new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        rig.Content = new AgentContentService(db, files, wiki, chat, audit, rig.Me);

        var tools = new ServiceCollection();
        tools.AddSingleton(files);
        tools.AddSingleton(wiki);
        tools.AddSingleton(chat);
        rig.Tools = new AgentToolService(db, rig.Allowed, tools.BuildServiceProvider(), rig.Me);
        AgentToolService.ResetRate(Tempo);
        AgentToolService.ResetRate(Mate);
        AgentToolService.ResetRate(Stranger);
        return rig;
    }

    // ---- the catalogue ----

    [Fact]
    public void One_catalogue_lists_every_new_tool_with_a_schema_and_no_delete_tool()
    {
        var all = OntologyMcpController.AllTools.ToList();
        foreach (var name in new[] { "search_glossary", "search_kpis", "get_lineage", "get_certification", "run_query", "list_dashboard_tiles", "get_tile_data", "read_document", "list_channels", "post_message" })
        {
            var tool = all.Single(t => t.Name == name);
            tool.Description.Should().NotBeNullOrWhiteSpace();
            tool.Schema["type"]!.GetValue<string>().Should().Be("object");
        }
        all.Select(t => t.Name).Should().OnlyHaveUniqueItems();
        all.Should().NotContain(t => t.Name.StartsWith("delete_") || t.Name.Contains("drop") || t.Name == "run_sql_write");
        AgentToolCatalogue.New.Select(t => t.Name).Should().BeSubsetOf(all.Select(t => t.Name));
    }

    [Fact]
    public void Every_tool_has_a_module_and_the_only_new_write_is_posting()
    {
        foreach (var t in OntologyMcpController.AllTools) AgentToolCatalogue.MetaFor(t.Name).Module.Should().NotBe("Other", t.Name);
        AgentToolCatalogue.New.Where(t => AgentToolCatalogue.MetaFor(t.Name).Write).Select(t => t.Name).Should().Equal("post_message");
    }

    [Fact]
    public void A_role_without_the_permission_sees_the_tool_unavailable_with_the_reason()
    {
        var scopes = new Dictionary<string, List<string>> { ["products"] = new() { "productQuery" } };
        AgentToolCatalogue.Unavailable("run_query", scopes).Should().BeNull();
        AgentToolCatalogue.Unavailable("post_message", scopes).Should().Contain("collabAccess");
        AgentToolCatalogue.Unavailable("search_glossary", scopes).Should().Contain("productGlossaryRead");
        AgentToolCatalogue.Unavailable("search_glossary", null).Should().NotBeNull();
    }

    // ---- CollabIQ: list_channels, post_message ----

    [Fact]
    public async Task List_channels_shows_only_the_channels_the_agent_belongs_to()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("list_channels");
        r.Ok.Should().BeTrue();
        var json = JsonSerializer.Serialize(r.Value);
        json.Should().Contain("ai-factory").And.NotContain("board").And.NotContain("other-company");
    }

    [Fact]
    public async Task List_channels_is_refused_without_collab_access_and_the_reason_is_plain()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("list_channels", who: Rig.Scopes("workiq:workiqAccess"));
        (r.Code, r.Result).Should().Be(("not_permitted", "denied"));
        r.Message.Should().Contain("CollabIQ");
    }

    [Fact]
    public async Task Post_message_to_a_member_channel_is_stored_and_the_audit_detail_holds_no_text()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("post_message", new { channel_id = rig.Member.ToString(), text = "factory-test report: all green" });
        r.Ok.Should().BeTrue();
        r.Detail.Should().StartWith("code=ok").And.NotContain("all green");
        (await rig.Db.CollabMessages.CountAsync(m => m.ChannelId == rig.Member && m.UserId == Tempo)).Should().Be(1);
        AgentActionScope.SafeDetail("mcp.post_message", "mcp", r.Detail).Should().Be(r.Detail);
    }

    [Fact]
    public async Task Post_message_to_a_channel_the_agent_is_not_in_is_refused_and_nothing_is_posted()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("post_message", new { channel_id = rig.Outsider.ToString(), text = "factory-test hello" });
        (r.Code, r.Result).Should().Be(("not_a_member", "denied"));
        (await rig.Db.CollabMessages.CountAsync(m => m.ChannelId == rig.Outsider)).Should().Be(0);
    }

    [Fact]
    public async Task Post_message_to_another_companys_channel_answers_not_found()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("post_message", new { channel_id = rig.Foreign.ToString(), text = "factory-test hello" });
        r.Code.Should().Be("not_found");
        (await rig.Db.CollabMessages.CountAsync(m => m.ChannelId == rig.Foreign)).Should().Be(0);
    }

    [Fact]
    public async Task Post_message_over_4000_characters_is_refused_with_cap_exceeded()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("post_message", new { channel_id = rig.Member.ToString(), text = new string('x', 4001) });
        r.Code.Should().Be("cap_exceeded");
        (await rig.Db.CollabMessages.CountAsync(m => m.ChannelId == rig.Member)).Should().Be(0);
    }

    // ---- WorkIQ: read_document ----

    [Fact]
    public async Task Read_document_returns_the_text_of_a_document_the_agent_created()
    {
        var rig = await MakeAsync();
        var made = await rig.Content.CreateAsync(AgentContentService.Document, new AgentContentInput { Title = "factory-test note", Markdown = "# Heading\n\nQuarterly revenue grew by twelve percent." }, rig.Full, default);
        var r = await rig.Call("read_document", new { id = made.Id });
        r.Ok.Should().BeTrue();
        JsonSerializer.Serialize(r.Value).Should().Contain("Quarterly revenue grew by twelve percent.");
        r.Detail.Should().NotContain("revenue");
    }

    [Fact]
    public async Task Read_document_is_refused_for_a_file_the_agent_cannot_view_and_for_another_company()
    {
        var rig = await MakeAsync();
        var made = await rig.Content.CreateAsync(AgentContentService.Document, new AgentContentInput { Title = "factory-test private", Markdown = "secret plan" }, rig.Full, default);

        rig.Me.UserId = Bea; // a person with no share on the agent's team file
        var denied = await rig.Call("read_document", new { id = made.Id });
        denied.Ok.Should().BeFalse();
        denied.Code.Should().BeOneOf("not_permitted", "not_found");
        JsonSerializer.Serialize(denied).Should().NotContain("secret plan");

        rig.Me.UserId = Stranger; rig.Me.CompanyId = OtherCompany;
        var foreign = await rig.Call("read_document", new { id = made.Id });
        foreign.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task Read_document_needs_workiq_access()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("read_document", new { id = Guid.NewGuid().ToString() }, Rig.Scopes("collabiq:collabAccess"));
        r.Code.Should().Be("not_permitted");
    }

    // ---- products: certification, lineage, queries ----

    [Fact]
    public async Task Get_certification_returns_state_certifier_date_and_notes()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("get_certification", new { product_id = rig.ProductId });
        r.Ok.Should().BeTrue();
        var json = JsonSerializer.Serialize(r.Value);
        json.Should().Contain("\"state\":\"certified\"").And.Contain("Checked twice");
        r.Detail.Should().Be($"code=ok · product {rig.ProductId}");
    }

    [Theory]
    [InlineData("get_certification")]
    [InlineData("get_lineage")]
    [InlineData("run_query")]
    public async Task Product_tools_are_refused_when_the_role_cannot_use_the_product_and_say_why(string tool)
    {
        var rig = await MakeAsync();
        rig.Allowed.Allow = false;
        var r = await rig.Call(tool, new { product_id = rig.ProductId, sql = "select 1" });
        (r.Code, r.Result).Should().Be(("not_permitted", "denied"));
        r.Message.Should().Contain($"product {rig.ProductId}").And.Contain("cannot");
    }

    [Theory]
    [InlineData("get_certification")]
    [InlineData("get_lineage")]
    [InlineData("run_query")]
    public async Task Product_tools_answer_not_found_for_another_companys_product_even_when_access_would_pass(string tool)
    {
        var rig = await MakeAsync();
        var r = await rig.Call(tool, new { product_id = rig.ForeignProduct, sql = "select 1" });
        (r.Code, r.Result).Should().Be(("not_found", "denied"));
        JsonSerializer.Serialize(r).Should().NotContain("factory-test other");
    }

    [Theory]
    [InlineData("INSERT INTO t VALUES (1)")]
    [InlineData("update t set a = 1")]
    [InlineData("DELETE FROM t")]
    [InlineData("drop table t")]
    [InlineData("select 1; select 2")]
    [InlineData("select * from t into outfile 'x'")]
    [InlineData("with x as (delete from t returning *) select * from x")]
    public async Task Run_query_refuses_anything_but_one_select_and_changes_nothing(string sql)
    {
        var rig = await MakeAsync();
        var r = await rig.Call("run_query", new { product_id = rig.ProductId, sql });
        (r.Code, r.Result).Should().Be(("write_not_allowed", "denied"));
        r.Message.Should().Contain("Nothing was run");
    }

    [Fact]
    public async Task Run_query_without_a_query_is_a_plain_input_error()
    {
        var rig = await MakeAsync();
        var r = await rig.Call("run_query", new { product_id = rig.ProductId });
        (r.Code, r.Result).Should().Be(("invalid_input", "failed"));
    }

    // ---- search, dashboards: refusals that need no graph database ----

    [Theory]
    [InlineData("search_glossary")]
    [InlineData("search_kpis")]
    public async Task Search_tools_need_a_real_query(string tool)
    {
        var rig = await MakeAsync();
        (await rig.Call(tool, new { query = "a" })).Code.Should().Be("invalid_input");
        (await rig.Call(tool, new { })).Code.Should().Be("invalid_input");
    }

    [Theory]
    [InlineData("list_dashboard_tiles")]
    [InlineData("get_tile_data")]
    public async Task Dashboard_tools_need_a_dashboard_id(string tool)
    {
        var rig = await MakeAsync();
        (await rig.Call(tool, new { })).Code.Should().Be("invalid_input");
    }

    // ---- rate limit and audit detail ----

    [Fact]
    public async Task The_61st_call_within_a_minute_is_rate_limited_and_counts_as_denied()
    {
        var rig = await MakeAsync();
        for (var i = 0; i < AgentToolCatalogue.CallsPerMinute; i++) (await rig.Call("list_channels")).Ok.Should().BeTrue();
        var r = await rig.Call("list_channels");
        (r.Code, r.Result).Should().Be(("rate_limited", "denied"));
        r.Detail.Should().StartWith("code=rate_limited");
        // another agent has its own allowance
        rig.Me.UserId = Mate;
        (await rig.Call("list_channels")).Code.Should().NotBe("rate_limited");
    }

    [Fact]
    public void An_agent_audit_row_keeps_the_reason_code_and_ids_but_nothing_else()
    {
        AgentActionScope.SafeDetail("mcp.run_query", "denied", "code=not_permitted · product 7").Should().Be("code=not_permitted · product 7");
        AgentActionScope.SafeDetail("mcp.run_query", "mcp", "code=ok · product 7 · rows 200 · truncated yes").Should().Contain("rows 200");
        // free text is still cut off
        AgentActionScope.SafeDetail("mcp.run_query", "mcp", "select salary from payroll").Should().BeNull();
        AgentActionScope.SafeDetail("mcp.post_message", "mcp", "code=ok · text hello there everybody, the secret is 42").Should().BeNull();
    }
}
