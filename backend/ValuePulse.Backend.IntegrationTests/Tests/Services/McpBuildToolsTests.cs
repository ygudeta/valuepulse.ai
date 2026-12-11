using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Mcp;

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
