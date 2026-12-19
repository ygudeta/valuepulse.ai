using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The MCP build tools after review: widget SQL matched with the database's own name rules (quoted vs unquoted WITH
/// names), no whole rows through table.function, comments or [name ], no data-modifying WITH; tools listed with their
/// schemas; private dashboards; pending results pointing at the approval; expiry stored; approval only for an unchanged
/// item and only once; DecisionIQ's checks before a scenario is saved.
/// </summary>
public class McpBuildToolsReviewTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly string[] Tables = { "shop.public.flights", "shop.public.airports" };
    private static readonly McpWidgetSql.Scope Viewer = new(Tables, false);
    private static readonly McpWidgetSql.Scope ViewerWithColumns = new(Tables, false, new[] { "airport", "delay", "code", "city", "departed", "note" });
    private static readonly McpWidgetSql.Scope Owner = new(Tables, true);

    // ---- WITH names follow the database's folding: quoted "Payroll" is not the table payroll ----

    [Theory]
    [InlineData("WITH \"Payroll\" AS (SELECT a FROM flights) SELECT amount FROM payroll")]
    [InlineData("WITH \"Payroll\" AS (SELECT airport FROM flights) SELECT payroll FROM payroll")]
    [InlineData("WITH \"payroll\" AS (SELECT airport FROM flights) SELECT airport FROM payroll")]
    [InlineData("WITH payroll AS (SELECT airport FROM flights) SELECT airport FROM \"payroll\"")]
    [InlineData("WITH payroll AS (SELECT airport FROM flights) SELECT airport FROM \"Payroll\"")]
    [InlineData("WITH Payroll AS (SELECT airport FROM flights) SELECT airport FROM payroll")]
    [InlineData("WITH payroll AS (SELECT airport FROM flights) SELECT airport FROM PAYROLL")]
    [InlineData("WITH `payroll` AS (SELECT airport FROM flights) SELECT airport FROM payroll")]
    [InlineData("WITH [payroll] AS (SELECT airport FROM flights) SELECT airport FROM payroll")]
    public void A_with_name_spelled_or_quoted_differently_is_checked_as_a_real_table(string sql)
    {
        foreach (var scope in new[] { Viewer, Owner })
        {
            var act = () => McpBuildInputs.CheckSql(sql, null, scope);
            act.Should().Throw<McpInputException>();
        }
    }

    [Fact]
    public void A_quoted_with_name_cannot_hide_a_whole_row_of_a_product_table()
    {
        var act = () => McpBuildInputs.CheckSql("WITH \"Flights\" AS (SELECT 1 AS x) SELECT flights FROM flights", null, Viewer);
        act.Should().Throw<McpInputException>();
    }

    [Theory]
    [InlineData("WITH d AS (SELECT airport FROM flights) SELECT airport FROM d")]
    [InlineData("WITH d AS (SELECT airport FROM flights), e AS (SELECT airport FROM d) SELECT e.airport FROM e")]
    public void A_with_name_used_exactly_as_declared_is_still_accepted(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, null, ViewerWithColumns);
        act.Should().NotThrow();
    }

    // ---- table.function is function(row) in PostgreSQL ----

    [Theory]
    [InlineData("SELECT flights.json_build_array FROM flights")]
    [InlineData("SELECT f.jsonb_build_array FROM flights f")]
    [InlineData("SELECT f.any_value FROM flights AS f")]
    [InlineData("SELECT \"f\".\"json_build_object\" FROM flights f")]
    [InlineData("SELECT p.city, f.row_to_json FROM flights f JOIN airports p ON f.airport = p.code")]
    public void Table_dot_a_whole_row_function_is_refused_for_a_viewer(string sql)
    {
        foreach (var scope in new[] { Viewer, ViewerWithColumns })
        {
            var act = () => McpBuildInputs.CheckSql(sql, null, scope);
            act.Should().Throw<McpInputException>();
        }
    }

    [Theory]
    [InlineData("SELECT f.some_function_added_next_year FROM flights f")]
    [InlineData("SELECT f.salary FROM flights f")]
    [InlineData("SELECT public.flights.to_tsvector FROM public.flights")]
    public void With_the_columns_known_table_dot_name_must_be_a_real_column(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, null, ViewerWithColumns);
        act.Should().Throw<McpInputException>().Which.Message.Should().Contain("not a column");
        ((Action)(() => McpBuildInputs.CheckSql(sql, null, Owner))).Should().NotThrow();
    }

    [Theory]
    [InlineData("SELECT p.city, SUM(f.delay * 2) AS total FROM public.flights AS f JOIN airports p ON f.airport = p.code WHERE f.delay > 0 GROUP BY p.city")]
    [InlineData("SELECT t.airport, t.n FROM (SELECT airport, COUNT(*) AS n FROM flights GROUP BY airport) t WHERE t.n > 5")]
    [InlineData("SELECT \"f\".\"airport\" FROM flights f")]
    [InlineData("SELECT F.AIRPORT FROM flights F")]
    public void Real_columns_of_real_tables_are_accepted(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, null, ViewerWithColumns);
        act.Should().NotThrow();
    }

    [Fact]
    public void A_table_whose_columns_could_not_be_read_refuses_table_dot_name_fail_closed()
    {
        var none = new McpWidgetSql.Scope(Tables, false, Array.Empty<string>());
        var act = () => McpBuildInputs.CheckSql("SELECT f.airport FROM flights f", null, none);
        act.Should().Throw<McpInputException>();
        ((Action)(() => McpBuildInputs.CheckSql("SELECT airport FROM flights", null, none))).Should().NotThrow();
    }

    // ---- comments of every dialect, including Snowflake's // ----

    [Theory]
    [InlineData("SELECT x.a FROM (SELECT // '\n * // '\n FROM flights) x")]
    [InlineData("SELECT airport // ', (SELECT a FROM payroll) AS p'\n FROM flights")]
    [InlineData("SELECT airport // 2 FROM flights")]
    [InlineData("SELECT airport -- x\n FROM flights")]
    [InlineData("SELECT airport /* x */ FROM flights")]
    public void Comments_are_refused_so_quotes_inside_them_cannot_hide_sql(string sql)
    {
        foreach (var scope in new[] { Viewer, Owner })
        {
            var direct = () => McpWidgetSql.Check(sql, scope);
            direct.Should().Throw<McpInputException>();
            var act = () => McpBuildInputs.CheckSql(sql, null, scope);
            act.Should().Throw<McpInputException>();
        }
    }

    [Fact]
    public void Division_and_comment_marks_inside_strings_stay_allowed()
    {
        var act = () => McpBuildInputs.CheckSql("SELECT airport, delay / 2 AS half FROM flights WHERE note <> 'a//b'", null, Viewer);
        act.Should().NotThrow();
    }

    // ---- [ ] around a name with a space ----

    [Theory]
    [InlineData("SELECT ARRAY[flights ] FROM public.flights")]
    [InlineData("SELECT [flights ] FROM flights")]
    [InlineData("SELECT [f ] FROM flights f")]
    [InlineData("SELECT ARRAY[flights] FROM flights")]
    public void A_whole_row_inside_brackets_is_refused_for_a_viewer(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, null, Viewer);
        act.Should().Throw<McpInputException>();
    }

    // ---- WITH must name a SELECT, never a write ----

    [Theory]
    [InlineData("WITH x AS (DELETE FROM flights RETURNING airport) SELECT airport FROM x")]
    [InlineData("WITH x AS (UPDATE flights SET delay = 0 RETURNING airport) SELECT airport FROM x")]
    [InlineData("WITH x AS (INSERT INTO flights (airport) VALUES ('X') RETURNING airport) SELECT airport FROM x")]
    [InlineData("WITH x AS (VALUES (1)) SELECT 1 FROM x")]
    [InlineData("WITH d AS (SELECT airport FROM flights), x AS (DELETE FROM flights RETURNING airport) SELECT airport FROM d")]
    public void A_data_modifying_with_is_refused_by_the_reader_itself(string sql)
    {
        foreach (var scope in new McpWidgetSql.Scope?[] { null, Viewer, Owner })
        {
            var act = () => McpWidgetSql.Check(sql, scope);
            act.Should().Throw<McpInputException>();
        }
    }

    // ---- tools/list (the MCP method clients call) carries descriptions and input schemas ----

    [Fact]
    public async Task Tools_list_gives_each_build_tool_a_description_and_an_input_schema_with_required_properties()
    {
        var mcp = new OntologyMcpController(null!, null!, null!, null!, null!, null!, null!);
        var body = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        var json = JsonNode.Parse(((ContentResult)await mcp.Post(body, default)).Content!)!;
        var tools = json["result"]!["tools"]!.AsArray().ToDictionary(t => t!["name"]!.GetValue<string>(), t => t!);
        var required = new Dictionary<string, string[]>
        {
            ["create_dashboard"] = new[] { "product_id", "name" },
            ["create_document"] = new[] { "title" },
            ["create_scenario"] = new[] { "product_id", "template", "name" },
        };
        foreach (var (name, req) in required)
        {
            tools.Should().ContainKey(name);
            tools[name]["description"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
            var schema = tools[name]["inputSchema"]!;
            schema["type"]!.GetValue<string>().Should().Be("object");
            schema["required"]!.AsArray().Select(x => x!.GetValue<string>()).Should().BeEquivalentTo(req);
        }
        tools["create_dashboard"]["inputSchema"]!["properties"]!["share"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Equal("view", "ai");
        tools["create_document"]["inputSchema"]!["properties"]!["format"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Equal("docx", "xlsx", "pptx");
        tools["create_document"]["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key).Should().Contain(new[] { "answer", "markdown", "share_with" });
        // the tools that were there before are still listed
        tools.Should().ContainKeys("list_products", "ask", "run_scenario", "create_deck", "create_wiki_page", "update_document");
    }

    [Fact]
    public void Create_document_with_markdown_is_the_agents_document_and_with_an_answer_the_drive_file()
    {
        OntologyMcpController.IsAgentDocument(J("""{"title":"t","markdown":"# x"}""")).Should().BeTrue();
        OntologyMcpController.IsAgentDocument(J("""{"title":"t","answer":"x","format":"docx"}""")).Should().BeFalse();
        OntologyMcpController.IsAgentDocument(J("""{"title":"t","answer":"x","markdown":"# x"}""")).Should().BeFalse();
    }

    // ---- controller helpers ----

    private class FakeAccess : DispatchProxy
    {
        public HashSet<string> Allowed { get; set; } = new();
        protected override object? Invoke(MethodInfo? m, object?[]? args) =>
            m!.Name == "HasProductPermissionAsync" ? Task.FromResult(Allowed.Contains((string)args![1]!)) : throw new NotSupportedException(m.Name);
    }

    private class FakeUser : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_UserId" => 7L, "get_CompanyId" => 3L, "get_RoleId" => 1L, _ => throw new NotSupportedException(m.Name),
        };
    }

    private sealed class RecordingApprovals : McpApprovalService
    {
        public RecordingApprovals() : base(null!, null!, null!, null!, null!) { }
        public int Created { get; private set; }
        public override Task<McpPendingDoc> CreateAsync(string kind, string resourceId, string resourceName, string? productId, Dictionary<string, string> change, CancellationToken ct)
        {
            Created++;
            return Task.FromResult(new McpPendingDoc { Key = "appr9", Kind = kind, ResourceId = resourceId, ResourceName = resourceName, Change = change, ExpiresAt = DateTime.UtcNow.AddDays(7) });
        }
    }

    private class RecordingGrants : DispatchProxy
    {
        public List<(string Kind, string Id, ResourceGrantWritePayload Payload)> Calls { get; } = new();
        public bool Fail { get; set; }
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m!.Name != "CreateAsync") throw new NotSupportedException(m.Name);
            if (Fail) return Task.FromException<ResourceGrantDto>(new UnauthorizedAccessException("no"));
            Calls.Add(((string)args![0]!, (string)args[1]!, (ResourceGrantWritePayload)args[2]!));
            return Task.FromResult(new ResourceGrantDto());
        }
    }

    private static (OntologyMcpController C, RecordingApprovals Approvals, RecordingGrants Grants) Controller(string[] productPermissions, bool grantsFail = false, params string[] scopes)
    {
        var access = DispatchProxy.Create<IResourceAccessEvaluator, FakeAccess>();
        ((FakeAccess)(object)access).Allowed = productPermissions.ToHashSet();
        var grants = DispatchProxy.Create<IResourceGrantService, RecordingGrants>();
        var g = (RecordingGrants)(object)grants;
        g.Fail = grantsFail;
        var approvals = new RecordingApprovals();
        var services = new ServiceCollection().AddSingleton<McpApprovalService>(approvals).AddSingleton(grants)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Mcp:AppBaseUrl"] = "https://app.test" }).Build()).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "Bearer")) };
        var user = DispatchProxy.Create<ICurrentUserContext, FakeUser>();
        var c = new OntologyMcpController(access, null!, null!, null!, null!, null!, user) { ControllerContext = new ControllerContext { HttpContext = http } };
        return (c, approvals, g);
    }

    private static async Task<object?> Invoke(OntologyMcpController c, string method, params object?[] args)
    {
        var m = typeof(OntologyMcpController).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            var task = (Task)m.Invoke(c, args)!;
            await task;
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }
        catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
    }

    private static JsonElement Text(object? r) => JsonDocument.Parse(((JsonObject)r!)["content"]![0]!["text"]!.GetValue<string>()).RootElement.Clone();

    // ---- pending results: url is where the owner approves; the item keeps its own link ----

    [Theory]
    [InlineData("dashboard_share", "https://app.test/bi/board1")]
    [InlineData("document_share", "https://app.test/workiq/file/f1")]
    public async Task A_pending_result_has_status_approvalId_url_to_the_approval_and_a_message(string kind, string itemUrl)
    {
        var (c, approvals, _) = Controller(new[] { "productQuery" });
        var fields = new Dictionary<string, object?> { ["id"] = "x", ["name"] = "factory-test", ["url"] = itemUrl };
        var change = kind == "dashboard_share" ? new Dictionary<string, string> { ["level"] = "view" } : new() { ["role"] = "viewer", ["person"] = "12" };
        var r = Text(await Invoke(c, "CreatedOrPendingAsync", kind, "x", "factory-test", 5L, change, fields, "waits for approval", new List<string>(), CancellationToken.None));
        r.GetProperty("status").GetString().Should().Be("pending");
        r.GetProperty("approvalId").GetString().Should().Be("appr9");
        r.GetProperty("url").GetString().Should().Be("https://app.test" + OntologyMcpController.ApprovalPath);
        r.GetProperty("itemUrl").GetString().Should().Be(itemUrl);
        r.GetProperty("message").GetString().Should().Be("waits for approval");
        approvals.Created.Should().Be(1);
    }

    [Fact]
    public async Task A_created_result_keeps_url_as_the_items_own_link()
    {
        var (c, _, _) = Controller(new[] { "productQuery" });
        var fields = new Dictionary<string, object?> { ["id"] = "x", ["url"] = "https://app.test/bi/x" };
        var r = Text(await Invoke(c, "CreatedOrPendingAsync", "dashboard_share", "x", "n", 5L, null, fields, "m", new List<string>(), CancellationToken.None));
        r.GetProperty("status").GetString().Should().Be("created");
        r.GetProperty("url").GetString().Should().Be("https://app.test/bi/x");
    }

    [Fact]
    public void The_dashboard_result_lists_its_widgets()
    {
        var w = OntologyMcpController.WidgetSummary(new[]
        {
            new AnswerWidgetDto { Title = "Delays", Sql = "SELECT 1", ChartType = "bar", X = "airport", Y = new() { "n" } },
            new AnswerWidgetDto { Title = "Table", Sql = "SELECT 2", ChartType = "table" },
        });
        w.Should().HaveCount(2);
        w[0]["title"].Should().Be("Delays");
        w[0]["chart_type"].Should().Be("bar");
        w[0]["x"].Should().Be("airport");
        w[0].Should().NotContainKey("sql");
        w[1]["chart_type"].Should().Be("table");
    }

    // ---- a dashboard made through MCP is private to its owner ----

    [Fact]
    public void The_private_grant_names_only_the_owner()
    {
        var g = OntologyMcpController.OwnerOnlyGrant(7);
        g.Principals.Should().ContainSingle().Which.Should().BeEquivalentTo(new GrantPrincipalInputDto { From = "user", Entity = "7" });
        g.Permissions.Should().Equal("biBoardDetailsRead");
    }

    [Fact]
    public async Task A_new_dashboard_gets_the_owner_only_grant_so_other_roles_cannot_open_it()
    {
        var (c, _, grants) = Controller(new[] { "productQuery" });
        await Invoke(c, "RestrictToOwnerAsync", "board1", CancellationToken.None);
        var call = grants.Calls.Should().ContainSingle().Which;
        (call.Kind, call.Id).Should().Be((ResourceGrantKinds.BiBoard, "board1"));
        call.Payload.Principals.Should().ContainSingle().Which.Entity.Should().Be("7");
    }

    [Fact]
    public async Task When_the_dashboard_cannot_be_made_private_the_call_fails_and_says_it_was_not_kept()
    {
        var (c, _, _) = Controller(new[] { "productQuery" }, grantsFail: true);
        var act = () => Invoke(c, "RestrictToOwnerAsync", "board1", CancellationToken.None);
        (await act.Should().ThrowAsync<McpInputException>()).Which.Message.Should().Contain("not kept");
    }

    // ---- create_scenario takes DecisionIQ's app checks before anything is saved ----

    [Theory]
    [InlineData("productQuery")]
    [InlineData("productOntologyRead")]
    public async Task Create_scenario_without_both_app_permissions_is_refused_and_saves_nothing(string only)
    {
        // DecisionIqService is null here: reaching it would throw a NullReferenceException, not the refusal
        var (c, _, _) = Controller(new[] { only });
        var act = () => Invoke(c, "CreateScenarioAsync", J("""{"product_id":5,"template":"t","name":"factory-test"}"""), CancellationToken.None);
        (await act.Should().ThrowAsync<UnauthorizedAccessException>()).Which.Message.Should().Contain("permission");
    }

    // ---- approvals: expiry stored, unchanged item only, one decision ----

    private sealed class Store : McpApprovalService
    {
        public Store(params McpPendingDoc[] docs) : base(null!, null!, null!, null!, DispatchProxy.Create<ICurrentUserContext, FakeUser>())
        {
            foreach (var d in docs) Stored[d.Key] = Copy(d);
        }
        public Dictionary<string, McpPendingDoc> Stored { get; } = new();
        public List<string> Audit { get; } = new();
        public List<string> Applied { get; } = new();
        public string? CurrentSnapshot { get; set; } = "same";
        public TimeSpan ApplyDelay { get; set; }
        /// <summary>A status another process wrote after this one loaded the record.</summary>
        public string? ChangedElsewhere { get; set; }

        private static McpPendingDoc Copy(McpPendingDoc d) => new()
        {
            Key = d.Key, CompanyId = d.CompanyId, OwnerId = d.OwnerId, Kind = d.Kind, ResourceId = d.ResourceId, ResourceName = d.ResourceName,
            Change = new(d.Change), Status = d.Status, ExpiresAt = d.ExpiresAt, Snapshot = d.Snapshot, DecidedAt = d.DecidedAt,
        };

        protected override Task<McpPendingDoc?> LoadAsync(string key)
        {
            var d = Stored.TryGetValue(key, out var x) ? Copy(x) : null;
            if (d != null && ChangedElsewhere != null) Stored[key].Status = ChangedElsewhere;
            return Task.FromResult(d);
        }

        protected override Task<List<McpPendingDoc>> QueryOwnAsync() => Task.FromResult(Stored.Values.Select(Copy).ToList());

        // the same rule as storage: a guarded write goes through only while the stored status is the expected one
        protected override Task SaveAsync(McpPendingDoc d)
        {
            lock (Stored)
            {
                if (d.ExpectedStatus != null && Stored[d.Key].Status != d.ExpectedStatus)
                    throw new McpApprovalException(409, "decided meanwhile");
                Stored[d.Key] = Copy(d);
            }
            return Task.CompletedTask;
        }

        protected override Task<string?> SnapshotAsync(string kind, string resourceId, long companyId, long ownerId, CancellationToken ct) => Task.FromResult(CurrentSnapshot);

        // the real ApplyAsync up to the unchanged check, then the change is only recorded
        protected override async Task ApplyAsync(McpPendingDoc d, CancellationToken ct)
        {
            await EnsureUnchangedAsync(d, ct);
            if (ApplyDelay > TimeSpan.Zero) await Task.Delay(ApplyDelay, ct);
            Applied.Add(d.Key);
        }

        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct)
        {
            Audit.Add(action + "|" + d.Key);
            return Task.CompletedTask;
        }
    }

    private static McpPendingDoc Doc(string key, string kind = "dashboard_share", DateTime? expires = null) => new()
    {
        Key = key, CompanyId = 3, OwnerId = 7, Kind = kind, ResourceId = kind == "dashboard_share" ? "board1" : Guid.NewGuid().ToString(), ResourceName = "factory-test",
        Change = kind == "dashboard_share" ? new() { ["level"] = "view" } : new() { ["role"] = "viewer", ["person"] = "12" },
        ExpiresAt = expires ?? DateTime.UtcNow.AddDays(1), Snapshot = "same",
    };

    [Fact]
    public async Task Listing_stores_expired_requests_as_expired_and_audits_each_once()
    {
        var s = new Store(Doc("rv-exp1", expires: DateTime.UtcNow.AddMinutes(-5)), Doc("rv-live1"));
        var list = await s.ListAsync(CancellationToken.None);
        list.Single(d => d.Key == "rv-exp1").Status.Should().Be("expired");
        s.Stored["rv-exp1"].Status.Should().Be("expired");
        s.Stored["rv-exp1"].DecidedAt.Should().NotBeNull();
        s.Stored["rv-live1"].Status.Should().Be("pending");
        s.Audit.Should().Equal("expired|rv-exp1");

        await s.ListAsync(CancellationToken.None);
        s.Audit.Should().Equal("expired|rv-exp1");
        var act = () => s.DecideAsync("rv-exp1", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        s.Applied.Should().BeEmpty();
    }

    [Theory]
    [InlineData("dashboard_share")]
    [InlineData("document_share")]
    public async Task An_item_changed_since_the_request_is_not_shared_and_stays_pending(string kind)
    {
        var s = new Store(Doc("rv-chg-" + kind, kind)) { CurrentSnapshot = "edited" };
        var act = () => s.DecideAsync("rv-chg-" + kind, true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Message.Should().Contain("changed");
        s.Applied.Should().BeEmpty();
        s.Stored["rv-chg-" + kind].Status.Should().Be("pending");
        s.Audit.Should().BeEmpty();

        // it can still be rejected
        (await s.DecideAsync("rv-chg-" + kind, false, false, null, CancellationToken.None)).Status.Should().Be("rejected");
    }

    [Fact]
    public async Task An_item_that_no_longer_exists_or_has_no_fingerprint_is_not_shared()
    {
        var gone = new Store(Doc("rv-gone")) { CurrentSnapshot = null };
        var act = () => gone.DecideAsync("rv-gone", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);

        var old = Doc("rv-nosnap"); old.Snapshot = null;
        var unknown = new Store(old);
        var act2 = () => unknown.DecideAsync("rv-nosnap", true, false, null, CancellationToken.None);
        (await act2.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        gone.Applied.Should().BeEmpty();
        unknown.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task An_unchanged_item_is_shared_once()
    {
        var s = new Store(Doc("rv-ok"));
        (await s.DecideAsync("rv-ok", true, false, null, CancellationToken.None)).Status.Should().Be("approved");
        s.Applied.Should().Equal("rv-ok");
        s.Stored["rv-ok"].Status.Should().Be("approved");
        s.Audit.Should().Equal("approved|rv-ok");
    }

    [Fact]
    public async Task Two_approvals_at_the_same_time_apply_the_share_once()
    {
        var s = new Store(Doc("rv-race")) { ApplyDelay = TimeSpan.FromMilliseconds(200) };
        var both = new[] { s.DecideAsync("rv-race", true, false, null, CancellationToken.None), s.DecideAsync("rv-race", true, false, null, CancellationToken.None) };
        var results = await Task.WhenAll(both.Select(async t => { try { await t; return 200; } catch (McpApprovalException e) { return e.Status; } }));
        results.Should().BeEquivalentTo(new[] { 200, 409 });
        s.Applied.Should().Equal("rv-race");
        s.Audit.Should().Equal("approved|rv-race");
    }

    [Fact]
    public async Task A_decision_made_by_another_process_after_loading_wins_and_nothing_is_applied_here()
    {
        var s = new Store(Doc("rv-other")) { ChangedElsewhere = "rejected" };
        var act = () => s.DecideAsync("rv-other", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        s.Applied.Should().BeEmpty();
        s.Stored["rv-other"].Status.Should().Be("rejected");
    }

    [Fact]
    public void The_fingerprint_ignores_key_order_and_sees_any_change()
    {
        var a = McpApprovalService.Fingerprint(J("""{"n":"Board","w":[["t","bar",{"x":1,"y":2}]],"o":{"id":"7"}}"""));
        var b = McpApprovalService.Fingerprint(J("""{"o":{"id":"7"},"w":[["t","bar",{"y":2,"x":1}]],"n":"Board"}"""));
        var c = McpApprovalService.Fingerprint(J("""{"o":{"id":"7"},"w":[["t","line",{"y":2,"x":1}]],"n":"Board"}"""));
        a.Should().Be(b);
        a.Should().NotBe(c);
    }
}
