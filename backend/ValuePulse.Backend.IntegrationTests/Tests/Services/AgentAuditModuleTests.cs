using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Agent auditing with what runs around it: the CollabIQ, WorkIQ and wiki controllers and services themselves, the
/// pipeline wiring Program.cs uses, and the ways an action can end.
/// </summary>
public partial class AgentAuditTests
{
    // ---- A10: the real module controllers behind the recorder

    private sealed class Env : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = Directory.CreateTempSubdirectory("factory-test-audit").FullName;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Directory.CreateTempSubdirectory("factory-test-audit-web").FullName;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Modules
    {
        public readonly World World = new();
        private readonly Env _env = new();
        public readonly ServiceProvider Extra;

        public Modules()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSignalR();
            services.AddHttpClient();
            Extra = services.BuildServiceProvider();
        }

        public sealed record Parts(WikiController Wiki, CollabController Collab, WorkIqController WorkIq,
            WikiService WikiSvc, CollabChatService Chat, CollabService Meetings, WorkIqService Files, AppDbContext Db);

        private Parts Build(IServiceProvider sp)
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var scopes = sp.GetRequiredService<IServiceScopeFactory>();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WorkIq:Root"] = _env.ContentRootPath, ["Collab:MeetUrl"] = "https://meet.factory-test.local" }).Build();
            var files = new WorkIqService(db, config, _env, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance), sp);
            var wiki = new WikiService(db, scopes, NullLogger<WikiService>.Instance);
            var links = new AssetLinksService(db, files, wiki, null!, null!, null!);
            var chat = new CollabChatService(db, Extra.GetRequiredService<IHubContext<CollabHub>>(), files,
                new CollabChatIndexer(scopes, NullLogger<CollabChatIndexer>.Instance), sp);
            var meetings = new CollabService(db, config, Extra.GetRequiredService<IHttpClientFactory>(), NullLogger<CollabService>.Instance, sp);
            var me = new AgentContext();
            return new(new WikiController(wiki, null!, links, me), new CollabController(meetings, null!, chat, null!, me),
                new WorkIqController(files, null!, null!, links, null!, null!, me, null!), wiki, chat, meetings, files, db);
        }

        /// <summary>One request: the real action runs inside the recorder and its result filter, and must succeed.
        /// Returns what it returned and the rows it left.</summary>
        public async Task<(JsonElement Value, List<JsonElement> Rows)> ActAsync(string controller, string action, string method,
            object? id, Func<Parts, Task<ActionResult>> run)
        {
            var before = (await World.LogAsync()).Select(e => S(e, "id")).ToHashSet();
            JsonElement value = default;
            using (var scope = World.Services.CreateScope())
            {
                var user = World.Principal(Agent);
                ((ClaimsIdentity)user.Identity!).AddClaim(new Claim("scope", "workiq:workiqFileShare"));
                var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user };
                ctx.Request.Method = method;
                if (id != null) ctx.Request.RouteValues["id"] = id.ToString();
                var descriptor = Route(controller, action);
                ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(descriptor), action));
                var accessor = World.Services.GetRequiredService<IHttpContextAccessor>();
                accessor.HttpContext = ctx;
                var parts = Build(scope.ServiceProvider);
                foreach (var c in new ControllerBase[] { parts.Wiki, parts.Collab, parts.WorkIq })
                    c.ControllerContext = new ControllerContext { HttpContext = ctx };
                try
                {
                    await AgentAudit.InvokeAsync(ctx, async c =>
                    {
                        var result = await run(parts);
                        new AgentAuditResultFilter().OnResultExecuting(new ResultExecutingContext(
                            new ActionContext(c, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>(), result, null!));
                        var status = result is ObjectResult o ? o.StatusCode ?? 200 : result is StatusCodeResult s ? s.StatusCode : 200;
                        c.Response.StatusCode = status;
                        var body = (result as ObjectResult)?.Value;
                        status.Should().BeLessThan(300, $"{controller}.{action} has to really happen: {JsonSerializer.Serialize(body)}");
                        value = JsonSerializer.SerializeToElement(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    });
                }
                finally { accessor.HttpContext = null; }
            }
            var rows = (await World.LogAsync()).Where(e => !before.Contains(S(e, "id"))).ToList();
            return (value, rows);
        }
    }

    private static void ShouldBeTheOneRow((JsonElement Value, List<JsonElement> Rows) done, string action)
    {
        var e = done.Rows.Should().ContainSingle($"{action} is one row").Subject;
        S(e, "action").Should().Be(action);
        S(e, "actorType").Should().Be("agent");
        S(e, "result").Should().Be("success");
        S(e, "kind").Should().NotBeEmpty();
        S(e, "resourceId").Should().NotBe("-");
    }

    [Fact]
    public async Task Wiki_create_change_share_and_delete_by_an_agent_are_one_row_each()
    {
        var m = new Modules();
        var space = await m.ActAsync("Wiki", "NewSpace", "POST", null, p => p.Wiki.NewSpace(new() { Name = "factory-test space" }, default));
        ShouldBeTheOneRow(space, "wiki.NewSpace");
        var spaceId = space.Value.GetProperty("id").GetInt64();
        var page = await m.ActAsync("Wiki", "NewPage", "POST", spaceId, p => p.Wiki.NewPage(spaceId, new() { Title = "factory-test page" }, default));
        ShouldBeTheOneRow(page, "wiki.NewPage");
        var pageId = page.Value.GetProperty("id").GetInt64();
        ShouldBeTheOneRow(await m.ActAsync("Wiki", "Save", "PUT", pageId, p => p.Wiki.Save(pageId, new() { Html = "<p>factory-test-secret</p>" }, default)), "wiki.Save");
        ShouldBeTheOneRow(await m.ActAsync("Wiki", "SetMember", "PUT", spaceId, p => p.Wiki.SetMember(spaceId, new() { UserId = Person, Role = "editor" }, default)), "wiki.SetMember");
        // the controller's Delete also clears asset links with a statement the in-memory database can't run
        ShouldBeTheOneRow(await m.ActAsync("Wiki", "Delete", "DELETE", pageId, async p =>
        {
            await p.WikiSvc.DeletePageAsync(Company, Agent, false, pageId, default);
            return new OkResult();
        }), "wiki.Delete");
        JsonSerializer.Serialize(await m.World.LogAsync()).Should().NotContain("factory-test-secret");
    }

    [Fact]
    public async Task CollabIQ_message_and_meeting_create_change_and_delete_by_an_agent_are_one_row_each()
    {
        var m = new Modules();
        var channel = Guid.NewGuid();
        using (var scope = m.World.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.CollabChannels.Add(new CollabChannelDb { Id = channel, CompanyId = Company, Name = "factory-test-channel", Kind = "channel" });
            await db.SaveChangesAsync();
        }
        var posted = await m.ActAsync("Collab", "Post", "POST", channel, p => p.Collab.Post(channel, new() { Body = "factory-test-secret" }, default));
        ShouldBeTheOneRow(posted, "collab.Post");
        var message = posted.Value.GetProperty("id").GetInt64();
        ShouldBeTheOneRow(await m.ActAsync("Collab", "EditMessage", "PUT", message, p => p.Collab.EditMessage(message, new() { Body = "factory-test-secret edited" }, default)), "collab.EditMessage");
        ShouldBeTheOneRow(await m.ActAsync("Collab", "DeleteMessage", "DELETE", message, p => p.Collab.DeleteMessage(message, default)), "collab.DeleteMessage");

        var meeting = await m.ActAsync("Collab", "Create", "POST", null, p => p.Collab.Create(new() { Title = "factory-test meeting" }, default));
        ShouldBeTheOneRow(meeting, "collab.Create");
        var meetingId = meeting.Value.GetProperty("id").GetGuid();
        ShouldBeTheOneRow(await m.ActAsync("Collab", "UpdateMeeting", "PUT", meetingId, p => p.Collab.UpdateMeeting(meetingId, new() { Title = "factory-test meeting moved" }, default)), "collab.UpdateMeeting");
        ShouldBeTheOneRow(await m.ActAsync("Collab", "Cancel", "DELETE", meetingId, p => p.Collab.Cancel(meetingId, null, default)), "collab.Cancel");
        JsonSerializer.Serialize(await m.World.LogAsync()).Should().NotContain("factory-test-secret");
    }

    [Fact]
    public async Task WorkIQ_create_change_share_and_delete_by_an_agent_are_one_row_each()
    {
        var m = new Modules();
        var file = await m.ActAsync("WorkIq", "NewFile", "POST", null, p => p.WorkIq.NewFile(new() { Kind = "document", Name = "factory-test doc" }, default));
        ShouldBeTheOneRow(file, "workiq.NewFile");
        var id = file.Value.GetProperty("id").GetGuid();
        ShouldBeTheOneRow(await m.ActAsync("WorkIq", "Update", "PATCH", id, p => p.WorkIq.Update(id, new() { Name = "factory-test doc 2" }, default)), "workiq.Update");
        // like Delete above: the controller's Share also closes access requests with a statement the in-memory database can't run
        ShouldBeTheOneRow(await m.ActAsync("WorkIq", "Share", "PUT", id, async p =>
            new OkObjectResult(await p.Files.SetShareAsync(Company, Agent, id, Person, "viewer", default))), "workiq.Share");
        ShouldBeTheOneRow(await m.ActAsync("WorkIq", "Update", "PATCH", id, p => p.WorkIq.Update(id, new() { Trashed = true }, default)), "workiq.Update");
        // the trash above is the everyday delete; deleting for good needs a real database, so only its route is recorded
        var before = (await m.World.LogAsync()).Count;
        await m.World.RequestAsync(Agent, Route("WorkIq", "DeleteForever"), "DELETE", route: new() { ["id"] = id.ToString() });
        var events = await m.World.LogAsync();
        events.Should().HaveCount(before + 1);
        events.Should().ContainSingle(e => S(e, "action") == "workiq.DeleteForever" && S(e, "resourceId") == id.ToString() && S(e, "result") == "success");
    }

    // boards, saved queries, products and ontology actions need ArangoDB, so their controllers aren't run here: the
    // real route goes through the recorder with the events those modules record on the way

    [Theory]
    [InlineData("Bi", "SaveBoard", "POST", "bi_board", null)]
    [InlineData("Bi", "UpdateBoard", "PUT", "bi_board", null)]
    [InlineData("Bi", "DeleteBoards", "DELETE", "bi_board", null)]
    [InlineData("Bi", "CreateBiBoardGrant", "POST", "bi_board", "grant.create")]
    [InlineData("Explorer", "Create", "POST", "query", null)]
    [InlineData("Explorer", "Update", "PUT", "query", null)]
    [InlineData("Explorer", "Delete", "DELETE", "query", null)]
    [InlineData("Explorer", "CreateExplorerGrant", "POST", "query", "grant.create")]
    [InlineData("Products", "Create", "POST", "product", null)]
    [InlineData("Products", "Update", "PUT", "product", null)]
    [InlineData("Products", "Delete", "DELETE", "product", null)]
    [InlineData("Products", "CreateProductGrant", "POST", "product", "grant.create")]
    [InlineData("OntologyActions", "Run", "POST", "ontologyaction", null)]
    public async Task Boards_saved_queries_products_and_ontology_actions_are_one_row_each(string controller, string action, string method, string kind, string? moduleRecords)
    {
        var world = new World();
        await world.RequestAsync(Agent, Route(controller, action), method, route: new() { ["id"] = "7", ["actionId"] = "7" }, inside: async ctx =>
        {
            var log = ctx.RequestServices.GetRequiredService<AccessEventLog>();
            await log.WriteAsync(Company, kind, "7", Agent, "resourceWrite", true, "grant"); // the permission check
            if (moduleRecords != null) await log.WriteAsync(Company, kind, "7", Agent, moduleRecords, true, "change", collapse: false);
        });
        var e = (await world.LogAsync()).Should().ContainSingle().Subject;
        S(e, "action").Should().Be(moduleRecords ?? $"{controller.ToLowerInvariant()}.{action}");
        S(e, "actorType").Should().Be("agent");
        S(e, "result").Should().Be("success");
        S(e, "resourceId").Should().Be("7");
    }

    // ---- what happens on the way never replaces the action's row, and is not lost

    [Theory]
    [InlineData(200, "success")]
    [InlineData(500, "failed")]
    public async Task A_query_run_on_the_way_does_not_replace_the_actions_row_and_keeps_its_own_result(int status, string result)
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Wiki", "Save"), "PUT", status, route: new() { ["id"] = "7" }, inside: async ctx =>
            await ctx.RequestServices.GetRequiredService<AccessEventLog>().WriteAsync(Company, "Connection", "3", Agent, "query.run", true, "ok", detail: "sql#abc", collapse: false));
        var events = await world.LogAsync();
        events.Should().HaveCount(2);
        S(events.Single(e => S(e, "action") == "wiki.Save"), "result").Should().Be(result);
        S(events.Single(e => S(e, "action") == "query.run"), "result").Should().Be("success");
    }

    [Fact]
    public async Task A_refused_read_inside_a_successful_action_stays_on_the_record_as_refused()
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Wiki", "Save"), "PUT", route: new() { ["id"] = "7" }, inside: async ctx =>
        {
            var log = ctx.RequestServices.GetRequiredService<AccessEventLog>();
            await log.WriteAsync(Company, "product", "5", Agent, "productQuery", false, "none");
            await log.WriteAsync(Company, "wikipage", "7", Agent, "pageWrite", false, "none"); // refused, on the resource acted on
        });
        var events = await world.LogAsync();
        events.Should().HaveCount(3);
        events.Where(e => S(e, "action") != "wiki.Save").Should().HaveCount(2).And.OnlyContain(e => S(e, "result") == "denied");
    }

    [Fact]
    public async Task A_refused_action_is_one_row_when_the_check_and_the_action_are_about_the_same_resource()
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Products", "Update"), "PUT", 403, route: new() { ["id"] = "5" }, inside: async ctx =>
            await ctx.RequestServices.GetRequiredService<AccessEventLog>().WriteAsync(Company, "product", "5", Agent, "productUpdate", false, "none"));
        var e = (await world.LogAsync()).Should().ContainSingle().Subject;
        S(e, "action").Should().Be("products.Update");
        S(e, "result").Should().Be("denied");
    }

    // ---- hubs that refuse or fail by answering

    private static async Task<JsonElement> HubRowAsync(Func<IServiceProvider, ValueTask<object?>> call, string hub, string method)
    {
        var world = new World();
        using var scope = world.Services.CreateScope();
        try { await AgentAudit.InvokeHubAsync(World.Principal(Agent), scope.ServiceProvider, hub, method, () => call(scope.ServiceProvider)); }
        catch (HubException) { }
        return (await world.LogAsync()).Should().ContainSingle().Subject;
    }

    private sealed class Caller : HubCallerContext
    {
        private readonly ClaimsPrincipal _user;
        public Caller(ClaimsPrincipal user) => _user = user;
        public override string ConnectionId => "factory-test";
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => _user;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => default;
        public override void Abort() { }
    }

    /// <summary>The real hub, up to its first permission check: its dependencies are never reached.</summary>
    private static T Bare<T>(ClaimsPrincipal user) where T : Hub
    {
        var hub = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        hub.Context = new Caller(user);
        return hub;
    }

    [Fact]
    public async Task A_PulseIQ_question_the_real_hub_refuses_is_Denied()
    {
        var e = await HubRowAsync(async _ => await Bare<SearchHub>(World.Principal(Agent)).PerformSearch(new HubSearchRequest { Query = "factory-test" }),
            "SearchHub", "PerformSearch");
        S(e, "result").Should().Be("denied");
    }

    [Fact]
    public async Task A_call_the_real_AgentHub_refuses_is_Denied()
    {
        var noCompany = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, Agent.ToString()) }, "test"));
        var e = await HubRowAsync(async _ => await Bare<AgentHub>(noCompany).ProcessUserMessage(new UserMessageRequest { SessionId = "s", Message = "factory-test" }),
            "AgentHub", "ProcessUserMessage");
        S(e, "result").Should().Be("denied");
    }

    [Fact]
    public async Task A_hub_call_that_answers_with_an_error_is_Failed_and_a_thrown_refusal_is_Denied()
    {
        S(await HubRowAsync(_ => ValueTask.FromResult<object?>(new Conversation { Type = "error" }), "DashboardHub", "ChatWithWidget"), "result")
            .Should().Be("failed");
        S(await HubRowAsync(_ => ValueTask.FromResult<object?>(IntelligenceResponse.Fail("r", "no")), "IntelligenceHub", "ExecuteAsync"), "result")
            .Should().Be("failed");
        S(await HubRowAsync(_ =>
        {
            AgentActionScope.Current!.Refuse();
            throw new HubException("You don't have query access");
        }, "DashboardHub", "CreateDashboard"), "result").Should().Be("denied");
    }

    // ---- the wiring Program.cs uses, over a real pipeline

    private sealed class AgentScheme : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public AgentScheme(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(World.Principal(Agent), "agent")));
    }

    [Fact]
    public async Task The_wiring_records_results_refusals_and_hub_calls()
    {
        var database = Guid.NewGuid().ToString();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("agent").AddScheme<AuthenticationSchemeOptions, AgentScheme>("agent", null);
        builder.Services.AddAuthorization(o => o.AddPolicy("nobody", p => p.RequireClaim("nobody")));
        builder.Services.AddControllers().AddApplicationPart(typeof(AgentWiringController).Assembly);
        builder.Services.AddSignalR();
        builder.Services.AddAgentAudit();
        builder.Services.AddMemoryCache().AddHttpContextAccessor();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        builder.Services.AddScoped<AccessEventLog>();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorizationWithAgentAudit();
        app.MapControllers();
        app.MapHub<AgentWiringHub>("/hubs/wiring");
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new UserDB { Id = Agent, RoleId = 1, CompanyId = Company, Name = "factory-test Scribe (AI agent)", Email = "a@factory-test.local", Status = "active", Kind = "service" });
            await db.SaveChangesAsync();
        }
        await app.StartAsync();
        var server = app.GetTestServer();
        var client = server.CreateClient();

        (await client.PostAsync("/factory-test-wiring/made", null)).EnsureSuccessStatusCode();
        ((int)(await client.PostAsync("/factory-test-wiring/refused", null)).StatusCode).Should().Be(403);
        await using (var hub = new HubConnectionBuilder().WithUrl("http://localhost/hubs/wiring", o =>
        {
            o.HttpMessageHandlerFactory = _ => server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
        }).Build())
        {
            await hub.StartAsync();
            await hub.InvokeAsync("Change");
        }

        using var read = app.Services.CreateScope();
        var events = await read.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.OrderBy(e => e.Id).ToListAsync();
        events.Select(e => (e.Action, e.Allowed)).Should().Equal(("agentwiring.Made", true), ("agentwiring.Refused", false), ("agentwiring.Change", true));
        events[0].ResourceId.Should().Be("77"); // from what the action returned: the result filter ran
        events[1].Via.Should().Be("denied");    // refused by authorization: the recorder sits before it
    }

    [Fact]
    public void Program_uses_that_wiring()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "ValuePulse.Backend", "Program.cs"))) folder = folder.Parent;
        folder.Should().NotBeNull("the tests run inside the repository");
        var code = string.Join('\n', File.ReadAllLines(Path.Combine(folder!.FullName, "ValuePulse.Backend", "Program.cs"))
            .Where(l => !l.TrimStart().StartsWith("//")));
        code.Should().Contain("AgentAudit.AddAgentAudit(builder.Services)")
            .And.Contain("AgentAudit.UseAuthorizationWithAgentAudit(app)")
            .And.NotContain("app.UseAuthorization()");
        code.IndexOf("app.UseAuthentication()", StringComparison.Ordinal).Should()
            .BeLessThan(code.IndexOf("UseAuthorizationWithAgentAudit", StringComparison.Ordinal));
    }
}

[Route("factory-test-wiring")]
public class AgentWiringController : ControllerBase
{
    [HttpPost("made")] public IActionResult Made() => Ok(new { id = "77", name = "factory-test made" });
    [Authorize(Policy = "nobody")]
    [HttpPost("refused")] public IActionResult Refused() => Ok();
}

public class AgentWiringHub : Hub
{
    public void Change() { }
}
