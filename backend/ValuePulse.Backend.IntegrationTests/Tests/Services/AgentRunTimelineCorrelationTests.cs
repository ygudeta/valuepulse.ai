using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.Approvals;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The run timeline puts an agent's ordinary tool calls and approval requests under the event it has claimed (no event id
/// is passed), reads an approval's decision when the timeline is read, keeps to one agent, stores counts not rows, and
/// is cleaned up by the scheduled worker. In-memory database.
/// </summary>
public class AgentRunTimelineCorrelationTests
{
    private const long Company = 10, Person = 1, Agent = 2, OtherAgent = 3, Colleague = 5;

    private sealed record Caller(long UserId, long CompanyId) : ICurrentUserContext { public long RoleId => 1; }

    private sealed class People : IApprovalPeople
    {
        public Task<Dictionary<long, ApprovalPerson>> LoadAsync(long companyId, IEnumerable<long>? only = null)
        {
            var all = new Dictionary<long, ApprovalPerson>
            {
                [Agent] = new(Agent, "Ada (AI agent)", "service", true, true, false, Array.Empty<long>()),
                [Colleague] = new(Colleague, "Cam", "person", true, false, true, Array.Empty<long>()),
            };
            return Task.FromResult(all.Where(x => only == null || only.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));
        }
    }

