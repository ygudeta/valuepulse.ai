using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Configuration;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A10 for PulseBI boards, saved queries, products and ontology action requests: the real controllers and services run
/// behind the recorder. Only the graph store is a stand-in, a few of its endpoints served on the loopback interface.
/// </summary>
public partial class AgentAuditTests
{
    private sealed class FakeGraph : IDisposable
    {
        private readonly HttpListener _listener = new();
        public readonly ConcurrentDictionary<string, JsonObject> Documents = new();
        public readonly string Url;
        private int _next;

        public FakeGraph()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Url = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch (Exception) { return; }
                var body = await new StreamReader(ctx.Request.InputStream).ReadToEndAsync();
                var (status, answer) = Answer(ctx.Request.HttpMethod, ctx.Request.Url!.AbsolutePath, body);
                var bytes = Encoding.UTF8.GetBytes(answer);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        }

        private (int, string) Answer(string method, string path, string body)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipWhile(p => p != "_api").Skip(1).ToArray();
            if (parts.Length == 0) return (404, "{}");
            if (parts[0] == "cursor") return (201, new JsonObject { ["result"] = Query(body), ["hasMore"] = false, ["error"] = false, ["code"] = 201 }.ToJsonString());
            if (parts[0] != "document") return (200, """{"error":false,"code":200}""");
            var collection = parts[1];
            var key = parts.Length > 2 ? parts[2] : (++_next).ToString();
            var id = $"{collection}/{key}";
            var meta = $$"""{"_id":"{{id}}","_key":"{{key}}","_rev":"1"}""";
            const string missing = """{"error":true,"code":404,"errorNum":1202,"errorMessage":"document not found"}""";
            if (method == "GET") return Documents.TryGetValue(id, out var found) ? (200, found.ToJsonString()) : (404, missing);
            if (method == "DELETE") return Documents.TryRemove(id, out _) ? (200, meta) : (404, missing);
            var doc = JsonNode.Parse(body)!.AsObject();
            (doc["_key"], doc["_id"]) = (key, id);
            Documents[id] = doc;
            return (201, meta);
        }

        /// <summary>The few AQL questions these journeys ask, about boards.</summary>
        private JsonArray Query(string body)
        {
            var request = JsonNode.Parse(body)!;
            var aql = (string)request["query"]!;
            var vars = request["bindVars"];
            var result = new JsonArray();
            if (aql.Contains("RETURN TO_STRING(db.connectionId)")) result.Add("3"); // every table is on connection 3
            if (!aql.Contains("FOR b IN Board") || vars == null) return result;
            var asked = vars["k"] is JsonArray many ? many.Select(k => (string)k!).ToList() : vars["k"] != null ? new List<string> { (string)vars["k"]! } : new();
            foreach (var key in asked.Where(k => Documents.ContainsKey($"Board/{k}")))
            {
                if (aql.Contains("RETURN { owner"))
                    result.Add(new JsonObject { ["owner"] = (string?)Documents[$"Board/{key}"]["owner"]?["id"] });
                else result.Add(key);
            }
            return result;
        }

        public void Dispose() => _listener.Close();
    }

    /// <summary>Answers the interfaces a journey only passes through (schedulers, the source database).</summary>
    public class Stub : DispatchProxy
    {
        public Func<MethodInfo, object?>? Answer;

        public static T Of<T>(Func<MethodInfo, object?>? answer = null) where T : class
        {
            var proxy = Create<T, Stub>();
            ((Stub)(object)proxy).Answer = answer;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (Answer?.Invoke(method!) is { } given) return given;
            var type = method!.ReturnType;
            if (type == typeof(void)) return null;
            if (type == typeof(Task)) return Task.CompletedTask;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var of = type.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(of)
                    .Invoke(null, new[] { of.IsValueType ? Activator.CreateInstance(of) : null });
            }
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }

    private sealed class Resources : IDisposable
    {
        public readonly FakeGraph Graph = new();
        public readonly World World;

        public Resources()
        {
            World = new World(s =>
            {
                s.AddSingleton(new ArangoGraphService(Graph.Url, "factory-test", "factory-test", "factory-test", NullLogger<ArangoGraphService>.Instance));
                s.AddScoped<ICurrentUserContext, AgentContext>();
                s.AddScoped<BoardAccessService>();
                s.AddScoped<TenantScope>();
                s.AddScoped<IResourceAccessEvaluator, ResourceAccessEvaluator>();
                s.AddScoped<IEffectivePermissionsService, EffectivePermissionsService>();
                s.AddScoped(p => new ResourceGrantDtoMapper(p.GetRequiredService<AppDbContext>(), p.GetRequiredService<ICurrentUserContext>(), null!));
                s.AddScoped<IResourceGrantEmbedService, ResourceGrantEmbedService>();
                s.AddScoped(p => new TimeBoundAccessPolicy(p.GetRequiredService<AppDbContext>(), p.GetRequiredService<ICurrentUserContext>(), Options.Create(new AccessPolicyOptions())));
                s.AddScoped<IResourceGrantService>(p => new ResourceGrantService(p.GetRequiredService<AppDbContext>(), p.GetRequiredService<ICurrentUserContext>(),
                    p.GetRequiredService<ResourceGrantDtoMapper>(), Options.Create(new ResourceGrantBootstrapOptions()), p.GetRequiredService<TimeBoundAccessPolicy>(),
                    p.GetRequiredService<AccessEventLog>(), p));
                s.AddScoped(p => new GeneralAccessService(p.GetRequiredService<AppDbContext>(), p.GetRequiredService<ICurrentUserContext>()));
            });
            // what the accounts belong to: reading a sharing back joins the person to their company and role
            using var seed = World.Services.CreateScope();
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new CompanyDB { Id = Company, Name = "factory-test company", Address = "-", Email = "c@factory-test.local", Note = "-", Phone = "-", Status = "active" });
            db.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "factory-test role", Status = "active", Note = "-", Scopes = new() });
            db.SaveChanges();
        }

        public async Task SaveAsync(params object[] entities)
        {
            using var scope = World.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AddRange(entities);
            await db.SaveChangesAsync();
        }

        /// <summary>One request by the agent: the real action inside the recorder and its result filter.</summary>
        public async Task<(JsonElement Value, List<JsonElement> Rows)> ActAsync(string controller, string action, string method,
            Dictionary<string, object>? route, Func<IServiceProvider, HttpContext, Task<IActionResult>> run)
        {
            var before = (await World.LogAsync()).Select(e => S(e, "id")).ToHashSet();
            JsonElement value = default;
            using (var scope = World.Services.CreateScope())
            {
                var user = World.Principal(Agent);
                foreach (var permission in new[] { "products:productDetailsRead", "products:productUpdate", "products:productQuery",
                             "explorer:queriesList", "explorer:querySave", "bi:biBoardDetailsRead", "bi:biBoardUpdate" })
                    ((ClaimsIdentity)user.Identity!).AddClaim(new Claim("scope", permission));
                var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user };
                ctx.Request.Method = method;
                foreach (var (k, v) in route ?? new()) ctx.Request.RouteValues[k] = v;
                ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(Route(controller, action)), action));
                var accessor = World.Services.GetRequiredService<IHttpContextAccessor>();
                accessor.HttpContext = ctx;
                try
                {
                    await AgentAudit.InvokeAsync(ctx, async c =>
                    {
                        var result = await run(scope.ServiceProvider, c);
                        new AgentAuditResultFilter().OnResultExecuting(new ResultExecutingContext(
                            new ActionContext(c, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>(), result, null!));
                        var status = result is ObjectResult o ? o.StatusCode ?? 200 : result is StatusCodeResult s ? s.StatusCode : 200;
                        c.Response.StatusCode = status;
                        var body = (result as ObjectResult)?.Value;
                        status.Should().BeLessThan(300, $"{controller}.{action} has to really happen: {JsonSerializer.Serialize(body)}");
                        if (body != null) value = JsonSerializer.SerializeToElement(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    });
                }
                finally { accessor.HttpContext = null; }
            }
            var rows = (await World.LogAsync()).Where(e => !before.Contains(S(e, "id"))).ToList();
            return (value, rows);
        }

        public void Dispose() => Graph.Dispose();
    }

    private static T Given<T>(IServiceProvider sp) where T : notnull => sp.GetRequiredService<T>();

    private static T For<T>(T controller, HttpContext ctx) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = ctx };
        return controller;
    }

    private static void ShouldName((JsonElement Value, List<JsonElement> Rows) done, string action, params (string Id, string Name)[] resources)
    {
        done.Rows.Select(e => (S(e, "resourceId"), S(e, "resourceName"))).Should().BeEquivalentTo(resources, $"{action} names what it acted on, once each; rows: {string.Join(", ", done.Rows.Select(e => $"{S(e, "action")} {S(e, "kind")} {S(e, "result")}").Select(x => x.Replace("{", "").Replace("}", "")))}");
        done.Rows.Should().OnlyContain(e => S(e, "action") == action && S(e, "actorType") == "agent" && S(e, "result") == "success");
    }

    private static ExplorerController Explorer(IServiceProvider sp, HttpContext ctx)
    {
        var db = Given<AppDbContext>(sp);
        var inference = new SemanticInferenceService(db, null!, null!, null!, null!, null!, null!, null!);
        return For(new ExplorerController(null!, db, null!, null!, inference, Given<ICurrentUserContext>(sp), Given<IResourceGrantService>(sp),
            Given<IResourceGrantEmbedService>(sp), Given<IResourceAccessEvaluator>(sp), Given<IEffectivePermissionsService>(sp)), ctx);
    }

    private static ExplorerCreateModel SavedQuery(string name) =>
        new() { Name = name, Input = "select 'factory-test-secret'", Source = new() { From = "connection", Entity = "999" } };

    [Fact]
    public async Task Saved_query_create_change_share_and_delete_by_an_agent_each_name_the_query()
    {
        using var r = new Resources();
        var ids = new List<string>();
        foreach (var name in new[] { "factory-test query A", "factory-test query B" })
        {
            var created = await r.ActAsync("Explorer", "Create", "POST", null, async (sp, ctx) => (await Explorer(sp, ctx).Create(SavedQuery(name))).Result!);
            var id = created.Value.GetProperty("data").GetProperty("id").ToString();
            ids.Add(id);
            ShouldName(created, "explorer.Create", (id, name));
        }
        var first = long.Parse(ids[0]);
        ShouldName(await r.ActAsync("Explorer", "Update", "PUT", new() { ["id"] = ids[0] },
            async (sp, ctx) => (await Explorer(sp, ctx).Update(first, SavedQuery("factory-test query A2"))).Result!), "explorer.Update", (ids[0], "factory-test query A2"));

        var shared = await r.ActAsync("Explorer", "CreateExplorerGrant", "POST", new() { ["id"] = ids[0] }, async (sp, ctx) =>
            (await Explorer(sp, ctx).CreateExplorerGrant(first, new() { Name = "factory-test share", Permissions = new() { "queriesList" }, Principals = new() { new() { From = "user", Entity = Person.ToString() } } })).Result!);
        ShouldName(shared, "grant.create", (ids[0], "factory-test query A2"));

        // the ids are in the body: two queries are two rows, each named although they are gone
        var deleted = await r.ActAsync("Explorer", "Delete", "DELETE", null, (sp, ctx) => Explorer(sp, ctx).Delete(new ExplorerDeleteModel { Queries = ids }));
        ShouldName(deleted, "explorer.Delete", (ids[0], "factory-test query A2"), (ids[1], "factory-test query B"));
        deleted.Rows.Select(e => S(e, "summary")).Should().Contain("Deleted the saved query “factory-test query B”");
        JsonSerializer.Serialize(await r.World.LogAsync()).Should().NotContain("factory-test-secret");
    }

    private static ProductsController Products(IServiceProvider sp, HttpContext ctx) =>
        For(new ProductsController((ArangoGraphService)sp.GetRequiredService<ArangoGraphService>(), Given<AppDbContext>(sp), null!, null!, null!,
            Stub.Of<IProductJobScheduler>(), null!, Given<ICurrentUserContext>(sp), Given<IResourceGrantService>(sp),
            Given<IResourceGrantEmbedService>(sp), Given<IResourceAccessEvaluator>(sp), Given<IEffectivePermissionsService>(sp)), ctx);

    private static JsonElement Product(string name) =>
        JsonSerializer.SerializeToElement(new { name, note = "factory-test note", status = "draft", assets = new[] { "900" } });

    [Fact]
    public async Task Product_create_change_share_and_delete_by_an_agent_each_name_the_product()
    {
        using var r = new Resources();
        await r.SaveAsync(new ProductDB { Id = 900, CompanyId = Company, OwnerId = Agent, Kit = "asset", Name = "factory-test asset", Status = "draft" });
        var ids = new List<string>();
        foreach (var name in new[] { "factory-test product A", "factory-test product B" })
        {
            var created = await r.ActAsync("Products", "Create", "POST", null, async (sp, ctx) => (await Products(sp, ctx).Create("360", Product(name))).Result!);
            var id = created.Value.GetProperty("data").GetProperty("id").ToString();
            ids.Add(id);
            ShouldName(created, "products.Create", (id, name));
        }
        var first = long.Parse(ids[0]);
        ShouldName(await r.ActAsync("Products", "Update", "PUT", new() { ["id"] = ids[0] },
            async (sp, ctx) => (await Products(sp, ctx).Update(first, "360", Product("factory-test product A2"))).Result!), "products.Update", (ids[0], "factory-test product A2"));

        ShouldName(await r.ActAsync("Products", "CreateProductGrant", "POST", new() { ["id"] = ids[0] }, async (sp, ctx) =>
            (await Products(sp, ctx).CreateProductGrant(first, new() { Name = "factory-test share", Permissions = new() { "productDetailsRead" }, Principals = new() { new() { From = "user", Entity = Person.ToString() } } })).Result!),
            "grant.create", (ids[0], "factory-test product A2"));

        ShouldName(await r.ActAsync("Products", "Delete", "DELETE", null, (sp, ctx) => Products(sp, ctx).Delete(new ProductDeletePayload { Products = ids })),
            "products.Delete", (ids[0], "factory-test product A2"), (ids[1], "factory-test product B"));
    }

    private static BiController Boards(IServiceProvider sp, HttpContext ctx)
    {
        // no sources and no pictures: the dashboard job service is passed through without being used
        var jobs = (DashboardJobService)RuntimeHelpers.GetUninitializedObject(typeof(DashboardJobService));
        return For(new BiController(Given<AppDbContext>(sp), sp.GetRequiredService<ArangoGraphService>(), NullLogger<BiController>.Instance, null!, null!, null!, jobs,
            Stub.Of<IDashboardJobScheduler>(), Given<IResourceGrantService>(sp), Given<IResourceGrantEmbedService>(sp), Given<IResourceAccessEvaluator>(sp),
            Given<IEffectivePermissionsService>(sp), Given<ICurrentUserContext>(sp), null!), ctx);
    }

    private static BoardGenRequest Board(string name) => new() { Name = name, Widgets = new(), Sources = new() };

    [Fact]
    public async Task Board_create_change_share_and_delete_by_an_agent_each_name_the_board()
    {
        using var r = new Resources();
        var ids = new List<string>();
        foreach (var name in new[] { "factory-test board A", "factory-test board B" })
        {
            var created = await r.ActAsync("Bi", "SaveBoard", "POST", null, (sp, ctx) => Boards(sp, ctx).SaveBoard(Board(name)));
            var id = created.Value.GetProperty("meta").GetProperty("id").GetString()!;
            ids.Add(id);
            ShouldName(created, "bi.SaveBoard", (id, name));
        }
        ShouldName(await r.ActAsync("Bi", "UpdateBoard", "PUT", new() { ["id"] = ids[0] }, (sp, ctx) => Boards(sp, ctx).UpdateBoard(ids[0], Board("factory-test board A2"))),
            "bi.UpdateBoard", (ids[0], "factory-test board A2"));

        var shared = await r.ActAsync("Bi", "CreateBiBoardGrant", "POST", new() { ["id"] = ids[0] }, async (sp, ctx) =>
            (await Boards(sp, ctx).CreateBiBoardGrant(ids[0], new() { Name = "factory-test share", Permissions = new() { "biBoardDetailsRead" }, Principals = new() { new() { From = "user", Entity = Person.ToString() } } })).Result!);
        var grant = shared.Rows.Should().ContainSingle().Subject;
        (S(grant, "action"), S(grant, "resourceId"), S(grant, "result"), S(grant, "actorType")).Should().Be(("grant.create", ids[0], "success", "agent"));

        // one board that isn't there: it gets its own row, as failed
        var deleted = await r.ActAsync("Bi", "DeleteBoards", "DELETE", null, (sp, ctx) =>
            Boards(sp, ctx).DeleteBoards(new BoardDeletePayload { Boards = new() { ids[0], ids[1], "999" } }));
        deleted.Rows.Select(e => (S(e, "resourceId"), S(e, "resourceName"), S(e, "result"))).Should().BeEquivalentTo(new[]
        {
            (ids[0], "factory-test board A2", "success"), (ids[1], "factory-test board B", "success"), ("999", "", "failed"),
        });
        deleted.Rows.Should().OnlyContain(e => S(e, "action") == "bi.DeleteBoards" && S(e, "actorType") == "agent");
    }

    // ---- A3: a query is one row

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_Explorer_query_by_an_agent_is_one_row_and_a_refused_check_keeps_its_own(bool succeeds)
    {
        using var r = new Resources();
        await r.SaveAsync(new ConnectionDB { Id = 3, CompanyId = Company, Name = "factory-test warehouse", Type = "database", Status = "active", Note = "-", PlatformName = "postgres", Resource = new(), Auth = new() });
        var done = await r.ActAsync("Repository", "ExecuteRepositoryQuery", "POST", new() { ["id"] = "orders" }, async (sp, ctx) =>
        {
            ((ClaimsIdentity)ctx.User.Identity!).AddClaim(new Claim("scope", "repositories:repositoryQuery"));
            // the guard on the route, then what every run of SQL leaves behind (Program.cs), then a read it may not do
            var guard = new TableAccessGuard(Given<IResourceAccessEvaluator>(sp), Given<AppDbContext>(sp), Given<ICurrentUserContext>(sp));
            (await guard.DenyReasonAsync("orders", "repositoryQuery", ctx.User)).Should().BeNull();
            var log = Given<AccessEventLog>(sp);
            await log.WriteAsync(Company, "Connection", "3", Agent, "query.run", succeeds, succeeds ? "ok" : "failed",
                detail: "sql#abc · select 'factory-test-secret'", collapse: false);
            if (!succeeds) await log.WriteAsync(Company, "product", "5", Agent, "productQuery", false, "not-granted");
            return new OkResult();
        });

        var query = done.Rows.Should().ContainSingle(e => S(e, "action") == "query.run").Subject;
        (S(query, "kind"), S(query, "resourceId"), S(query, "result")).Should().Be(("connection", "3", succeeds ? "success" : "failed"));
        S(query, "detail").Should().Be("sql#abc · table orders", "the table the query was allowed to read is named on its row");
        if (succeeds) done.Rows.Should().HaveCount(1);
        else done.Rows.Should().HaveCount(2).And.ContainSingle(e => S(e, "action") == "productQuery" && S(e, "result") == "denied");
    }

    [Fact]
    public async Task An_ontology_action_request_by_an_agent_is_one_row_naming_the_action()
    {
        using var r = new Resources();
        await r.SaveAsync(new ProductDB { Id = 901, CompanyId = Company, OwnerId = Agent, Kit = "asset", Name = "factory-test orders", Status = "draft" });
        var ontology = new OntologyVertex
        {
            Key = "ontology_901",
            Content = new BusinessOntology
            {
                Entities = new() { new() { Id = "order", Name = "Order" } },
                Actions = new() { new() { Id = "hold", Name = "factory-test hold", EntityId = "order", Fields = new() { new() { Column = "status" } } } },
            },
        };
        r.Graph.Documents["Ontology/ontology_901"] = JsonSerializer.SerializeToNode(ontology, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        // the source table: one row, not yet on hold
        var data = Stub.Of<IOntologyGraphExplorerService>(m => m.Name switch
        {
            "ActionTargetAsync" => Task.FromResult(new OntologyGraphExplorerService.ActionTarget(null!, "postgres", "t", "orders", new List<Models.Graph.ColumnVertex>(), "id")),
            "ReadActionRowAsync" => Task.FromResult(new Dictionary<string, object> { ["status"] = "open" }),
            _ => null,
        });

        var done = await r.ActAsync("OntologyActions", "Run", "POST", new() { ["id"] = "901", ["actionId"] = "hold" }, async (sp, ctx) =>
        {
            var service = new OntologyActionService(sp.GetRequiredService<ArangoGraphService>(), Given<AppDbContext>(sp), data, Given<ICurrentUserContext>(sp),
                null!, new ConfigurationBuilder().Build(), NullLogger<OntologyActionService>.Instance);
            return await For(new OntologyActionsController(service, Given<IResourceAccessEvaluator>(sp)), ctx)
                .Run(901, "hold", new ActionRunRequest { Key = "1", Values = new() { ["status"] = "held" } }, default);
        });

        var e = done.Rows.Should().ContainSingle("the request is one row").Subject;
        (S(e, "action"), S(e, "kind"), S(e, "resourceId"), S(e, "result"), S(e, "actorType"))
            .Should().Be(("ontologyactions.Run", "ontologyaction", "hold", "success", "agent"));
        S(e, "resourceName").Should().Be("factory-test hold");
        S(e, "detail").Should().Contain("\"product\":\"901\"", "the product the request was made on stays on the record");
    }
}
