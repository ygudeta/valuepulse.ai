using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Thread deletes by people are recorded in the audit log (N28). Real controller, graph service, event writer, agent
/// recorder and Audit log API; an in-memory database and a small stand-in for ArangoDB.
/// </summary>
public sealed class ThreadDeleteAuditTests : IDisposable
{
    private const long Me = 1, Other = 2, Stranger = 3, Agent = 100, Company = 10, OtherCompany = 99;
    private const string Title = "factory-test SECRET-TITLE", Note = "factory-test SECRET-NOTE", Talk = "factory-test SECRET-QUESTION";

    private sealed record Ctx(long UserId, long CompanyId) : ICurrentUserContext
    {
        public long RoleId => 1;
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public bool On;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            On ? throw new InvalidOperationException("audit store is down") : ValueTask.FromResult(result);
    }

    private readonly HttpListener _arango = new();
    private readonly ArangoGraphService _graph;
    private readonly Dictionary<string, (long Owner, long Company)> _threads = new()
    {
        ["mine"] = (Me, Company),
        ["mine2"] = (Me, Company),
        ["theirs"] = (Other, Company),
        ["elsewhere"] = (Stranger, OtherCompany),
        ["bots"] = (Agent, Company),
        ["bots2"] = (Agent, Company),
    };
    private readonly List<string> _removes = new();
    private bool _removeFails;
    private readonly FailingSave _auditDown = new();
    private readonly ServiceProvider _services;