    private sealed class Quiet : IApprovalNotifier
    {
        public Task<string?> ChatAsync(long c, long from, long to, string text, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> MailAsync(long c, long from, long to, string s, string intro, string link, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Evidence : IApprovalEvidence
    {
        public Task<bool> ExistsAsync(long c, string type, string reference, CancellationToken ct) => Task.FromResult(true);
        public Task<EvidenceState> CheckAsync(long c, ClaimsPrincipal v, long id, string type, string reference, CancellationToken ct) =>
            Task.FromResult(new EvidenceState(true, "/open/" + reference, "name"));
    }

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public required ServiceProvider Services { get; init; }
        public AgentEventService Events => Services.GetRequiredService<AgentEventService>();
    }

    private static async Task<World> MakeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db);
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        services.AddSingleton(audit);
        services.AddSingleton<AgentEventService>();
        services.AddSingleton<AgentRunRecorder>();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(new ApprovalService(db, new People(), new Quiet(), new Evidence(), audit, new ConfigurationBuilder().Build()));
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind) =>
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        User(Person, "Pat", "person");
        User(Agent, "Ada (AI agent)", "service");
        User(OtherAgent, "Otto (AI agent)", "service");
        User(Colleague, "Cam", "person");
        foreach (var a in new[] { Agent, OtherAgent })
        {
            db.AgentProfiles.Add(new AgentProfileDb { UserId = a, CompanyId = Company, ScheduleOn = true, RatePerHour = 100 });
            db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = a, CompanyId = Company, ClientId = "factory-test-" + a, OwnerUserId = Colleague });
        }
        await db.SaveChangesAsync();
        return new World { Db = db, Services = services.BuildServiceProvider() };
    }

    private static async Task<AgentEventDb> ClaimedAsync(World w, long agent = Agent)
    {
        var e = (await w.Events.EnqueueAsync(Company, agent, new AgentTrigger("schedule", Person, "factory-test run", "go")))!;
        await w.Events.ClaimAsync(agent, e.Id, null, default);
        return e;
    }

    private static ClaimsPrincipal AgentToken(long agent = Agent) => new(new ClaimsIdentity(new[]
    {
        new Claim("principal_type", "service"), new Claim(ClaimTypes.NameIdentifier, agent.ToString()), new Claim("company_id", Company.ToString()),
    }, "test"));

    private static AgentAdminController Page(World w) =>
        new(w.Db, new Caller(Colleague, Company), w.Events, new EphemeralDataProtectionProvider(), w.Services)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test")) } },
        };

    private static async Task<JsonElement> StepsAsync(World w, long eventId)
    {
        var ok = (OkObjectResult)await Page(w).Steps(Agent, eventId, default);
        return JsonSerializer.SerializeToElement(ok.Value).GetProperty("steps").Clone();
    }

    private static OntologyMcpController Mcp(World w) =>
        new(null!, null!, null!, null!, null!, w.Db, new Caller(Agent, Company))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = AgentToken(), RequestServices = w.Services } },
        };

    private static JsonElement Rpc(string tool, string args = "{}") =>
        JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{{\"name\":\"{tool}\",\"arguments\":{args}}}}}").RootElement.Clone();

    [Fact]
    public async Task An_mcp_tool_call_without_an_event_id_lands_in_the_claimed_events_timeline()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        // a plain MCP request: nothing in it names the event
        (await Mcp(w).Post(Rpc("list_products"), default)).Should().BeOfType<ContentResult>();
        (await Mcp(w).Post(Rpc("no_such_tool"), default)).Should().BeOfType<ContentResult>();

        var steps = await StepsAsync(w, e.Id);
        steps.EnumerateArray().Select(s => s.GetProperty("kind").GetString()).Should().Equal("claimed", "call", "call");
        steps[1].GetProperty("tool").GetString().Should().Be("list_products");
        steps[1].GetProperty("outcome").GetString().Should().Be("ok");
        steps[1].GetProperty("rows").GetInt32().Should().Be(0);
        (steps[2].GetProperty("tool").GetString(), steps[2].GetProperty("outcome").GetString(), steps[2].GetProperty("errorCode").GetString())
            .Should().Be(("no_such_tool", "failed", "invalid_input"));
    }

    [Fact]
    public async Task An_approval_asked_for_during_a_run_is_in_its_timeline_with_the_decision_as_it_is_now()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        var approvals = new ApprovalsController(w.Services.GetRequiredService<ApprovalService>(), new Caller(Agent, Company))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = AgentToken(), RequestServices = w.Services } },
        };
        var input = new ApprovalInput("factory-test private title", "because", "merge", "low", "merge branch x", null,
            new List<long> { Colleague }, null, DateTime.UtcNow.AddHours(1), null);
        (await approvals.Create(input, default)).Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(201);
        var request = await w.Db.ApprovalRequests.AsNoTracking().SingleAsync();

        var pending = (await StepsAsync(w, e.Id))[1];
        pending.GetProperty("kind").GetString().Should().Be("approval");
        pending.GetProperty("target").GetProperty("id").GetString().Should().Be(request.Id.ToString());
        pending.GetProperty("approval").GetProperty("status").GetString().Should().Be("pending");
        pending.GetProperty("approval").GetProperty("decidedBy").ValueKind.Should().Be(JsonValueKind.Null);

        // decided after the step was written: the timeline shows the decision when it is read
        await w.Services.GetRequiredService<ApprovalService>().DecideAsync(new ApprovalCaller(Colleague, Company, false, new ClaimsPrincipal()),
            request.Id, true, new DecisionInput("looks fine"), default);
        var decided = (await StepsAsync(w, e.Id))[1];
        decided.GetProperty("approval").GetProperty("status").GetString().Should().Be("approved");
        decided.GetProperty("approval").GetProperty("decidedBy").GetString().Should().Be("Cam");
        decided.ToString().Should().NotContain("private title");
    }

    [Fact]
    public async Task The_timeline_never_shows_another_agents_steps_even_under_the_same_event_id()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        // a row that names this event but belongs to another agent (inconsistent data) is not this agent's step
        w.Db.AgentRunSteps.Add(new AgentRunStepDb { CompanyId = Company, AgentId = OtherAgent, EventId = e.Id, Sequence = 2, Kind = "call", Tool = "other_agents_tool" });
        await w.Db.SaveChangesAsync();
        // and another agent's own run, recorded the ordinary way, stays under its own event
        await ClaimedAsync(w, OtherAgent);
        await w.Services.GetRequiredService<AgentRunRecorder>().RecordAsync(Company, OtherAgent, new AgentStep("call", Tool: "otto_call"));

        var steps = await StepsAsync(w, e.Id);
        steps.EnumerateArray().Select(s => s.GetProperty("kind").GetString()).Should().Equal("claimed");
        steps.ToString().Should().NotContain("other_agents_tool").And.NotContain("otto_call");
    }

    [Fact]
    public async Task A_tool_result_with_row_values_stores_the_count_and_never_a_value()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        const string Value = "factory-test-passenger-Jane-Doe";
        var text = JsonSerializer.Serialize(new
        {
            entity = "Passenger", total = 3,
            rows = new[] { new { name = Value, seat = "12A" }, new { name = Value + "-2", seat = "12B" }, new { name = Value + "-3", seat = "12C" } },
        });
        var result = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = false };
        var args = JsonDocument.Parse($"{{\"product_id\":7,\"entity\":\"{Value}\"}}").RootElement;

        var (kind, id, rows) = AgentToolMeta.Of("get_rows", args, result);
        (kind, id, rows).Should().Be(("product", "7", 3));
        await w.Services.GetRequiredService<AgentRunRecorder>().RecordAsync(Company, Agent,
            new AgentStep("call", Tool: "get_rows", TargetKind: kind, TargetId: id, Rows: rows));

        var stored = JsonSerializer.Serialize(w.Db.AgentRunSteps.AsNoTracking().ToList());
        stored.Should().NotContain("Jane").And.NotContain("12A").And.NotContain("Passenger");
        w.Db.AgentRunSteps.Single(s => s.Kind == "call" && s.EventId == e.Id).Rows.Should().Be(3);

        // other answer shapes are counted too; an "id" that is free text is never kept as a target
        AgentToolMeta.Of("ask", default, Wrap(new { answer = Value, ranking = new { top = new[] { new { name = Value, value = 1 }, new { name = "b", value = 2 } } } }))
            .Should().Be(((string?)null, (string?)null, (int?)2));
        AgentToolMeta.Of("create_document", default, Wrap(new { id = $"{Value} with spaces" })).Id.Should().BeNull();
        AgentToolMeta.Of("create_document", default, Wrap(new { id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301" })).Should()
            .Be(("document", "3f2504e0-4f89-11d3-9a0c-0305e82c3301", (int?)null));
    }

    private static JsonObject Wrap(object value) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = JsonSerializer.Serialize(value) }), ["isError"] = false,
    };

    [Fact]
    public async Task The_scheduled_worker_removes_steps_older_than_30_days()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        w.Db.AgentRunSteps.Add(new AgentRunStepDb { CompanyId = Company, AgentId = Agent, EventId = e.Id, Sequence = 9, Kind = "call", CreatedAt = DateTime.UtcNow.AddDays(-31) });
        await w.Db.SaveChangesAsync();

        // the worker that runs in production, started as the host starts it (nothing calls TickAsync by hand here)
        using var worker = new AgentScheduleWorker(w.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AgentScheduleWorker>.Instance);
        await ((IHostedService)worker).StartAsync(default);
        try
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (await w.Db.AgentRunSteps.AnyAsync(s => s.Sequence == 9) && DateTime.UtcNow < until) await Task.Delay(250);
        }
        finally { await ((IHostedService)worker).StopAsync(default); }
        w.Db.AgentRunSteps.Select(s => s.Sequence).ToList().Should().Equal(1);
    }

    [Fact]
    public void Program_registers_the_recorder_and_the_scheduled_worker()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ValuePulse.Backend", "Program.cs"))) dir = dir.Parent;
        dir.Should().NotBeNull();
        var program = File.ReadAllText(Path.Combine(dir!.FullName, "ValuePulse.Backend", "Program.cs"));
        program.Should().Contain("AddHostedService<ValuePulse.Backend.API.Services.Agents.AgentScheduleWorker>()")
            .And.Contain("AddSingleton<ValuePulse.Backend.API.Services.Agents.AgentRunRecorder>()");
        // controllers stay per request (a controller field such as the refusal flag is never shared between calls)
        program.Should().NotContain("AddControllersAsServices");
    }
}
