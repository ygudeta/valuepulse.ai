using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Agent auditing (A10–A14). Drives the real recorder with the real route descriptors of the API, the real event log
/// (in-memory database) and reads the result back through the real Audit log API. The module controllers themselves are
/// not executed here (the recorder sits in front of them); the MCP controller is, for every tool it lists.
/// </summary>
public partial class AgentAuditTests
{
    private const long Company = 10, Person = 1, Agent = 100, Integration = 101;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => Person;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private sealed class World
    {
        public readonly ServiceProvider Services;
        private readonly string _database = Guid.NewGuid().ToString();

        public World(Action<IServiceCollection>? more = null)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_database));
            services.AddScoped<AccessEventLog>();
            more?.Invoke(services);
            Services = services.BuildServiceProvider();
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Add(db, Person, "user", "Olivia Owner");
            Add(db, Agent, "service", "factory-test Scribe (AI agent)");
            Add(db, Integration, "service", "factory-test CI");
            db.SaveChanges();
        }

        private static void Add(AppDbContext db, long id, string kind, string name) =>
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });

        public static ClaimsPrincipal Principal(long id) => new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim("company_id", Company.ToString()),
            new Claim("principal_type", id == Person ? "user" : "service"),
        }, "test"));

        /// <summary>One request through the recorder, as if the endpoint answered <paramref name="status"/>.</summary>
        public async Task RequestAsync(long who, ControllerActionDescriptor action, string method, int status = 200,
            Dictionary<string, object>? route = null, Func<HttpContext, Task>? inside = null)
        {
            using var scope = Services.CreateScope();
            var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = Principal(who) };
            ctx.Request.Method = method;
            foreach (var (k, v) in route ?? new()) ctx.Request.RouteValues[k] = v;
            ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(action), action.ActionName));
            var accessor = Services.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = ctx;
            try
            {
                await AgentAudit.InvokeAsync(ctx, async c =>
                {
                    if (inside != null) await inside(c);
                    c.Response.StatusCode = status;
                });
            }
            finally { accessor.HttpContext = null; }
        }

        public async Task<List<JsonElement>> LogAsync(AuditLogController.Filter? filter = null)
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var controller = new AuditLogController(db, new Me(), null!, new ConfigurationBuilder().Build());
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization(o => o.AddPolicy("BackofficeAdmin", p => p.RequireClaim("backoffice")));
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test"));
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = services.BuildServiceProvider() } };
            var ok = (await controller.List(filter ?? new(null, null, null, null, null, null, null, null, Limit: 200), default)).Should().BeOfType<OkObjectResult>().Subject;
            return JsonSerializer.SerializeToElement(ok.Value).GetProperty("events").EnumerateArray().ToList();
        }
    }

    private static string S(JsonElement e, string name) => e.GetProperty(name).ToString();

    /// <summary>Every controller action of the API that changes something, as MVC describes it.</summary>
    private static IEnumerable<(ControllerActionDescriptor Action, string Method)> WriteRoutes()
    {
        foreach (var type in typeof(AuditLogController).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t)))
        {
            var controller = type.Name[..^"Controller".Length];
            var prefix = type.GetCustomAttribute<RouteAttribute>()?.Template?.Replace("[controller]", controller) ?? "";
            foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                foreach (var http in m.GetCustomAttributes<HttpMethodAttribute>())
                    foreach (var method in http.HttpMethods.Where(AgentAudit.IsWrite))
                    {
                        var own = http.Template ?? "";
                        var template = own.StartsWith('/') ? own.TrimStart('/') : $"{prefix}/{own}".Trim('/');
                        yield return (new ControllerActionDescriptor
                        {
                            ControllerName = controller, ActionName = m.Name, AttributeRouteInfo = new AttributeRouteInfo { Template = template },
                        }, method);
                    }
        }
    }

    private static ControllerActionDescriptor Route(string controller, string action) =>
        WriteRoutes().First(r => r.Action.ControllerName == controller && r.Action.ActionName == action).Action;

    // ---- A12: coverage

    [Fact]
    public async Task Every_write_route_an_agent_can_reach_records_exactly_one_event()
    {
        var routes = WriteRoutes().ToList();
        routes.Should().HaveCountGreaterThan(200);
        var world = new World();
        var silent = new List<string>();
        var recorded = 0;
        foreach (var (action, method) in routes)
        {
            await world.RequestAsync(Agent, action, method);
            using var scope = world.Services.CreateScope();
            var count = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.CountAsync();
            if (count != recorded + 1) silent.Add($"{method} {action.AttributeRouteInfo!.Template} ({count - recorded} events)");
            recorded = count;
        }
        silent.Should().BeEmpty();
        // ...and each of them, in every module, says it was an agent, what it was about and how it ended
        using var read = world.Services.CreateScope();
        var events = await read.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.ToListAsync();
        events.Should().OnlyContain(e => e.ActorType == "agent" && e.Allowed && e.UserId == Agent && e.ResourceKind != "" && e.Action.Contains('.'));
    }

    [Fact]
    public async Task Every_hub_method_an_agent_can_call_records_an_event_unless_it_only_reads()
    {
        var methods = typeof(AuditLogController).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(Hub).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.GetBaseDefinition().DeclaringType != typeof(Hub))
                .Select(m => (Hub: t.Name, m.Name)))
            .Distinct().ToList();
        methods.Should().Contain(("SearchHub", "PerformSearch")).And.Contain(("DashboardHub", "CreateDashboard"));
        AgentAudit.ReadOnlyHubMethods.Keys.Should().BeSubsetOf(methods.Select(m => $"{m.Hub}.{m.Name}"));

        var world = new World();
        foreach (var (hub, method) in methods)
        {
            using var scope = world.Services.CreateScope();
            await AgentAudit.InvokeHubAsync(World.Principal(Agent), scope.ServiceProvider, hub, method, () => ValueTask.FromResult<object?>(null));
        }
        var events = await world.LogAsync();
        events.Should().HaveCount(methods.Count - AgentAudit.ReadOnlyHubMethods.Count);
        events.Should().OnlyContain(e => S(e, "actorType") == "agent" && S(e, "result") == "success");
    }

    [Fact]
    public async Task Every_MCP_tool_call_by_an_agent_records_one_event_with_its_result_and_no_arguments()
    {
        var tools = JsonSerializer.SerializeToElement(((OkObjectResult)Mcp(null!, null!).Get()).Value).GetProperty("tools")
            .EnumerateArray().Select(t => t.GetString()!).ToList();
        tools.Should().Contain("ask").And.Contain("request_action");
        var world = new World();
        var action = Route("OntologyMcp", "Post");
        foreach (var message in tools.Select(t => JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = t, arguments = new { question = "factory-test-secret" } } }))
                     .Append("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""))
            await world.RequestAsync(Agent, action, "POST", inside: async ctx =>
            {
                var controller = Mcp(ctx.RequestServices.GetRequiredService<AppDbContext>(), new AgentContext());
                controller.ControllerContext = new ControllerContext { HttpContext = ctx };
                await controller.Post(JsonDocument.Parse(message).RootElement, default);
            });

        var events = await world.LogAsync();
        events.Select(e => S(e, "action")).Should().BeEquivalentTo(tools.Select(t => $"mcp.{t}"));
        events.Should().OnlyContain(e => S(e, "actorType") == "agent");
        // every tool but list_products needs a product id, which was not given: the row says it failed
        events.Where(e => S(e, "action") != "mcp.list_products").Should().OnlyContain(e => S(e, "result") == "failed");
        JsonSerializer.Serialize(events).Should().NotContain("factory-test-secret");
    }

    private sealed class AgentContext : ICurrentUserContext
    {
        public long UserId => Agent;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private static OntologyMcpController Mcp(AppDbContext db, ICurrentUserContext me) => new(null!, null!, null!, null!, null!, db, me);

    // ---- A10, A11: each module, create / change / delete / share

    [Theory]
    [InlineData("Collab", "Post", "POST")]
    [InlineData("Collab", "Create", "POST")]
    [InlineData("Collab", "UpdateMeeting", "PUT")]
    [InlineData("WorkIq", "NewFile", "POST")]
    [InlineData("Wiki", "NewSpace", "POST")]
    [InlineData("Wiki", "Save", "PUT")]
    [InlineData("Wiki", "Delete", "DELETE")]
    [InlineData("Wiki", "SetMember", "PUT")]
    [InlineData("OntologyActions", "Run", "POST")]
    public async Task A_module_action_by_an_agent_is_one_row_with_actor_resource_and_result(string controller, string action, string method)
    {
        var world = new World();
        await world.RequestAsync(Agent, Route(controller, action), method, route: new() { ["id"] = "7" });
        var e = (await world.LogAsync()).Should().ContainSingle().Subject;
        S(e, "actorType").Should().Be("agent");
        S(e, "result").Should().Be("success");
        S(e, "kind").Should().NotBeEmpty();
        S(e, "resourceId").Should().Be("7");
        S(e, "action").Should().Be($"{controller.ToLowerInvariant()}.{action}");
    }

    [Fact]
    public async Task A_new_page_is_never_named_after_the_page_that_shares_the_spaces_id()
    {
        var world = new World();
        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.WikiSpaces.Add(new WikiSpaceDb { Id = 7, CompanyId = Company, Name = "Team space" });
            db.WikiPages.Add(new WikiPageDb { Id = 7, SpaceId = 7, Title = "Someone else's page" });
            await db.SaveChangesAsync();
        }
        await world.RequestAsync(Agent, Route("Wiki", "NewPage"), "POST", status: 403, route: new() { ["id"] = "7" });
        var e = (await world.LogAsync()).Should().ContainSingle().Subject;
        S(e, "summary").Should().NotContain("Someone else");
        S(e, "resourceId").Should().Be("-");
    }

    [Fact]
    public async Task A_PulseIQ_question_by_an_agent_is_one_row_without_the_question_and_keeps_its_sources()
    {
        var world = new World();
        using var scope = world.Services.CreateScope();
        var log = scope.ServiceProvider.GetRequiredService<AccessEventLog>();
        await AgentAudit.InvokeHubAsync(World.Principal(Agent), scope.ServiceProvider, "SearchHub", "PerformSearch", async () =>
        {
            await log.WriteAsync(Company, "Chat", "t1", Agent, "chat.ask", true, "auto", detail: "what is factory-test-secret?", collapse: false);
            await log.WriteAsync(Company, "Chat", "t1", Agent, "chat.sources", true, "auto", collapse: false,
                detail: JsonSerializer.Serialize(new Dictionary<string, string> { ["_name"] = "factory-test-secret", ["asked"] = "Enterprise", ["why"] = "factory-test-secret" }));
            return null;
        });
        var events = await world.LogAsync();
        events.Select(e => S(e, "action")).Should().BeEquivalentTo("chat.ask", "chat.sources");
        events.Should().OnlyContain(e => S(e, "actorType") == "agent" && S(e, "result") == "success");
        events.Single(e => S(e, "action") == "chat.sources").GetRawText().Should().Contain("Enterprise");
        JsonSerializer.Serialize(events).Should().NotContain("factory-test-secret");
    }

    [Fact]
    public async Task Two_identical_actions_are_two_rows_and_the_access_checks_on_the_way_are_kept()
    {
        var world = new World();
        for (var i = 0; i < 2; i++)
            await world.RequestAsync(Agent, Route("Collab", "Post"), "POST", inside: async ctx =>
            {
                var log = ctx.RequestServices.GetRequiredService<AccessEventLog>();
                await log.WriteAsync(Company, "connection", "3", Agent, "connectionRead", true, "grant");
                await log.WriteAsync(Company, "connection", "3", Agent, "connectionRead", true, "grant"); // checked twice, one row
            });
        var events = await world.LogAsync();
        events.Count(e => S(e, "action") == "collab.Post").Should().Be(2);
        events.Count(e => S(e, "action") == "connectionRead").Should().Be(2);
        events.Should().HaveCount(4);
    }

    [Fact]
    public async Task Refused_and_failed_attempts_are_rows_and_can_be_filtered()
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST", status: 403);
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST", status: 500);
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST");
        (await world.LogAsync(new(null, null, null, null, null, null, "denied", null))).Should().ContainSingle().Which.GetProperty("result").GetString().Should().Be("denied");
        (await world.LogAsync(new(null, null, null, null, null, null, "failed", null))).Should().ContainSingle().Which.GetProperty("result").GetString().Should().Be("failed");
        (await world.LogAsync()).Should().HaveCount(3);
    }

    [Fact]
    public async Task A_query_keeps_references_but_not_the_query_text_and_takes_the_response_result()
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Repository", "ExecuteRepositoryQuery"), "POST", status: 400, route: new() { ["id"] = "3" }, inside: async ctx =>
            await ctx.RequestServices.GetRequiredService<AccessEventLog>().WriteAsync(Company, "Connection", "3", Agent, "query.run", true, "ok",
                detail: "sql#abc123 · table sales · SELECT 'factory-test-secret' · table x", collapse: false));
        var e = (await world.LogAsync()).Should().ContainSingle().Subject;
        S(e, "detail").Should().Be("sql#abc123 · table sales");
        S(e, "result").Should().Be("failed");
    }

    [Theory]
    [InlineData("sp.create", "factory-test (role 3)", "factory-test (role 3)")]
    [InlineData("mcp.ask", "{\"question\":\"secret\"}", null)]
    [InlineData("writeback.insert", "sales: INSERT secret", null)]
    [InlineData("wiki.Save", "{\"_name\":\"Plan\",\"p\":{\"body\":\"secret\"}}", "{\"_name\":\"Plan\"}")]
    [InlineData("wiki.Save", "{\"p\":{\"body\":\"secret\"}}", null)]
    public void Agent_details_hold_names_and_references_only(string action, string detail, string? kept) =>
        AgentActionScope.SafeDetail(action, "post", detail).Should().Be(kept);

    [Fact]
    public async Task A_failing_audit_write_does_not_fail_the_agents_action()
    {
        var world = new World();
        using var scope = world.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = scope.ServiceProvider.GetRequiredService<AccessEventLog>();
        (await log.AccountActorAsync(Agent)).Should().Be("agent"); // cached, so the action is audited...
        await db.DisposeAsync();                                    // ...and writing it will throw
        var ran = false;
        await AgentAudit.InvokeHubAsync(World.Principal(Agent), scope.ServiceProvider, "DashboardHub", "CreateDashboard", () =>
        {
            ran = true;
            return ValueTask.FromResult<object?>("ok");
        });
        ran.Should().BeTrue();
    }

    // ---- A14: actor kinds

    [Fact]
    public async Task Integrations_and_people_keep_their_own_actor_kind_and_a_rename_does_not_rewrite_history()
    {
        var world = new World();
        async Task Write(long who)
        {
            using var scope = world.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AccessEventLog>().WriteAsync(Company, "product", "1", who, "grant.create", true, "change", collapse: false);
        }
        await Write(Person);
        await Write(Integration);
        await Write(Agent);
        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.FirstAsync(u => u.Id == Agent)).Name = "renamed";
            await db.SaveChangesAsync();
        }
        var events = await world.LogAsync();
        events.ToDictionary(e => long.Parse(S(e.GetProperty("user"), "id")), e => S(e, "actorType"))
            .Should().Equal(new Dictionary<long, string> { [Person] = "user", [Integration] = "integration", [Agent] = "agent" });
        (await world.LogAsync(new(null, null, null, null, null, null, null, null, Actor: "agent"))).Should().ContainSingle();
    }

    [Fact]
    public async Task Events_recorded_before_agents_had_a_kind_are_shown_and_filtered_as_Agent()
    {
        var world = new World();
        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var who in new[] { Agent, Integration, Person })
                db.AccessEvents.Add(new AccessEventDb
                {
                    CompanyId = Company, UserId = who, ResourceKind = "product", ResourceId = "1", Action = "productQuery", Allowed = true,
                    ActorType = who == Person ? "user" : "service", AtUtc = DateTime.UtcNow,
                });
            await db.SaveChangesAsync();
        }
        foreach (var (actor, who) in new[] { ("agent", Agent), ("integration", Integration), ("user", Person) })
        {
            var only = (await world.LogAsync(new(null, null, null, null, null, null, null, null, Actor: actor))).Should().ContainSingle().Subject;
            S(only.GetProperty("user"), "id").Should().Be(who.ToString());
            S(only, "actorType").Should().Be(actor);
        }
    }
}