    public ThreadDeleteAuditTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();
        _arango.Prefixes.Add(url);
        _arango.Start();
        _ = Task.Run(ServeAsync);
        _graph = new ArangoGraphService(url, "test", "test", "test", NullLogger<ArangoGraphService>.Instance);

        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database).AddInterceptors(_auditDown));
        services.AddScoped<AccessEventLog>();
        _services = services.BuildServiceProvider();

        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (id, company, kind, name) in new[]
        {
            (Me, Company, "user", "Olivia Owner"), (Other, Company, "user", "Bo Other"),
            (Stranger, OtherCompany, "user", "Sam Stranger"), (Agent, Company, "service", "factory-test Scribe (AI agent)"),
        })
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _arango.Close();
        _services.Dispose();
    }

    private async Task ServeAsync()
    {
        while (_arango.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _arango.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }

            var body = await new StreamReader(ctx.Request.InputStream).ReadToEndAsync();
            var status = 201;
            string answer;
            if (body.Contains("REMOVE"))
            {
                _removes.Add(body);
                if (_removeFails) status = 500;
                answer = _removeFails
                    ? "{\"error\":true,\"code\":500,\"errorNum\":4,\"errorMessage\":\"boom\"}"
                    : "{\"result\":[],\"hasMore\":false,\"error\":false,\"code\":201}";
            }
            else
            {
                var id = JsonDocument.Parse(body).RootElement.GetProperty("bindVars").GetProperty("threadId").GetString()!;
                var found = _threads.TryGetValue(id, out var t)
                    ? JsonSerializer.Serialize(new[] { new { _key = id, ownerId = t.Owner, companyId = t.Company, name = Title, note = Note, conversations = new[] { new { type = "prompt", text = Talk } } } })
                    : "[]";
                answer = $"{{\"result\":{found},\"hasMore\":false,\"error\":false,\"code\":201}}";
            }

            var bytes = Encoding.UTF8.GetBytes(answer);
            ctx.Response.ContentType = "application/json";
            ctx.Response.StatusCode = status;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
    }

    private static ClaimsPrincipal Principal(long id, long company) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim("company_id", company.ToString()),
        new Claim("principal_type", id == Agent ? "service" : "user"),
    }, "test"));

    /// <summary>One delete request by <paramref name="who"/>, through the agent recorder as in the running API.</summary>
    private async Task<IActionResult> Request(long who, long company, string[] ids, bool single)
    {
        using var scope = _services.CreateScope();
        var services = scope.ServiceProvider;
        var ctx = new DefaultHttpContext { RequestServices = services, User = Principal(who, company) };
        ctx.Request.Method = "DELETE";
        if (single) ctx.Request.RouteValues["id"] = ids[0];
        var action = new ControllerActionDescriptor
        {
            ControllerName = "Threads",
            ActionName = single ? "Delete" : "DeleteMany",
            AttributeRouteInfo = new AttributeRouteInfo { Template = single ? "threads/{id}" : "threads" },
        };
        ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(action), action.ActionName));
        var controller = new ThreadsController(_graph, services.GetRequiredService<AppDbContext>(),
            NullLogger<ThreadsController>.Instance, new Ctx(who, company), services.GetRequiredService<AccessEventLog>());
        var accessor = _services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = ctx;
        try
        {
            IActionResult result = null!;
            await AgentAudit.InvokeAsync(ctx, async c =>
            {
                result = single ? await controller.Delete(ids[0]) : await controller.DeleteMany(new ThreadDelete { Threads = ids.ToList() });
                c.Response.StatusCode = result switch { ForbidResult => 403, NotFoundResult => 404, BadRequestObjectResult => 400, _ => 204 };
            });
            return result;
        }
        finally { accessor.HttpContext = null; }
    }

    private Task<IActionResult> Delete(string id, long who = Me, long company = Company) => Request(who, company, new[] { id }, true);
    private Task<IActionResult> DeleteMany(string[] ids, long who = Me, long company = Company) => Request(who, company, ids, false);

    private async Task<List<AccessEventDb>> Rows()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
    }

    /// <summary>What an administrator of <paramref name="company"/> sees in the Audit log.</summary>
    private async Task<List<JsonElement>> AuditView(long admin, long company)
    {
        using var scope = _services.CreateScope();
        var controller = new AuditLogController(scope.ServiceProvider.GetRequiredService<AppDbContext>(), new Ctx(admin, company), null!, new ConfigurationBuilder().Build());
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy("BackofficeAdmin", p => p.RequireClaim("backoffice")));
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user, RequestServices = services.BuildServiceProvider() } };
        var ok = (await controller.List(new(null, null, null, null, null, null, null, null, Limit: 200), default)).Should().BeOfType<OkObjectResult>().Subject;
        return JsonSerializer.SerializeToElement(ok.Value).GetProperty("events").EnumerateArray().ToList();
    }

    private static (long? User, string Kind, string Id, string Action, bool Allowed, string? Via) Short(AccessEventDb r) =>
        (r.UserId, r.ResourceKind, r.ResourceId, r.Action, r.Allowed, r.Via);

    [Fact]
    public async Task A_persons_single_delete_leaves_one_allowed_row()
    {
        var before = DateTime.UtcNow;
        (await Delete("mine")).Should().BeOfType<NoContentResult>();

        var row = (await Rows()).Should().ContainSingle().Subject;
        Short(row).Should().Be((Me, "pulseiq", "mine", "threads.Delete", true, "delete"));
        row.CompanyId.Should().Be(Company);
        row.ActorType.Should().Be("user");
        row.AtUtc.Should().BeOnOrAfter(before);
    }

    [Fact]
    public async Task A_persons_bulk_delete_leaves_one_row_per_distinct_thread()
    {
        (await DeleteMany(new[] { "mine", "mine2", "mine" })).Should().BeOfType<NoContentResult>();

        (await Rows()).Select(Short).Should().Equal(
            (Me, "pulseiq", "mine", "threads.DeleteMany", true, "delete"),
            (Me, "pulseiq", "mine2", "threads.DeleteMany", true, "delete"));
    }

    [Fact]
    public async Task Each_refused_try_on_another_persons_thread_is_its_own_denied_row()
    {
        (await Delete("theirs")).Should().BeOfType<ForbidResult>();
        (await Delete("theirs")).Should().BeOfType<ForbidResult>();

        (await Rows()).Select(Short).Should().Equal(
            (Me, "pulseiq", "theirs", "threads.Delete", false, "denied"),
            (Me, "pulseiq", "theirs", "threads.Delete", false, "denied"));
        _removes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_bulk_delete_marks_every_chosen_thread_denied_and_deletes_nothing()
    {
        (await DeleteMany(new[] { "mine", "theirs" })).Should().BeOfType<ForbidResult>();

        (await Rows()).Select(Short).Should().Equal(
            (Me, "pulseiq", "mine", "threads.DeleteMany", false, "denied"),
            (Me, "pulseiq", "theirs", "threads.DeleteMany", false, "denied"));
        _removes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("bots", "bots2", null)]
    [InlineData("bots", "theirs", "denied")]
    public async Task An_agents_delete_still_leaves_exactly_one_row_per_thread(string first, string second, string? failure)
    {
        await DeleteMany(new[] { first, second }, Agent);

        var rows = await Rows();
        rows.Select(r => r.ResourceId).Should().Equal(first, second);
        rows.Should().OnlyContain(r => r.ActorType == "agent" && r.Action == "threads.DeleteMany" && r.Allowed == (failure == null) && r.Via == (failure ?? "delete"));
    }

    [Theory]
    [InlineData("bots", null)]
    [InlineData("theirs", "denied")]
    public async Task An_agents_single_delete_still_leaves_one_row(string id, string? failure)
    {
        await Delete(id, Agent);

        var row = (await Rows()).Should().ContainSingle().Subject;
        Short(row).Should().Be((Agent, "pulseiq", id, "threads.Delete", failure == null, failure ?? "delete"));
        row.ActorType.Should().Be("agent");
    }

    [Fact]
    public async Task The_audit_view_shows_each_company_only_its_own_deletes_and_refusals()
    {
        (await Delete("elsewhere", Stranger, OtherCompany)).Should().BeOfType<NoContentResult>();
        (await Delete("mine", Stranger, OtherCompany)).Should().BeOfType<ForbidResult>();
        (await DeleteMany(new[] { "mine2" }, Stranger, OtherCompany)).Should().BeOfType<ForbidResult>();

        (await AuditView(Me, Company)).Should().BeEmpty();
        var theirView = await AuditView(Stranger, OtherCompany);
        theirView.Select(e => (e.GetProperty("resourceId").GetString(), e.GetProperty("allowed").GetBoolean()))
            .Should().BeEquivalentTo(new[] { ("elsewhere", true), ("mine", false), ("mine2", false) });
    }

    [Fact]
    public async Task No_row_holds_the_title_the_description_or_the_conversation()
    {
        await Delete("mine");
        await DeleteMany(new[] { "mine2" });
        await Delete("theirs");
        await DeleteMany(new[] { "mine", "theirs" });

        var rows = await Rows();
        rows.Should().HaveCount(5).And.OnlyContain(r => r.Detail == null);
        JsonSerializer.Serialize(rows).Should().NotContain("SECRET");
    }

    [Fact]
    public async Task A_broken_audit_store_changes_nothing_about_the_delete()
    {
        _auditDown.On = true;

        (await Delete("mine")).Should().BeOfType<NoContentResult>();
        (await DeleteMany(new[] { "mine", "mine2" })).Should().BeOfType<NoContentResult>();
        (await Delete("theirs")).Should().BeOfType<ForbidResult>();
        (await DeleteMany(new[] { "mine", "theirs" })).Should().BeOfType<ForbidResult>();

        _removes.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_delete_that_fails_is_never_recorded_as_allowed(bool single)
    {
        _removeFails = true;

        var act = () => single ? Delete("mine") : DeleteMany(new[] { "mine", "mine2" });
        await act.Should().ThrowAsync<Exception>();

        var rows = await Rows();
        rows.Should().HaveCount(single ? 1 : 2).And.OnlyContain(r => !r.Allowed && r.Via == "failed");
    }

    [Fact]
    public async Task An_unknown_id_is_denied_once_per_distinct_id_and_a_request_without_ids_leaves_nothing()
    {
        (await Delete("no-such")).Should().BeOfType<NotFoundResult>();
        (await DeleteMany(new[] { "gone", "gone", "mine" })).Should().BeOfType<NotFoundResult>();
        (await DeleteMany(Array.Empty<string>())).Should().BeOfType<BadRequestObjectResult>();
        (await DeleteMany(new[] { " " })).Should().BeOfType<BadRequestObjectResult>();

        (await Rows()).Select(r => (r.ResourceId, r.Allowed)).Should().Equal(("no-such", false), ("gone", false), ("mine", false));
        _removes.Should().BeEmpty();
    }
}
