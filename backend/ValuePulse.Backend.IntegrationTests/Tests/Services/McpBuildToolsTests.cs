using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// MCP build tools (create_dashboard, create_document, create_scenario): what the inputs allow, what turns into a pending
/// item instead of being applied, and what is ignored. Pure code; no database or services.
/// </summary>
public class McpBuildToolsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    // ---- A3: widgets list ----

    [Fact]
    public void Widgets_list_gives_exactly_those_widgets()
    {
        var args = J("""{"widgets":[{"title":"Delays","sql":"SELECT airport, COUNT(*) AS n FROM flights GROUP BY airport","chart_type":"bar","x":"airport","y":["n"]},{"sql":"SELECT * FROM flights"}]}""");
        var w = McpBuildInputs.Widgets(args, null);
        w.Should().HaveCount(2);
        w[0].Title.Should().Be("Delays");
        w[0].ChartType.Should().Be("bar");
        w[0].Y.Should().Equal("n");
        w[1].Title.Should().Be("Widget 2");
        w[1].ChartType.Should().Be("table");
    }

    [Theory]
    [InlineData("""{"widgets":[]}""")]
    [InlineData("""{"widgets":[{"title":"No query"}]}""")]
    [InlineData("""{"widgets":[{"title":"Blank","sql":"   "}]}""")]
    [InlineData("""{"widgets":[{"sql":"SELECT 1"},{"title":"second has none"}]}""")]
    [InlineData("""{"widgets":"SELECT 1"}""")]
    public void Widgets_without_a_query_are_refused_in_plain_words(string json)
    {
        var act = () => McpBuildInputs.Widgets(J(json), null);
        act.Should().Throw<McpInputException>().Which.Message.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("DELETE FROM flights")]
    [InlineData("SELECT 1; DROP TABLE flights")]
    [InlineData("SELECT * FROM flights -- comment")]
    [InlineData("UPDATE flights SET a = 1")]
    [InlineData("SELECT * FROM flights WHERE x IN (SELECT 1) /* c */")]
    public void Widget_sql_must_be_one_read_only_select(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql);
        act.Should().Throw<McpInputException>();
    }

    [Fact]
    public void More_than_the_limit_of_widgets_is_refused()
    {
        var items = string.Join(",", Enumerable.Repeat("""{"sql":"SELECT 1"}""", McpBuildInputs.MaxWidgets + 1));
        var act = () => McpBuildInputs.Widgets(J($$"""{"widgets":[{{items}}]}"""), null);
        act.Should().Throw<McpInputException>();
    }

    // ---- A5: formats ----

    [Theory]
    [InlineData("docx")]
    [InlineData("xlsx")]
    [InlineData("pptx")]
    [InlineData("DOCX")]
    public void Document_formats_docx_xlsx_pptx_are_accepted(string f) =>
        McpBuildInputs.Format(J($$"""{"format":"{{f}}"}""")).Should().Be(f.ToLowerInvariant());

    [Fact]
    public void Document_format_defaults_to_docx() => McpBuildInputs.Format(J("{}")).Should().Be("docx");

    [Theory]
    [InlineData("pdf")]
    [InlineData("txt")]
    [InlineData("html")]
    [InlineData("")]
    public void Other_document_formats_are_refused(string f)
    {
        var act = () => McpBuildInputs.Format(J($$"""{"format":"{{f}}"}"""));
        act.Should().Throw<McpInputException>().Which.Message.Should().Contain("docx, xlsx or pptx");
    }

    [Fact]
    public void Answer_text_and_ask_results_become_a_document_that_contains_them()
    {
        var text = McpBuildInputs.Answer(J("""{"answer":"Atlanta has the most delayed flights."}"""));
        McpBuildInputs.Document("T", "docx", text).Sections[0].Markdown.Should().Contain("Atlanta has the most delayed flights.");

        var ask = McpBuildInputs.Answer(J("""{"answer":{"answer":"Top airports","highlights":["ATL leads"],"ranking":{"entityName":"Airport","label":"Delayed flights","top":[{"name":"ATL","value":120},{"name":"ORD","value":90}]}}}"""));
        var md = McpBuildInputs.Document("T", "docx", ask).Sections[0].Markdown;
        md.Should().Contain("Top airports").And.Contain("- ATL leads").And.Contain("| ATL | 120 |");
        McpBuildInputs.Document("T", "xlsx", ask).Sheets.Should().ContainSingle().Which.Rows.Should().HaveCount(2);
        McpBuildInputs.Document("T", "pptx", ask).Slides.Should().HaveCountGreaterThan(1);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"answer":""}""")]
    [InlineData("""{"answer":{}}""")]
    [InlineData("""{"answer":12}""")]
    public void An_empty_or_missing_answer_is_refused(string json)
    {
        var act = () => McpBuildInputs.Answer(J(json));
        act.Should().Throw<McpInputException>();
    }

    // ---- A7 / A8: sharing is only ever a request ----

    [Theory]
    [InlineData("""{}""", null)]
    [InlineData("""{"share":"restricted"}""", null)]
    [InlineData("""{"share":"view"}""", "view")]
    [InlineData("""{"share":"AI"}""", "ai")]
    public void Dashboard_share_is_a_requested_level_or_nothing(string json, string? expected) =>
        McpBuildInputs.ShareLevel(J(json)).Should().Be(expected);

    [Theory]
    [InlineData("edit")]
    [InlineData("public")]
    [InlineData("everyone")]
    public void Dashboard_share_levels_beyond_view_and_ai_are_refused(string level)
    {
        var act = () => McpBuildInputs.ShareLevel(J($$"""{"share":"{{level}}"}"""));
        act.Should().Throw<McpInputException>();
    }

    [Fact]
    public void Share_with_records_the_exact_person_or_team_and_role()
    {
        McpBuildInputs.ShareWith(J("{}")).Should().BeNull();
        McpBuildInputs.ShareWith(J("""{"share_with":{"person_id":12,"role":"editor"}}""")).Should().Equal(new Dictionary<string, string> { ["role"] = "editor", ["person"] = "12" });
        McpBuildInputs.ShareWith(J("""{"share_with":{"team":"everyone"}}""")).Should().Equal(new Dictionary<string, string> { ["role"] = "viewer", ["team"] = "everyone" });
    }

    [Theory]
    [InlineData("""{"share_with":"bob"}""")]
    [InlineData("""{"share_with":{"role":"viewer"}}""")]
    [InlineData("""{"share_with":{"person_id":3,"role":"owner"}}""")]
    [InlineData("""{"share_with":{"person_id":0}}""")]
    public void Share_with_that_is_unclear_or_asks_for_ownership_is_refused(string json)
    {
        var act = () => McpBuildInputs.ShareWith(J(json));
        act.Should().Throw<McpInputException>();
    }

    [Fact]
    public async Task An_integration_token_cannot_approve_its_own_request()
    {
        var approvals = new McpApprovalService(null!, null!, null!, null!, null!);
        var act = () => approvals.DecideAsync("abc", true, viaIntegration: true, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(403);
    }

    // ---- approval needs the person's own app session (not a bearer token, not a service principal) ----

    private static ClaimsPrincipal Principal(string authType, string principalType) =>
        new(new ClaimsIdentity(new[] { new Claim("principal_type", principalType), new Claim(ClaimTypes.NameIdentifier, "7") }, authType));

    private static HttpRequest Request(string? authorization = null)
    {
        var ctx = new DefaultHttpContext();
        if (authorization != null) ctx.Request.Headers.Authorization = authorization;
        return ctx.Request;
    }

    [Fact]
    public void Only_a_cookie_session_of_a_person_counts_as_the_app()
    {
        McpApprovalsController.IsAppSession(Request(), Principal("Cookies", "user")).Should().BeTrue();
        // the same person's token, as an MCP client holds it
        McpApprovalsController.IsAppSession(Request("Bearer abc"), Principal("Cookies", "user")).Should().BeFalse();
        McpApprovalsController.IsAppSession(Request("Bearer abc"), Principal("AuthenticationTypes.Federation", "user")).Should().BeFalse();
        McpApprovalsController.IsAppSession(Request(), Principal("AuthenticationTypes.Federation", "user")).Should().BeFalse();
        McpApprovalsController.IsAppSession(Request(), Principal("Cookies", "service")).Should().BeFalse();
        McpApprovalsController.IsAppSession(Request(), Principal("Cookies", "support")).Should().BeFalse();
    }

    [Theory]
    [InlineData(nameof(McpApprovalsController.Approve))]
    [InlineData(nameof(McpApprovalsController.Reject))]
    public void Deciding_accepts_only_the_cookie_scheme(string action)
    {
        var attr = typeof(McpApprovalsController).GetMethod(action)!.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Single();
        attr.AuthenticationSchemes.Should().Be("Cookies");
    }

    [Fact]
    public async Task A_bearer_request_is_refused_by_the_controller_before_anything_is_decided()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Bearer abc";
        http.User = Principal("Cookies", "user");
        var c = new McpApprovalsController(new McpApprovalService(null!, null!, null!, null!, null!)) { ControllerContext = new ControllerContext { HttpContext = http } };
        var res = await c.Approve("abc", null, CancellationToken.None) as ObjectResult;
        res!.StatusCode.Should().Be(403);
    }

    // ---- A9 / A11: approve applies the recorded change, reject and expiry apply nothing; each is audited ----

    private class FakeUser : DispatchProxy
    {
        public long Id { get; set; }
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_UserId" => Id, "get_CompanyId" => 3L, "get_RoleId" => 1L, _ => throw new NotSupportedException(m.Name),
        };
    }

    private sealed class StoredApprovals : McpApprovalService
    {
        public StoredApprovals(long userId, McpPendingDoc doc) : base(null!, null!, null!, null!, User(userId)) => Doc = doc;
        private static ICurrentUserContext User(long id)
        {
            var u = DispatchProxy.Create<ICurrentUserContext, FakeUser>();
            ((FakeUser)(object)u).Id = id;
            return u;
        }
        public McpPendingDoc Doc { get; }
        public List<string> Applied { get; } = new();
        public List<string> Audit { get; } = new();
        protected override Task<McpPendingDoc?> LoadAsync(string key) => Task.FromResult<McpPendingDoc?>(key == Doc.Key ? Doc : null);
        protected override Task SaveAsync(McpPendingDoc d) => Task.CompletedTask;
        protected override Task ApplyAsync(McpPendingDoc d, CancellationToken ct) { Applied.Add(string.Join(",", d.Change.Select(c => c.Key + ":" + c.Value))); return Task.CompletedTask; }
        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct) { Audit.Add(action + "|" + detail); return Task.CompletedTask; }
    }

    private static McpPendingDoc Pending(long owner = 7, DateTime? expires = null) => new()
    {
        Key = "p1", CompanyId = 3, OwnerId = owner, Kind = "dashboard_share", ResourceId = "board1", ResourceName = "factory-test board",
        Change = new() { ["level"] = "view" }, ExpiresAt = expires ?? DateTime.UtcNow.AddDays(1),
    };

    [Fact]
    public async Task The_owner_approving_applies_exactly_the_recorded_change_and_audits_it()
    {
        var s = new StoredApprovals(7, Pending());
        var d = await s.DecideAsync("p1", true, false, null, CancellationToken.None);
        d.Status.Should().Be("approved");
        d.DecidedAt.Should().NotBeNull();
        s.Applied.Should().Equal("level:view");
        s.Audit.Should().ContainSingle().Which.Should().StartWith("approved|").And.Contain("approval=p1").And.Contain("change=level:view");
    }

    [Fact]
    public async Task The_owner_rejecting_applies_nothing_and_audits_it()
    {
        var s = new StoredApprovals(7, Pending());
        var d = await s.DecideAsync("p1", false, false, "not now", CancellationToken.None);
        d.Status.Should().Be("rejected");
        s.Applied.Should().BeEmpty();
        s.Audit.Should().ContainSingle().Which.Should().StartWith("rejected|");
    }

    [Fact]
    public async Task An_expired_request_applies_nothing_is_marked_expired_and_refused()
    {
        var s = new StoredApprovals(7, Pending(expires: DateTime.UtcNow.AddMinutes(-1)));
        var act = () => s.DecideAsync("p1", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(410);
        s.Doc.Status.Should().Be("expired");
        s.Applied.Should().BeEmpty();
        s.Audit.Should().ContainSingle().Which.Should().StartWith("expired|");
    }

    [Fact]
    public async Task Someone_who_is_not_the_owner_cannot_decide_and_nothing_is_applied()
    {
        var s = new StoredApprovals(8, Pending(owner: 7));
        var act = () => s.DecideAsync("p1", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(404);
        s.Applied.Should().BeEmpty();
        s.Doc.Status.Should().Be("pending");
    }

    [Fact]
    public async Task A_decided_request_cannot_be_decided_again()
    {
        var s = new StoredApprovals(7, Pending());
        await s.DecideAsync("p1", true, false, null, CancellationToken.None);
        var act = () => s.DecideAsync("p1", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        s.Applied.Should().HaveCount(1);
    }

    [Fact]
    public async Task The_controller_approves_for_a_cookie_session_and_refuses_the_same_person_with_a_bearer_header()
    {
        var s = new StoredApprovals(7, Pending());
        ControllerContext Ctx(string? bearer)
        {
            var http = new DefaultHttpContext { User = Principal("Cookies", "user") };
            if (bearer != null) http.Request.Headers.Authorization = bearer;
            return new ControllerContext { HttpContext = http };
        }
        var refused = await new McpApprovalsController(s) { ControllerContext = Ctx("Bearer abc") }.Approve("p1", null, CancellationToken.None) as ObjectResult;
        refused!.StatusCode.Should().Be(403);
        s.Applied.Should().BeEmpty();
        var ok = await new McpApprovalsController(s) { ControllerContext = Ctx(null) }.Approve("p1", null, CancellationToken.None) as OkObjectResult;
        ok.Should().NotBeNull();
        s.Applied.Should().Equal("level:view");
    }

    // ---- A7 / A8 at the handler: sharing never applied, only recorded as pending ----

    private sealed class RecordingApprovals : McpApprovalService
    {
        public RecordingApprovals() : base(null!, null!, null!, null!, null!) { }
        public List<(string Kind, string Id, string Name, string? Product, Dictionary<string, string> Change)> Created { get; } = new();
        public override Task<McpPendingDoc> CreateAsync(string kind, string resourceId, string resourceName, string? productId, Dictionary<string, string> change, CancellationToken ct)
        {
            Created.Add((kind, resourceId, resourceName, productId, change));
            return Task.FromResult(new McpPendingDoc { Key = "appr1", Kind = kind, ResourceId = resourceId, ResourceName = resourceName, Change = change });
        }
    }

    private class FakeAccess : DispatchProxy
    {
        public bool ProductQuery { get; set; }
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.Name == "HasProductPermissionAsync" ? Task.FromResult(ProductQuery) : throw new NotSupportedException(m.Name);
    }

    private static (OntologyMcpController Controller, RecordingApprovals Approvals) Controller(bool productQuery, params string[] scopes)
    {
        var access = DispatchProxy.Create<IResourceAccessEvaluator, FakeAccess>();
        ((FakeAccess)(object)access).ProductQuery = productQuery;
        var approvals = new RecordingApprovals();
        var services = new ServiceCollection().AddSingleton<McpApprovalService>(approvals)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Mcp:AppBaseUrl"] = "https://app.test" }).Build()).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "Bearer"));
        var c = new OntologyMcpController(access, null!, null!, null!, null!, null!, null!) { ControllerContext = new ControllerContext { HttpContext = http } };
        return (c, approvals);
    }

    private static async Task<JsonElement> Call(OntologyMcpController c, string method, string argsJson)
    {
        var m = typeof(OntologyMcpController).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            var node = await (Task<JsonObject>)m.Invoke(c, new object[] { J(argsJson), CancellationToken.None })!;
            return JsonDocument.Parse(node["content"]![0]!["text"]!.GetValue<string>()).RootElement.Clone();
        }
        catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }

    private static Task<JsonObject> Finish(OntologyMcpController c, string kind, Dictionary<string, string>? change, Dictionary<string, object?> fields) =>
        (Task<JsonObject>)typeof(OntologyMcpController).GetMethod("CreatedOrPendingAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(c, new object?[] { kind, "board1", "factory-test board", 5L, change, fields, "msg", new List<string>(), CancellationToken.None })!;

    private static JsonElement Text(JsonObject r) => JsonDocument.Parse(r["content"]![0]!["text"]!.GetValue<string>()).RootElement.Clone();

    [Fact]
    public async Task A_dashboard_with_a_share_request_ends_as_pending_with_an_approval_and_nothing_applied()
    {
        var (c, approvals) = Controller(true);
        var r = Text(await Finish(c, "dashboard_share", new() { ["level"] = "view" }, new() { ["id"] = "board1" }));
        r.GetProperty("status").GetString().Should().Be("pending");
        r.GetProperty("approvalId").GetString().Should().Be("appr1");
        r.GetProperty("approvalUrl").GetString().Should().Be("https://app.test/approvals");
        var made = approvals.Created.Should().ContainSingle().Which;
        (made.Kind, made.Id, made.Name, made.Product).Should().Be(("dashboard_share", "board1", "factory-test board", "5"));
        made.Change.Should().Equal(new Dictionary<string, string> { ["level"] = "view" });
    }

    [Fact]
    public async Task A_document_with_share_with_ends_as_pending_and_records_exactly_the_requested_change()
    {
        var (c, approvals) = Controller(true);
        var change = new Dictionary<string, string> { ["role"] = "viewer", ["person"] = "12" };
        var r = Text(await Finish(c, "document_share", change, new() { ["id"] = "f1" }));
        r.GetProperty("status").GetString().Should().Be("pending");
        approvals.Created.Should().ContainSingle().Which.Change.Should().Equal(change);
    }

    [Fact]
    public async Task Without_a_share_request_nothing_pending_is_stored()
    {
        var (c, approvals) = Controller(true);
        var r = Text(await Finish(c, "dashboard_share", null, new() { ["id"] = "board1" }));
        r.GetProperty("status").GetString().Should().Be("created");
        r.TryGetProperty("approvalId", out _).Should().BeFalse();
        approvals.Created.Should().BeEmpty();
    }

    // ---- A10 at the handler: permission refusals create nothing ----

    [Fact]
    public async Task Create_dashboard_without_productQuery_on_the_product_is_refused()
    {
        var (c, approvals) = Controller(false, "bi:biBoardCreate");
        var act = () => Call(c, "CreateDashboardAsync", """{"product_id":5,"name":"factory-test","question":"delays by airport","share":"view"}""");
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("permission");
        approvals.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_dashboard_without_the_biBoardCreate_scope_is_refused()
    {
        var (c, approvals) = Controller(true, "workiq:workiqFileCreate");
        var act = () => Call(c, "CreateDashboardAsync", """{"product_id":5,"name":"factory-test","question":"delays by airport"}""");
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("dashboards");
        approvals.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_document_without_the_workiqFileCreate_scope_is_refused()
    {
        var (c, approvals) = Controller(true, "bi:biBoardCreate");
        var act = () => Call(c, "CreateDocumentAsync", """{"title":"factory-test","answer":"Atlanta leads.","share_with":{"team":"everyone"}}""");
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("WorkIQ");
        approvals.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_document_about_a_product_without_productQuery_is_refused()
    {
        var (c, approvals) = Controller(false, "workiq:workiqFileCreate");
        var act = () => Call(c, "CreateDocumentAsync", """{"title":"factory-test","answer":"Atlanta leads.","product_id":5}""");
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("permission");
        approvals.Created.Should().BeEmpty();
    }

    [Fact]
    public void Pending_items_expire_after_seven_days() => McpApprovalService.Lifetime.Should().Be(TimeSpan.FromDays(7));

    // ---- A10: owners-only values ----

    [Fact]
    public void Widget_sql_that_uses_an_owners_only_column_is_refused_for_others()
    {
        var args = J("""{"widgets":[{"title":"Pay","sql":"SELECT name, salary FROM staff"}]}""");
        var act = () => McpBuildInputs.Widgets(args, new[] { "salary" });
        act.Should().Throw<McpInputException>().Which.Message.Should().Contain("salary");
        McpBuildInputs.Widgets(args, Array.Empty<string>()).Should().HaveCount(1); // owners may
    }

    [Fact]
    public void Owners_only_names_match_whole_words_only()
    {
        McpBuildInputs.FirstBlocked("SELECT salary_band FROM staff", new[] { "salary" }).Should().BeNull();
        McpBuildInputs.FirstBlocked("the Salary of Ana", new[] { "salary" }).Should().Be("salary");
    }

    // ---- A12: nothing publishes ----

    [Fact]
    public void Unknown_arguments_such_as_publish_are_not_read_and_are_reported()
    {
        var args = J("""{"product_id":1,"template":"t","name":"n","publish":true,"share":"view","share_with":{"team":"x"}}""");
        McpBuildInputs.Ignored("create_scenario", args).Should().BeEquivalentTo("publish", "share", "share_with");
        McpBuildInputs.Known["create_scenario"].Should().NotContain(new[] { "publish", "share", "share_with" });
        var (template, name, description, parameters) = McpBuildInputs.Scenario(args);
        (template, name, description, parameters).Should().Be(("t", "n", null, null));
    }

    [Fact]
    public void Run_scenario_has_no_publish_input()
    {
        var get = new OntologyMcpController(null!, null!, null!, null!, null!, null!, null!).Get() as OkObjectResult;
        get.Should().NotBeNull();
        var tools = JsonSerializer.SerializeToElement(get!.Value).GetProperty("tools").EnumerateArray().Select(t => t.GetString()).ToList();
        tools.Should().Contain(new[] { "create_dashboard", "create_document", "create_scenario", "run_scenario", "ask", "list_products" });
        tools.Should().NotContain(t => t!.Contains("publish"));
    }

    // ---- A1 / audit text ----

    [Fact]
    public void Audit_detail_carries_ids_and_names_but_never_answer_text()
    {
        var d = McpBuildInputs.AuditDetail("42", "factory-test airline delays", "id=abc; widgets=2");
        d.Should().Be("name=factory-test airline delays; product=42; id=abc; widgets=2");
    }
}
