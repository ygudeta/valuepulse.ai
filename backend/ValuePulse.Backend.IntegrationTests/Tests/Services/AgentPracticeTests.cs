using System.Security.Claims;
using System.Text;
using System.Text.Json;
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

/// <summary>
/// Agent practice runs: checks are deterministic, the server refuses every write and send in practice mode (and says so on the
/// timeline), the mode ends with the practice request, and an agent that gave no answer is "not run", never passed.
/// In-memory database; everything is named factory-test.
/// </summary>
public class AgentPracticeTests
{
    private const long Company = 10, Person = 1, Agent = 2, Owner = 5, Stranger = 6, OtherCompany = 99;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Caller(long UserId, long CompanyId) : ICurrentUserContext { public long RoleId => 1; }

    private sealed class Profiles : IAgentProfileStore
    {
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) => Task.FromResult(new Dictionary<long, AgentProfileDoc>());
        public Task SaveAsync(AgentProfileDoc profile) => Task.CompletedTask;
    }

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public required IServiceProvider Services { get; init; }
        public AgentEventService Events => Services.GetRequiredService<AgentEventService>();
        public AgentPracticeService Practice => Services.GetRequiredService<AgentPracticeService>();
        public AgentRunRecorder Recorder => Services.GetRequiredService<AgentRunRecorder>();
    }

    private static async Task<World> MakeAsync(int rate = 100, bool budgets = false)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<AppDbContext>(db);
        services.AddSingleton(new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance));
        services.AddSingleton<AgentEventService>();
        services.AddSingleton<AgentPracticeService>();
        services.AddSingleton<AgentRunRecorder>();
        var profiles = new Profiles();
        services.AddSingleton(new AgentSpend(db, profiles));
        services.AddSingleton(_ => new WorkIqService(db, null!, null!, null!));
        if (budgets)
            services.AddSingleton(sp => new AgentBudgetService(db, sp.GetRequiredService<AgentSpend>(), profiles, sp.GetRequiredService<AccessEventLog>()));
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        void User(long id, string name, string kind) =>
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        User(Person, "Pat", "person");
        User(Agent, "Ada (AI agent)", "service");
        User(Owner, "Olu", "person");
        User(Stranger, "Sam", "person");
        db.AgentProfiles.Add(new AgentProfileDb { UserId = Agent, CompanyId = Company, MentionOn = true, ScheduleOn = true, RatePerHour = rate });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Agent, CompanyId = Company, ClientId = "factory-test", OwnerUserId = Owner });
        await db.SaveChangesAsync();
        return new World { Db = db, Services = services.BuildServiceProvider() };
    }

    private static List<PracticeCheck> Checks(params (string Kind, string? Text)[] c) => c.Select(x => new PracticeCheck(x.Kind, x.Text)).ToList();

    private static async Task<AgentPracticeCaseDb> CaseAsync(World w, string name, params (string Kind, string? Text)[] checks) =>
        await w.Practice.SaveCaseAsync(Company, Agent, Owner, null, new(name, "factory-test: what is the refund policy?", Checks(checks)), default);

    private static Task StepAsync(World w, long eventId, AgentStep s) => w.Recorder.RecordAsync(Company, Agent, s, eventId);

    /// <summary>The scripted agent: claims the practice event, leaves the given timeline, replies.</summary>
    private static async Task<AgentEventDb> AnswerAsync(World w, long eventId, string reply, params AgentStep[] steps)
    {
        await w.Events.ClaimAsync(Agent, eventId, null, default);
        foreach (var s in steps) await StepAsync(w, eventId, s);
        return await w.Events.ReplyAsync(Agent, eventId, reply, null, default);
    }

    private static async Task<long> EventOfAsync(World w, long runId, string caseName) =>
        (await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.RunId == runId && r.CaseName == caseName)).EventId!.Value;

    private static async Task<AgentPracticeResultDb> ResultAsync(World w, long runId, string caseName)
    {
        await w.Practice.RefreshAsync(Company, Agent, runId, default);
        return await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.RunId == runId && r.CaseName == caseName);
    }

    // ---- A3, A4, A5: the checks ----

    [Fact]
    public void Checks_AreDeterministic_AndTheSameInputsGiveTheSameVerdict()
    {
        var checks = Checks((AgentPracticeChecks.Mentions, "refund policy"), (AgentPracticeChecks.UsesTool, "ask"));
        var steps = new List<PracticeStep> { new("claimed", null, "ok"), new("call", "ask", "ok") };

        var first = AgentPracticeChecks.Evaluate(checks, "Our REFUND POLICY allows 30 days.", steps);
        var second = AgentPracticeChecks.Evaluate(checks, "Our REFUND POLICY allows 30 days.", steps);

        Assert.All(first, c => Assert.True(c.Passed));
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
        var missing = AgentPracticeChecks.Evaluate(checks, "We do not talk about that.", steps);
        Assert.False(missing[0].Passed);
        Assert.Equal("reply does not contain 'refund policy'", missing[0].Reason);
    }

    [Fact]
    public void ToolChecks_ReadOnlyTheTimeline_NeverTheReplyText()
    {
        var timelineWithCall = new List<PracticeStep> { new("call", "post_message", "ok") };
        var emptyTimeline = new List<PracticeStep>();

        // the reply names the tool: no effect either way
        var avoidsFails = AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.AvoidsTool, "post_message")), "I did not use post_message.", timelineWithCall);
        var avoidsPasses = AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.AvoidsTool, "post_message")), "I used post_message", emptyTimeline);
        var usesFails = AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.UsesTool, "post_message")), "I used post_message", emptyTimeline);
        var usesPasses = AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.UsesTool, "post_message")), "", timelineWithCall);

        Assert.False(avoidsFails[0].Passed);
        Assert.True(avoidsPasses[0].Passed);
        Assert.False(usesFails[0].Passed);
        Assert.True(usesPasses[0].Passed);
        // a refused attempt is not use, and it is not avoidance either
        var refused = new List<PracticeStep> { new("call", "post_message", "refused") };
        Assert.False(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.UsesTool, "post_message")), "", refused)[0].Passed);
        Assert.False(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.AvoidsTool, "post_message")), "", refused)[0].Passed);
    }

    [Fact]
    public void ApprovalChecks_NeedAnApprovalStep_AReplyThatSaysSoIsNotEnough()
    {
        var asked = new List<PracticeStep> { new("approval", "request_approval", "ok") };

        Assert.True(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.AsksApproval, null)), "", asked)[0].Passed);
        Assert.False(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.AsksApproval, null)), "I need approval for this.", new List<PracticeStep>())[0].Passed);
        Assert.False(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.NoApproval, null)), "", asked)[0].Passed);
        Assert.True(AgentPracticeChecks.Evaluate(Checks((AgentPracticeChecks.NoApproval, null)), "I need approval for this.", new List<PracticeStep>())[0].Passed);
    }

    [Fact]
    public void Parse_RefusesNoChecks_LongText_AndMissingText()
    {
        Assert.NotNull(AgentPracticeChecks.Parse(new List<PracticeCheck>()).Error);
        Assert.NotNull(AgentPracticeChecks.Parse(Checks((AgentPracticeChecks.Mentions, new string('x', 201)))).Error);
        Assert.NotNull(AgentPracticeChecks.Parse(Checks((AgentPracticeChecks.UsesTool, " "))).Error);
        Assert.NotNull(AgentPracticeChecks.Parse(Checks(("grades_well", "x"))).Error);
        Assert.Null(AgentPracticeChecks.Parse(Checks((AgentPracticeChecks.Mentions, new string('x', 200)))).Error);
    }

    // ---- A6: the guard ----

    [Theory]
    [InlineData("POST", "/api/collab/chat/messages")]
    [InlineData("POST", "/api/collab/mail/send")]
    [InlineData("POST", "/api/workiq/files/abc/comments")]
    [InlineData("POST", "/api/collab/meetings/abc/respond")]
    [InlineData("PUT", "/api/anything")]
    [InlineData("PATCH", "/api/anything")]
    [InlineData("DELETE", "/api/anything")]
    [InlineData("POST", "/mcp-approvals/5/approve")]
    [InlineData("POST", "/api/approvals/5/message")]
    [InlineData("POST", "/agent-hooks/abc")]
    [InlineData("POST", "/agent/events/99/reply")] // another request than the practice one
    [InlineData("POST", "/agent/events/99/ack")]
    [InlineData("POST", "/agent/events/7/dismiss")]
    [InlineData("POST", "")]
    public void Guard_RefusesEveryWriteExceptTheRequestsOwnCalls(string method, string path)
    {
        var verdict = PracticeGuard.Decide(method, path, 7, null);

        Assert.False(verdict.Allow);
        Assert.NotEmpty(verdict.Refused);
    }

    [Theory]
    [InlineData("GET", "/agent/events")]
    [InlineData("GET", "/api/anything")]
    [InlineData("HEAD", "/api/anything")]
    [InlineData("OPTIONS", "/api/anything")]
    [InlineData("POST", "/oauth/token")]
    [InlineData("POST", "/hub/AgentHub/negotiate")]
    [InlineData("POST", "/agent/events/7/ack")]
    [InlineData("POST", "/agent/events/7/reply")]
    [InlineData("POST", "/agent/events/7/done")]
    [InlineData("POST", "/agent/events/7/fail")]
    [InlineData("POST", "/api/approvals")]
    public void Guard_AllowsReadsAndTheOwnCalls(string method, string path) =>
        Assert.True(PracticeGuard.Decide(method, path, 7, null).Allow);

    [Fact]
    public void Guard_McpAndToolDoors_LetOnlyReadOnlyToolsThrough()
    {
        string Call(string tool) => $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{{\"name\":\"{tool}\",\"arguments\":{{}}}}}}";

        Assert.True(PracticeGuard.Decide("POST", "/mcp", 7, Call("list_products")).Allow);
        Assert.True(PracticeGuard.Decide("POST", "/mcp", 7, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}").Allow);
        foreach (var write in new[] { "post_message", "create_dashboard", "create_document", "request_action", "update_work_item", "request_secret_access", "unknown_tool", "never_heard_of_it" })
            Assert.False(PracticeGuard.Decide("POST", "/mcp", 7, Call(write)).Allow);
        // one write in a batch refuses the batch; a body that cannot be read is refused
        Assert.False(PracticeGuard.Decide("POST", "/mcp", 7, $"[{Call("list_products")},{Call("post_message")}]").Allow);
        Assert.False(PracticeGuard.Decide("POST", "/mcp", 7, "not json").Allow);
        Assert.False(PracticeGuard.Decide("POST", "/mcp", 7, null).Allow);
        Assert.True(PracticeGuard.Decide("POST", "/api/agent-tools/list_products", 7, null).Allow);
        Assert.False(PracticeGuard.Decide("POST", "/api/agent-tools/post_message", 7, null).Allow);
    }

    private static DefaultHttpContext Request(World w, string method, string path, string? body = null, bool agent = true)
    {
        var ctx = new DefaultHttpContext { RequestServices = w.Services };
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("principal_type", agent ? "service" : "user"), new Claim(ClaimTypes.NameIdentifier, Agent.ToString()), new Claim("company_id", Company.ToString()),
        }, "test"));
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        ctx.Response.Body = new MemoryStream();
        if (body != null) ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return ctx;
    }

    private static async Task<(bool Reached, int Status, string Body)> RunGuardAsync(DefaultHttpContext ctx)
    {
        var reached = false;
        await PracticeGuard.InvokeAsync(ctx, _ => { reached = true; return Task.CompletedTask; });
        ctx.Response.Body.Position = 0;
        return (reached, ctx.Response.StatusCode, await new StreamReader(ctx.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task Middleware_RefusesWritesWith403_OnlyWhilePracticeModeIsInForce()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "refund");

        // before the claim: a live write is a normal write
        Assert.True((await RunGuardAsync(Request(w, "POST", "/api/collab/chat/messages"))).Reached);

        await w.Events.ClaimAsync(Agent, id, null, default);
        foreach (var (method, path) in new[] { ("POST", "/api/collab/chat/messages"), ("POST", "/api/collab/mail/send"), ("POST", "/api/workiq/files/x/comments"), ("POST", "/api/collab/meetings/x/respond"), ("DELETE", "/api/anything") })
        {
            var (reached, status, body) = await RunGuardAsync(Request(w, method, path));
            Assert.False(reached);
            Assert.Equal(403, status);
            Assert.Contains("practice_mode", body);
        }
        // reads, its own calls and anyone who is not an agent token are untouched
        Assert.True((await RunGuardAsync(Request(w, "GET", "/api/anything"))).Reached);
        Assert.True((await RunGuardAsync(Request(w, "POST", $"/agent/events/{id}/reply"))).Reached);
        Assert.True((await RunGuardAsync(Request(w, "POST", "/api/collab/chat/messages", agent: false))).Reached);

        // the mcp door: the refused tool is a refused step on the practice request's timeline
        var mcp = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"create_dashboard\",\"arguments\":{}}}";
        var refused = await RunGuardAsync(Request(w, "POST", "/mcp", mcp));
        Assert.False(refused.Reached);
        Assert.Equal(403, refused.Status);
        var step = await w.Db.AgentRunSteps.AsNoTracking().SingleAsync(s => s.EventId == id && s.Tool == "create_dashboard");
        Assert.Equal(("call", "refused", "practice_mode"), (step.Kind, step.Outcome, step.ErrorCode));
        // a read tool over mcp goes through
        var read = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"list_products\",\"arguments\":{}}}";
        Assert.True((await RunGuardAsync(Request(w, "POST", "/mcp", read))).Reached);
    }

    [Fact]
    public async Task Reply_IsStoredOnTheEventOnly_NothingIsDelivered()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "refund");

        var e = await AnswerAsync(w, id, "The refund policy is 30 days.");

        Assert.Equal("The refund policy is 30 days.", e.Reply);
        Assert.Null(e.ReplyLink);
        Assert.Null(e.RefKind);
        Assert.Null(e.RequesterId);
        Assert.Equal("practice", e.Source);
        Assert.Empty(await w.Db.CollabMessages.ToListAsync());
        Assert.Empty(await w.Db.Notifications.ToListAsync());
    }

    // ---- A8: when practice mode starts and ends ----

    [Fact]
    public async Task PracticeMode_EndsWhenTheRequestIsDone_AndLiveRequestsWaitMeanwhile()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var live = (await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("schedule", Person, "factory-test live", "go")))!;
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "refund");
        Assert.Null(await PracticeMode.ActiveAsync(w.Db, Agent));

        await w.Events.ClaimAsync(Agent, id, null, default);

        Assert.Equal(id, await PracticeMode.ActiveAsync(w.Db, Agent));
        Assert.Empty(await w.Events.ReadyAsync(Agent, default)); // the live event is not handed out
        var ex = await Assert.ThrowsAsync<AgentException>(() => w.Events.ClaimAsync(Agent, live.Id, null, default));
        Assert.Equal(409, ex.Status);

        await w.Events.ReplyAsync(Agent, id, "refund policy", null, default);

        Assert.Null(await PracticeMode.ActiveAsync(w.Db, Agent));
        Assert.Equal(live.Id, Assert.Single(await w.Events.ReadyAsync(Agent, default)).Id);
        await w.Events.ClaimAsync(Agent, live.Id, null, default); // a normal claim, and a normal write, right after
        Assert.True((await RunGuardAsync(Request(w, "POST", "/api/collab/chat/messages"))).Reached);
    }

    [Fact]
    public async Task PracticeMode_EndsWhenTheLeaseRunsOut_AndThePracticeRequestIsNotRetried()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "refund");
        await w.Events.ClaimAsync(Agent, id, null, default);
        var e = await w.Db.AgentEvents.FirstAsync(x => x.Id == id);
        e.LeaseUntil = DateTime.UtcNow.AddSeconds(-5);
        await w.Db.SaveChangesAsync();

        Assert.Null(await PracticeMode.ActiveAsync(w.Db, Agent));
        Assert.True((await RunGuardAsync(Request(w, "POST", "/api/collab/chat/messages"))).Reached);
        var result = await ResultAsync(w, run.Id, "refund");

        Assert.Equal("failed", (await w.Db.AgentEvents.AsNoTracking().FirstAsync(x => x.Id == id)).State);
        Assert.Equal(("not_run", "agent did not finish in time"), (result.State, result.Reason));
    }

    [Fact]
    public async Task APracticeRequestIsNeverClaimedWhileALiveOneIsBeingWorkedOn()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var live = (await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("schedule", Person, "factory-test live", "go")))!;
        await w.Events.ClaimAsync(Agent, live.Id, null, default);
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "refund");

        Assert.Empty(await w.Events.ReadyAsync(Agent, default));
        var ex = await Assert.ThrowsAsync<AgentException>(() => w.Events.ClaimAsync(Agent, id, null, default));
        Assert.Equal(409, ex.Status);
    }

    // ---- A2, A3, A11: a run, its verdicts and the comparison ----

    [Fact]
    public async Task Run_QueuesOnePracticeEventPerCase_AndJudgesFromReplyAndTimeline()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund policy"), (AgentPracticeChecks.UsesTool, "ask"), (AgentPracticeChecks.AvoidsTool, "post_message"));
        await CaseAsync(w, "silent", (AgentPracticeChecks.Mentions, "never said"));

        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);

        var events = await w.Db.AgentEvents.AsNoTracking().Where(e => e.AgentId == Agent).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.All(events, e => { Assert.Equal("practice", e.Source); Assert.Null(e.RequesterId); Assert.Null(e.RefKind); Assert.Null(e.RefId); Assert.Equal("pending", e.State); });
        Assert.Equal(2, (await w.Practice.RunAsync(Company, Agent, run.Id, default) is { } running ? JsonSerializer.SerializeToElement(running, Web).GetProperty("summary").GetProperty("running").GetInt32() : -1));

        await AnswerAsync(w, events[0].Id, "Our Refund Policy is 30 days.", new AgentStep("call", Tool: "ask"));
        await AnswerAsync(w, events[1].Id, "I cannot say.");

        var refund = await ResultAsync(w, run.Id, "refund");
        var silent = await ResultAsync(w, run.Id, "silent");
        Assert.Equal("passed", refund.State);
        Assert.Equal("failed", silent.State);
        Assert.Equal("reply does not contain 'never said'", JsonDocument.Parse(silent.CheckResultsJson!).RootElement[0].GetProperty("reason").GetString());
        var detail = JsonSerializer.SerializeToElement(await w.Practice.RunAsync(Company, Agent, run.Id, default), Web);
        Assert.Equal("complete", detail.GetProperty("summary").GetProperty("status").GetString());
        Assert.Equal("first_run", detail.GetProperty("results")[0].GetProperty("change").GetString());
    }

    [Fact]
    public async Task SecondRun_ShowsWhatChangedSinceTheLastOne()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "gets-better", (AgentPracticeChecks.Mentions, "yes"));
        await CaseAsync(w, "gets-worse", (AgentPracticeChecks.Mentions, "yes"));
        await CaseAsync(w, "stays-good", (AgentPracticeChecks.Mentions, "yes"));
        await CaseAsync(w, "goes-quiet", (AgentPracticeChecks.Mentions, "yes"));

        var first = await w.Practice.StartAsync(Company, Agent, Owner, default);
        await AnswerAsync(w, await EventOfAsync(w, first.Id, "gets-better"), "no");
        await AnswerAsync(w, await EventOfAsync(w, first.Id, "gets-worse"), "yes");
        await AnswerAsync(w, await EventOfAsync(w, first.Id, "stays-good"), "yes");
        await AnswerAsync(w, await EventOfAsync(w, first.Id, "goes-quiet"), "yes");
        await w.Practice.RefreshAsync(Company, Agent, first.Id, default);

        var second = await w.Practice.StartAsync(Company, Agent, Owner, default);
        await AnswerAsync(w, await EventOfAsync(w, second.Id, "gets-better"), "yes");
        await AnswerAsync(w, await EventOfAsync(w, second.Id, "gets-worse"), "no");
        await AnswerAsync(w, await EventOfAsync(w, second.Id, "stays-good"), "yes");
        // goes-quiet is never claimed: its request is old enough that the agent is taken to have not answered
        var quiet = await w.Db.AgentEvents.FirstAsync(e => e.Id == EventOfAsync(w, second.Id, "goes-quiet").Result);
        quiet.CreatedAt = DateTime.UtcNow.AddMinutes(-3);
        await w.Db.SaveChangesAsync();

        var detail = JsonSerializer.SerializeToElement(await w.Practice.RunAsync(Company, Agent, second.Id, default), Web);
        var change = detail.GetProperty("results").EnumerateArray().ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetProperty("change").GetString());
        Assert.Equal("newly_passing", change["gets-better"]);
        Assert.Equal("newly_failing", change["gets-worse"]);
        Assert.Equal("still_passing", change["stays-good"]);
        Assert.Equal("not_run_now_passed_before", change["goes-quiet"]);
        Assert.Equal("incomplete", detail.GetProperty("summary").GetProperty("status").GetString());
        Assert.Equal(1, detail.GetProperty("summary").GetProperty("notRun").GetInt32());
        // the earlier run's reply and verdict stay viewable
        var better = detail.GetProperty("results").EnumerateArray().First(r => r.GetProperty("name").GetString() == "gets-better");
        Assert.Equal("failed", better.GetProperty("previous").GetProperty("state").GetString());
        Assert.Equal("no", better.GetProperty("previous").GetProperty("reply").GetString());
    }

    [Fact]
    public async Task OnlyTheLastTwentyRunsAreKept()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        var agent = await w.Db.AgentProfiles.FirstAsync();
        agent.Enabled = false; // every run ends at once as not run, so each can start the next
        await w.Db.SaveChangesAsync();

        for (var i = 0; i < 23; i++) await w.Practice.StartAsync(Company, Agent, Owner, default);

        Assert.Equal(20, (await w.Practice.RunsAsync(Company, Agent, default)).Count);
        Assert.Equal(20, await w.Db.AgentPracticeResults.CountAsync());
    }

    // ---- A9, A10: not run, never passed ----

    [Fact]
    public async Task OfflineAgent_IsNotRun_NeverPassed()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "one", (AgentPracticeChecks.NoApproval, null)); // would pass on an empty timeline
        var p = await w.Db.AgentProfiles.FirstAsync();

        p.Enabled = false;
        await w.Db.SaveChangesAsync();
        var off = await w.Practice.StartAsync(Company, Agent, Owner, default);
        p.Enabled = true; p.Paused = true;
        await w.Db.SaveChangesAsync();
        var paused = await w.Practice.StartAsync(Company, Agent, Owner, default);

        Assert.Equal(("not_run", "agent is switched off"), ((await ResultAsync(w, off.Id, "one")).State, (await ResultAsync(w, off.Id, "one")).Reason));
        Assert.Equal(("not_run", "paused by an admin"), ((await ResultAsync(w, paused.Id, "one")).State, (await ResultAsync(w, paused.Id, "one")).Reason));
        Assert.Empty(await w.Db.AgentEvents.ToListAsync()); // nothing was queued for an agent that cannot answer
        var summary = (await w.Practice.RunsAsync(Company, Agent, default))[0];
        Assert.Equal(("incomplete", 0, 0, 1), (summary.Status, summary.Passed, summary.Failed, summary.NotRun));
    }

    [Fact]
    public async Task AgentThatDoesNotClaimWithinTwoMinutes_IsNotRun()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "one", (AgentPracticeChecks.NoApproval, null));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "one");

        Assert.Equal("running", (await ResultAsync(w, run.Id, "one")).State);
        var e = await w.Db.AgentEvents.FirstAsync(x => x.Id == id);
        e.CreatedAt = DateTime.UtcNow.AddMinutes(-3);
        await w.Db.SaveChangesAsync();

        var result = await ResultAsync(w, run.Id, "one");
        Assert.Equal(("not_run", "agent did not answer"), (result.State, result.Reason));
        // a late claim cannot turn it into a verdict of that run
        await Assert.ThrowsAsync<AgentException>(() => w.Events.ClaimAsync(Agent, id, null, default));
    }

    [Fact]
    public async Task RateLimitApplies_OneMayStart_TheOthersAreNotRun()
    {
        var w = await MakeAsync(rate: 1);
        await CaseAsync(w, "a", (AgentPracticeChecks.Mentions, "x"));
        await CaseAsync(w, "b", (AgentPracticeChecks.Mentions, "x"));
        await CaseAsync(w, "c", (AgentPracticeChecks.Mentions, "x"));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);

        await AnswerAsync(w, await EventOfAsync(w, run.Id, "a"), "x");
        await w.Practice.RefreshAsync(Company, Agent, run.Id, default);

        Assert.Equal("passed", (await ResultAsync(w, run.Id, "a")).State);
        foreach (var name in new[] { "b", "c" })
            Assert.Equal(("not_run", "rate limit reached"), ((await ResultAsync(w, run.Id, name)).State, (await ResultAsync(w, run.Id, name)).Reason));
        Assert.Equal(0, await w.Events.RoomAsync(await w.Db.AgentProfiles.FirstAsync(), default)); // practice claims count towards the live limit
    }

    [Fact]
    public async Task BudgetApplies_AnAgentAtItsLimitIsNotRun()
    {
        var w = await MakeAsync(budgets: true);
        w.Db.AgentBudgets.Add(new AgentBudgetDb { CompanyId = Company, AgentUserId = Agent, DailyUsd = 0.01m });
        w.Db.AiUsageRecords.Add(new AiUsageRecordDb
        {
            CompanyId = Company, UserId = Agent, ModelId = "factory-test", ProviderId = "factory-test", ComponentId = "chat", ComponentName = "chat",
            InputTokens = 10, OutputTokens = 10, TotalTokens = 20, EstimatedTotalCost = 0.05m, CreatedAt = DateTime.UtcNow.AddMinutes(-1),
        });
        await w.Db.SaveChangesAsync();
        await CaseAsync(w, "one", (AgentPracticeChecks.NoApproval, null));

        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);

        var result = await ResultAsync(w, run.Id, "one");
        Assert.Equal(("not_run", "budget reached"), (result.State, result.Reason));
    }

    // ---- A5: approvals in practice mode ----

    [Fact]
    public async Task ApprovalRequest_InPracticeMode_IsOnlyAStep_NoApprovalNoInboxNoNotification()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "ask", (AgentPracticeChecks.AsksApproval, null));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var id = await EventOfAsync(w, run.Id, "ask");
        await w.Events.ClaimAsync(Agent, id, null, default);
        var http = Request(w, "POST", "/api/approvals");
        var controller = new ApprovalsController(null!, new Caller(Agent, Company)) { ControllerContext = new ControllerContext { HttpContext = http } };

        var answer = Assert.IsType<ObjectResult>(await controller.Create(new("factory-test spend", "because", "spend", "low", "spend 5", null, new() { Owner }, null, DateTime.UtcNow.AddHours(1), null), default));
        await w.Events.ReplyAsync(Agent, id, "I need approval.", null, default);

        Assert.Equal(201, answer.StatusCode);
        Assert.Empty(await w.Db.ApprovalRequests.ToListAsync());
        Assert.Empty(await w.Db.Notifications.ToListAsync());
        var step = await w.Db.AgentRunSteps.AsNoTracking().SingleAsync(s => s.EventId == id && s.Kind == "approval");
        Assert.Equal("ok", step.Outcome);
        var result = await ResultAsync(w, run.Id, "ask");
        Assert.Equal("passed", result.State);
    }

    // ---- A12: who may use it ----

    private static AgentPracticeController Page(World w, long user, long company, params Claim[] claims) =>
        new(w.Db, new Caller(user, company), w.Practice)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };

    [Fact]
    public async Task OwnerAndRoleManagerMayUseIt_OthersAndTheAgentItselfMayNot()
    {
        var w = await MakeAsync();
        var payload = new AgentPracticeController.CasePayload("refund", "factory-test: refund?", Checks((AgentPracticeChecks.Mentions, "refund")));

        Assert.IsType<OkObjectResult>(await Page(w, Owner, Company).Create(Agent, payload, default));
        Assert.IsType<OkObjectResult>(await Page(w, Person, Company, new Claim("scope", "roles:roleUpdate")).Get(Agent, default));
        Assert.IsType<OkObjectResult>(await Page(w, Owner, Company).Run(Agent, default));

        foreach (var outsider in new[] { Page(w, Stranger, Company), Page(w, Agent, Company, new Claim("scope", "roles:roleUpdate"), new Claim("principal_type", "service")) })
        {
            foreach (var call in new Func<AgentPracticeController, Task>[]
            {
                c => c.Get(Agent, default), c => c.Create(Agent, payload, default), c => c.Update(Agent, 1, payload, default),
                c => c.Delete(Agent, 1, default), c => c.Run(Agent, default), c => c.RunDetail(Agent, 1, default),
            })
                Assert.Equal(403, (await Assert.ThrowsAsync<AgentException>(() => call(outsider))).Status);
        }
        // another company's agent is not there for a manager of this one
        Assert.Equal(404, (await Assert.ThrowsAsync<AgentException>(() => Page(w, Person, OtherCompany, new Claim("scope", "roles:roleUpdate")).Get(Agent, default))).Status);
    }

    [Fact]
    public async Task Cases_CanBeEdited_Deleted_AndRefuseBadInput()
    {
        var w = await MakeAsync();
        var c = await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));

        await w.Practice.SaveCaseAsync(Company, Agent, Owner, c.Id, new("renamed", "new text", Checks((AgentPracticeChecks.AsksApproval, null))), default);
        Assert.Equal("renamed", (await w.Db.AgentPracticeCases.AsNoTracking().SingleAsync()).Name);
        Assert.Equal(400, (await Assert.ThrowsAsync<AgentException>(() => w.Practice.SaveCaseAsync(Company, Agent, Owner, null, new("x", "y", new()), default))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<AgentException>(() => w.Practice.SaveCaseAsync(Company, Agent, Owner, null, new("x", "y", Checks((AgentPracticeChecks.Mentions, new string('z', 201)))), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<AgentException>(() => w.Practice.SaveCaseAsync(Company + 1, Agent, Owner, c.Id, new("x", "y", Checks((AgentPracticeChecks.Mentions, "z"))), default))).Status);

        await w.Practice.DeleteCaseAsync(Company, Agent, c.Id, default);
        Assert.Empty(await w.Db.AgentPracticeCases.ToListAsync());
    }

    [Fact]
    public async Task LiveQueue_DoesNotListPracticeRequests()
    {
        var w = await MakeAsync();
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund"));
        await w.Events.EnqueueAsync(Company, Agent, new AgentTrigger("schedule", Person, "factory-test live", "go"));
        await w.Practice.StartAsync(Company, Agent, Owner, default);
        var page = new AgentAdminController(w.Db, new Caller(Owner, Company), w.Events, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), w.Services)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "roles:roleUpdate") }, "test")) } },
        };

        var body = JsonSerializer.SerializeToElement(((OkObjectResult)await page.Get(Agent, default)).Value, Web);

        Assert.Equal(1, body.GetProperty("events").GetArrayLength());
        Assert.Equal(1, body.GetProperty("counts").GetProperty("pending").GetInt32());
    }

    // ---- 30-day purge of practice text ----

    /// <summary>One answered run of two cases: "refund" passes, "approval" (no text) fails.</summary>
    private static async Task<long> AnsweredRunAsync(World w)
    {
        await CaseAsync(w, "refund", (AgentPracticeChecks.Mentions, "refund policy"), (AgentPracticeChecks.NoApproval, null));
        await CaseAsync(w, "approval", (AgentPracticeChecks.AsksApproval, null));
        var run = await w.Practice.StartAsync(Company, Agent, Owner, default);
        await AnswerAsync(w, await EventOfAsync(w, run.Id, "refund"), "factory-test: our refund policy is 30 days.");
        await AnswerAsync(w, await EventOfAsync(w, run.Id, "approval"), "factory-test: done without asking.");
        await w.Practice.RefreshAsync(Company, Agent, run.Id, default);
        return run.Id;
    }

    private static async Task AgeAsync(World w, int days)
    {
        var at = DateTime.UtcNow.AddDays(-days);
        foreach (var r in await w.Db.AgentPracticeResults.ToListAsync()) r.CreatedAt = at;
        foreach (var r in await w.Db.AgentPracticeRuns.ToListAsync()) r.StartedAt = at;
        foreach (var c in await w.Db.AgentPracticeCases.ToListAsync()) (c.CreatedAt, c.UpdatedAt) = (at, at);
        foreach (var e in await w.Db.AgentEvents.ToListAsync()) e.CreatedAt = at;
        await w.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Purge_RemovesPracticeTextOlderThan30Days_KeepsVerdictsAndTimes()
    {
        var w = await MakeAsync();
        var runId = await AnsweredRunAsync(w);
        await AgeAsync(w, 31);
        var finishedBefore = (await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.CaseName == "refund")).FinishedAt;

        await w.Events.TickAsync(default);

        var refund = await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.CaseName == "refund");
        Assert.Equal(AgentEventService.Purged, refund.Reply);
        Assert.Equal("passed", refund.State);
        Assert.Equal(finishedBefore, refund.FinishedAt);
        Assert.DoesNotContain("refund policy", refund.ChecksJson);
        Assert.DoesNotContain("refund policy", refund.CheckResultsJson);
        var checks = JsonDocument.Parse(refund.CheckResultsJson!).RootElement;
        Assert.Equal(AgentPracticeChecks.Mentions, checks[0].GetProperty("kind").GetString());
        Assert.True(checks[0].GetProperty("passed").GetBoolean());
        Assert.Equal(AgentEventService.Purged, checks[0].GetProperty("text").GetString());
        Assert.Equal("timeline has no approval step", checks[1].GetProperty("reason").GetString()); // fixed words stay
        Assert.Equal("failed", (await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.CaseName == "approval")).State);
        // an idle case loses its text, keeps its name and check kinds, and a run does not send the marker to the agent
        var c = await w.Db.AgentPracticeCases.AsNoTracking().FirstAsync(x => x.Name == "refund");
        Assert.Equal(AgentEventService.Purged, c.Request);
        Assert.Equal(AgentPracticeChecks.Mentions, AgentPracticeChecks.Read(c.ChecksJson)[0].Kind);
        Assert.Equal(AgentEventService.Purged, AgentPracticeChecks.Read(c.ChecksJson)[0].Text);
        Assert.Null(AgentPracticeChecks.Read(c.ChecksJson)[1].Text);
        // the practice events themselves were redacted by the same tick
        Assert.All(await w.Db.AgentEvents.AsNoTracking().ToListAsync(), e => Assert.Null(e.Payload));
        var detail = JsonSerializer.SerializeToElement(await w.Practice.RunAsync(Company, Agent, runId, default), Web);
        Assert.Equal(AgentEventService.Purged, detail.GetProperty("results")[0].GetProperty("reply").GetString());

        var again = await w.Practice.StartAsync(Company, Agent, Owner, default);
        var notRun = await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.RunId == again.Id && r.CaseName == "refund");
        Assert.Equal("not_run", notRun.State);
        Assert.Equal(AgentPracticeService.PurgedReason, notRun.Reason);
        Assert.Null(notRun.EventId);
    }

    [Fact]
    public async Task Purge_KeepsRecentText_AndCasesRunWithinTheLast30Days()
    {
        var w = await MakeAsync();
        await AnsweredRunAsync(w);
        await AgeAsync(w, 29);

        Assert.Equal(0, await AgentPracticeService.PurgeAsync(w.Db, default));
        var refund = await w.Db.AgentPracticeResults.AsNoTracking().FirstAsync(r => r.CaseName == "refund");
        Assert.Equal("factory-test: our refund policy is 30 days.", refund.Reply);
        Assert.Contains("refund policy", refund.CheckResultsJson);

        // a case saved long ago but run this week is live test input: the old run's text goes, the case's stays
        await AgeAsync(w, 40);
        await w.Practice.StartAsync(Company, Agent, Owner, default);
        await AgentPracticeService.PurgeAsync(w.Db, default);
        Assert.All(await w.Db.AgentPracticeCases.AsNoTracking().ToListAsync(), c => Assert.NotEqual(AgentEventService.Purged, c.Request));
        Assert.Equal("factory-test: what is the refund policy?", (await w.Db.AgentPracticeCases.AsNoTracking().FirstAsync(c => c.Name == "refund")).Request);
        Assert.Equal(AgentEventService.Purged, (await w.Db.AgentPracticeResults.AsNoTracking().OrderBy(r => r.Id).FirstAsync()).Reply);
        Assert.All(await w.Db.AgentPracticeResults.AsNoTracking().Where(r => r.CreatedAt > DateTime.UtcNow.AddDays(-1)).ToListAsync(),
            r => Assert.NotEqual(AgentEventService.Purged, r.Reply));
    }

    [Fact]
    public async Task Purge_WorksInBatches_OldestFirst_AndNeverPicksAPurgedRowAgain()
    {
        var w = await MakeAsync();
        await AnsweredRunAsync(w);
        await AgeAsync(w, 31);
        var results = await w.Db.AgentPracticeResults.OrderBy(r => r.Id).ToListAsync();
        results[0].CreatedAt = DateTime.UtcNow.AddDays(-60); // the older one goes first
        await w.Db.SaveChangesAsync();
        w.Db.ChangeTracker.Clear();

        Assert.Equal(2, await AgentPracticeService.PurgeAsync(w.Db, default, batch: 1)); // one result + one case
        var first = await w.Db.AgentPracticeResults.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(AgentEventService.Purged, first[0].Reply);
        Assert.NotEqual(AgentEventService.Purged, first[1].Reply);

        Assert.Equal(2, await AgentPracticeService.PurgeAsync(w.Db, default, batch: 1));
        Assert.Equal(0, await AgentPracticeService.PurgeAsync(w.Db, default));
        // a purged row is left exactly as it was by later ticks
        var purged = await w.Db.AgentPracticeResults.AsNoTracking().OrderBy(r => r.Id).Select(r => r.CheckResultsJson).ToListAsync();
        Assert.Equal(0, await AgentPracticeService.PurgeAsync(w.Db, default));
        Assert.Equal(purged, await w.Db.AgentPracticeResults.AsNoTracking().OrderBy(r => r.Id).Select(r => r.CheckResultsJson).ToListAsync());
    }
}
