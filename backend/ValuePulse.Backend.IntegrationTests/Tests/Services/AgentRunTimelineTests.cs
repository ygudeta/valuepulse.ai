using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Agents;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The agent run timeline: steps are written by the server, hold metadata only, are shown to the right people and expire. In-memory database.</summary>
public class AgentRunTimelineTests
{
    private const long Company = 10, Person = 1, Agent = 2, Colleague = 5, Stranger = 6;
    private const string Secret = "factory-test-secret-sk-123";

    private sealed record Caller(long UserId, long CompanyId) : ICurrentUserContext { public long RoleId => 1; }

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public required IServiceProvider Services { get; init; }
        public AgentEventService Events => Services.GetRequiredService<AgentEventService>();
        public AgentRunRecorder Recorder => Services.GetRequiredService<AgentRunRecorder>();
    }

    private static async Task<World> MakeAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<AppDbContext>(db);
        services.AddSingleton(new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance));
        services.AddSingleton<AgentEventService>();
        services.AddSingleton<AgentRunRecorder>();
        services.AddSingleton(new AgentSpend(db, null!));
        services.AddSingleton(_ => new WorkIqService(db, null!, null!, null!));
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind) =>
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        User(Person, "Pat", "person");
        User(Agent, "Ada (AI agent)", "service");
        User(Colleague, "Cam", "person");
        User(Stranger, "Sam", "person");
        db.AgentProfiles.Add(new AgentProfileDb { UserId = Agent, CompanyId = Company, ScheduleOn = true, RatePerHour = 100 });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Company, ClientId = "factory-test", OwnerUserId = Colleague });
        await db.SaveChangesAsync();
        return new World { Db = db, Services = services.BuildServiceProvider() };
    }

    private static async Task<AgentEventDb> ClaimedAsync(World w)
    {
        var e = (await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("schedule", Person, "factory-test run", "go")))!;
        await w.Events.ClaimAsync(Agent, e.Id, null, default);
        return e;
    }

    private static AgentAdminController Page(World w, long user, params Claim[] claims) =>
        new(w.Db, new Caller(user, Company), w.Events, new EphemeralDataProtectionProvider(), w.Services)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };

    private static async Task<JsonElement> StepsAsync(AgentAdminController page, long eventId)
    {
        var ok = (OkObjectResult)await page.Steps(Agent, eventId, default);
        return JsonSerializer.SerializeToElement(ok.Value).GetProperty("steps").Clone();
    }

    [Fact]
    public async Task A_run_starts_with_claimed_and_ends_with_the_reply_with_the_calls_in_order()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", Tool: "list_products", TargetKind: "product", TargetId: "7", DurationMs: 12, Rows: 3));
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", "refused", Tool: "get_rows", ErrorCode: "not_allowed", DurationMs: 4));
        await w.Events.ReplyAsync(Agent, e.Id, $"factory-test {Secret} answer", null, default);

        var steps = await StepsAsync(Page(w, Colleague), e.Id);
        steps.EnumerateArray().Select(s => s.GetProperty("kind").GetString()).Should().Equal("claimed", "call", "call", "reply");
        steps.EnumerateArray().Select(s => s.GetProperty("sequence").GetInt32()).Should().Equal(1, 2, 3, 4);
        var refused = steps[2];
        (refused.GetProperty("outcome").GetString(), refused.GetProperty("errorCode").GetString()).Should().Be(("refused", "not_allowed"));
        // nothing was recorded for cost or tokens, so nothing is made up
        steps[1].GetProperty("costUsd").ValueKind.Should().Be(JsonValueKind.Null);
        steps[1].GetProperty("inputTokens").ValueKind.Should().Be(JsonValueKind.Null);
        steps[1].GetProperty("rows").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task A_call_carries_the_tokens_and_cost_the_server_logged_for_that_agent_while_it_ran_and_nothing_else()
    {
        var w = await MakeAsync();
        await ClaimedAsync(w);
        var from = DateTime.UtcNow.AddSeconds(-5);
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Company, UserId = Agent, InputTokens = 100, OutputTokens = 40, EstimatedTotalCost = 0.25m, CreatedAt = DateTime.UtcNow.AddSeconds(-2) });
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Company, UserId = Agent, InputTokens = 50, OutputTokens = 10, EstimatedTotalCost = 0.05m, CreatedAt = DateTime.UtcNow.AddSeconds(-1) });
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Company, UserId = Colleague, InputTokens = 999, OutputTokens = 999, EstimatedTotalCost = 9m, CreatedAt = DateTime.UtcNow.AddSeconds(-1) });
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb { CompanyId = Company, UserId = Agent, InputTokens = 777, OutputTokens = 777, EstimatedTotalCost = 7m, CreatedAt = from.AddMinutes(-10) });
        await w.Db.SaveChangesAsync();
        // a figure the caller supplies is never used; the server's own records are
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", Tool: "ask", UsageFrom: from));
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", Tool: "list_products", UsageFrom: DateTime.UtcNow.AddSeconds(1)));

        var calls = w.Db.AgentRunSteps.Where(s => s.Kind == "call").OrderBy(s => s.Sequence).ToList();
        (calls[0].InputTokens, calls[0].OutputTokens, calls[0].CostUsd).Should().Be((150, 50, 0.30m));
        (calls[1].InputTokens, calls[1].OutputTokens, calls[1].CostUsd).Should().Be((null, null, null));
    }

    [Fact]
    public async Task A_reply_is_one_ok_step_with_its_duration()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        await w.Events.ReplyAsync(Agent, e.Id, "factory-test ok", null, default);
        w.Db.AgentRunSteps.Single(s => s.Kind == "reply").Outcome.Should().Be("ok");
    }

    [Fact]
    public async Task Nothing_is_recorded_without_a_claimed_event_or_for_someone_elses_event_and_the_agents_own_claims_add_nothing()
    {
        var w = await MakeAsync();
        var queued = (await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("schedule", Person, "factory-test run", "go")))!;
        // not claimed yet: no step
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", Tool: "ask"));
        // another agent, another company: no step on this event
        await w.Recorder.RecordAsync(Company, Stranger, new AgentStep("call", Tool: "ask"), queued.Id);
        await w.Recorder.RecordAsync(99, Agent, new AgentStep("call", Tool: "ask"), queued.Id);
        w.Db.AgentRunSteps.Should().BeEmpty();

        await w.Events.ClaimAsync(Agent, queued.Id, null, default);
        // a request that carries its own "steps", "cost" and "duration" is only a request: the middleware reads none of it
        var token = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("principal_type", "service"), new Claim(ClaimTypes.NameIdentifier, Agent.ToString()), new Claim("company_id", Company.ToString()),
        }, "test"));
        var http = new DefaultHttpContext { User = token, RequestServices = w.Services };
        http.Request.Method = "POST";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"steps\":[{\"tool\":\"forged\",\"cost\":9}],\"cost\":9,\"duration\":1}"));
        await AgentAudit.InvokeAsync(http, _ => Task.CompletedTask);
        var mine = w.Db.AgentRunSteps.AsEnumerable().Where(s => s.Kind == "call").ToList();
        mine.Should().ContainSingle();
        mine[0].Tool.Should().NotBe("forged");
        (mine[0].CostUsd, mine[0].InputTokens, mine[0].OutputTokens).Should().Be((null, null, null));
    }

    [Fact]
    public async Task A_refused_api_request_is_a_refused_step()
    {
        var w = await MakeAsync();
        await ClaimedAsync(w);
        var token = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("principal_type", "service"), new Claim(ClaimTypes.NameIdentifier, Agent.ToString()), new Claim("company_id", Company.ToString()),
        }, "test"));
        var http = new DefaultHttpContext { User = token, RequestServices = w.Services };
        http.Request.Method = "POST";
        await AgentAudit.InvokeAsync(http, ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; });
        var step = w.Db.AgentRunSteps.Single(s => s.Kind == "call");
        (step.Outcome, step.ErrorCode).Should().Be(("refused", "not_allowed"));
    }

    [Fact]
    public async Task Steps_keep_metadata_only_never_a_body_a_secret_or_error_text()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        // whatever text reaches the recorder as a tool name or code is cut to a fixed word
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", "failed", Tool: $"ask {Secret} body", ErrorCode: $"timeout while reading {Secret}"));
        await w.Events.ReplyAsync(Agent, e.Id, $"factory-test body text {Secret}", null, default);

        var stored = JsonSerializer.Serialize(w.Db.AgentRunSteps.AsNoTracking().ToList());
        stored.Should().NotContain(Secret).And.NotContain("body text").And.NotContain("timeout while");
        w.Db.AgentRunSteps.First(s => s.Kind == "call").Tool.Should().Be("unknown");
        w.Db.AgentRunSteps.First(s => s.Kind == "call").ErrorCode.Should().Be("failed");
        // the table has no column that could hold a body or rows: the only strings are short and fixed
        typeof(AgentRunStepDb).GetProperties().Where(p => p.PropertyType == typeof(string))
            .Select(p => p.Name).Should().BeEquivalentTo("Kind", "Tool", "TargetKind", "TargetId", "Outcome", "ErrorCode");
    }

    [Fact]
    public async Task Only_the_owner_a_supervisor_or_a_role_manager_may_read_the_timeline()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        (await Page(w, Colleague).Steps(Agent, e.Id, default)).Should().BeOfType<OkObjectResult>();
        var manager = Page(w, Person, new Claim("scope", "roles:roleUpdate"));
        (await manager.Steps(Agent, e.Id, default)).Should().BeOfType<OkObjectResult>();

        foreach (var outsider in new[] { Page(w, Stranger), Page(w, Agent, new Claim("scope", "roles:roleUpdate"), new Claim("principal_type", "service")) })
            (await outsider.Invoking(o => o.Steps(Agent, e.Id, default)).Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(403);
        // an event of another agent is not found, whoever asks
        (await manager.Invoking(o => o.Steps(Agent, 9999, default)).Should().ThrowAsync<AgentException>()).Which.Status.Should().Be(404);

        var supervisor = await w.Db.ServicePrincipals.FirstAsync();
        supervisor.SupervisorUserId = Stranger;
        await w.Db.SaveChangesAsync();
        (await Page(w, Stranger).Steps(Agent, e.Id, default)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task A_step_links_to_an_item_only_for_a_viewer_who_may_open_it()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        var file = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = Company, OwnerUserId = Person, Name = "factory-test.docx", Kind = "document" };
        w.Db.WorkIqFiles.Add(file);
        await w.Db.SaveChangesAsync();
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("call", Tool: "create_document", TargetKind: "document", TargetId: file.Id.ToString()));

        var owner = (await StepsAsync(Page(w, Person, new Claim("scope", "roles:roleUpdate")), e.Id))[1].GetProperty("target");
        owner.GetProperty("link").GetString().Should().Be($"/workiq/file/{file.Id}");
        // the agent's owner may read the run but cannot open Pat's private file: no name, no link
        var other = (await StepsAsync(Page(w, Colleague), e.Id))[1].GetProperty("target");
        other.GetProperty("link").ValueKind.Should().Be(JsonValueKind.Null);
        other.GetProperty("label").ValueKind.Should().Be(JsonValueKind.Null);
        other.GetProperty("kind").GetString().Should().Be("document");
        other.GetProperty("id").ValueKind.Should().Be(JsonValueKind.Null); // the file's id is not shown either
    }

    [Fact]
    public async Task An_approval_step_shows_who_answered_and_the_result()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        var request = new ApprovalRequestDb { CompanyId = Company, RequesterUserId = Agent, Title = "factory-test private title", Status = "approved", DecidedBy = Person };
        w.Db.ApprovalRequests.Add(request);
        await w.Db.SaveChangesAsync();
        await w.Recorder.RecordAsync(Company, Agent, new AgentStep("approval", Tool: "request_approval", TargetKind: "approval", TargetId: request.Id.ToString()));

        var step = (await StepsAsync(Page(w, Colleague), e.Id))[1];
        step.GetProperty("approval").GetProperty("status").GetString().Should().Be("approved");
        step.GetProperty("approval").GetProperty("decidedBy").GetString().Should().Be("Pat");
        step.ToString().Should().NotContain("private title");
    }

    [Fact]
    public async Task Steps_older_than_30_days_are_removed_and_newer_ones_kept()
    {
        var w = await MakeAsync();
        var e = await ClaimedAsync(w);
        w.Db.AgentRunSteps.AddRange(
            new AgentRunStepDb { CompanyId = Company, AgentId = Agent, EventId = e.Id, Sequence = 10, Kind = "call", CreatedAt = DateTime.UtcNow.AddDays(-31) },
            new AgentRunStepDb { CompanyId = Company, AgentId = Agent, EventId = e.Id, Sequence = 11, Kind = "call", CreatedAt = DateTime.UtcNow.AddDays(-29) });
        await w.Db.SaveChangesAsync();

        await w.Events.TickAsync(default);

        w.Db.AgentRunSteps.Select(s => s.Sequence).ToList().Should().BeEquivalentTo(new[] { 1, 11 }); // the claim just now and the 29-day-old one
    }
}
