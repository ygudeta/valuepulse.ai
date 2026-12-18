using FluentAssertions;
using ValuePulse.Backend.API.Services.Mcp;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>What an outside client's widget SQL may never do.</summary>
public class McpWidgetSafetyTests
{
    [Theory]
    [InlineData("SELECT * INTO copied FROM flights")]
    [InlineData("SELECT a INTO TEMP copied FROM flights")]
    [InlineData("SELECT pg_terminate_backend(1)")]
    [InlineData("SELECT set_config('a', 'b', false)")]
    [InlineData("SELECT nextval('s')")]
    [InlineData("SELECT pg_catalog.set_config('a', 'b', false)")]
    [InlineData("SELECT \"set_config\"('a', 'b', false)")]
    public void Sql_that_writes_or_has_side_effects_is_refused(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql);
        act.Should().Throw<McpInputException>();
    }

    private static readonly McpWidgetSql.Scope Viewer = new(new[] { "shop.public.flights", "shop.public.airports" }, false);
    private static readonly McpWidgetSql.Scope Owner = new(Viewer.Tables, true);

    [Theory]
    [InlineData("SELECT * FROM flights")]
    [InlineData("SELECT f.* FROM flights f")]
    [InlineData("SELECT TOP 10 * FROM flights")]
    [InlineData("SELECT airport, * FROM flights")]
    [InlineData("SELECT f FROM flights f")]
    [InlineData("SELECT flights FROM public.flights")]
    [InlineData("SELECT max(f) FROM flights AS f")]
    [InlineData("SELECT CAST(f AS text) FROM flights f")]
    [InlineData("SELECT f.to_json FROM flights f")]
    [InlineData("SELECT c FROM flights AS f(a, b, c)")]
    public void A_viewer_cannot_read_whole_rows(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, null, Viewer);
        act.Should().Throw<McpInputException>();
    }

    [Theory]
    [InlineData("SELECT a FROM payroll")]
    [InlineData("SELECT a FROM other.flights")]
    [InlineData("SELECT a FROM flights, payroll")]
    [InlineData("SELECT f.a FROM flights f JOIN airports p ON f.a = p.a, payroll")]
    [InlineData("SELECT f.a FROM flights f LEFT JOIN payroll p ON f.a = p.a")]
    [InlineData("SELECT a FROM flights WHERE a IN (SELECT a FROM payroll)")]
    [InlineData("SELECT a FROM flights UNION SELECT a FROM payroll")]
    [InlineData("SELECT a FROM (flights CROSS JOIN payroll)")]
    [InlineData("WITH payroll AS (SELECT a FROM payroll) SELECT a FROM payroll")]
    [InlineData("SELECT coalesce((SELECT a FROM payroll), 0) FROM flights")]
    [InlineData("SELECT \"a from\" FROM payroll")]
    [InlineData("SELECT a FROM `shop.secret.payroll`")]
    [InlineData("SELECT a FROM pg_read_file('x')")]
    [InlineData("SELECT a FROM flights STRAIGHT_JOIN payroll")]
    [InlineData("SELECT a FROM flights f STRAIGHT_JOIN payroll")]
    [InlineData("SELECT a FROM (SELECT a FROM flights) x STRAIGHT_JOIN payroll")]
    public void Widgets_read_only_the_products_tables(string sql)
    {
        foreach (var scope in new[] { Viewer, Owner })
        {
            var act = () => McpBuildInputs.CheckSql(sql, null, scope);
            act.Should().Throw<McpInputException>();
        }
    }

    [Theory]
    [InlineData("SELECT airport, COUNT(*) AS n FROM flights GROUP BY airport ORDER BY n DESC LIMIT 10")]
    [InlineData("SELECT p.city, SUM(f.delay * 2) AS total FROM public.flights AS f JOIN airports p ON f.airport = p.code WHERE f.delay > 0 GROUP BY p.city")]
    [InlineData("WITH d AS (SELECT airport, AVG(delay) AS a FROM flights GROUP BY airport) SELECT airport, ROUND(a, 1) AS avg_delay FROM d")]
    [InlineData("SELECT EXTRACT(month FROM departed) AS m, COUNT(DISTINCT code) AS n FROM flights WHERE note <> 'from payroll' GROUP BY 1")]
    [InlineData("SELECT t.airport, t.n FROM (SELECT airport, COUNT(*) AS n FROM flights GROUP BY airport) t WHERE t.n > 5")]
    [InlineData("SELECT \"airport\" FROM \"public\".\"flights\"")]
    public void Ordinary_queries_on_the_products_tables_are_accepted(string sql)
    {
        var act = () => McpBuildInputs.CheckSql(sql, new[] { "salary" }, Viewer);
        act.Should().NotThrow();
    }

    [Fact]
    public void An_owner_may_select_every_column()
    {
        var act = () => McpBuildInputs.CheckSql("SELECT * FROM flights", null, Owner);
        act.Should().NotThrow();
    }

    [Fact]
    public void The_call_audit_of_a_build_tool_keeps_ids_and_names_only()
    {
        var args = System.Text.Json.JsonDocument.Parse(
            """{"product_id":5,"name":"factory-test board","question":"MARK1","format":"docx","answer":{"text":"MARK2","rows":[["MARK3"]]},"widgets":[{"sql":"SELECT 'MARK4'"}],"description":"MARK5","parameters":{"x":"MARK6"},"share":"MARK7","share_with":{"person_id":12,"role":"MARK8"}}""").RootElement;
        McpBuildInputs.AuditArguments(args).Should().Be("product_id=5; name=factory-test board; format=docx; widgets=1; share_person=12");
    }
}
