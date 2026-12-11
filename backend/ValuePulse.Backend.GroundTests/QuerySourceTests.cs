using System.Reflection;
using System.Text.Json;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace GroundTests;

/// Dashboards over saved queries: filter templates get the saved query's WITH clause; daily trends become monthly
/// even when the planner labels a daily column "Month"; planner notes parse under the old and new keys.
public class QuerySourceTests
{
    static OrchestrationContext Ctx() => new() { VirtualQueryDefinitions = new() { ["cte_source_1"] = "SELECT * FROM industry.airlines.flight;" }, Message = "punctuality" };

    [Fact]
    public void Template_over_saved_query_gets_its_cte()
    {
        var sql = DashboardSqlGenerationTool.WithVirtualCtes("SELECT SUM(cte_source_1.`flights`) FROM cte_source_1 WHERE ({{GF_A_ACTIVE}} = 0)", Ctx());
        Assert.StartsWith("WITH", sql);
        Assert.Contains("cte_source_1 AS (\n    SELECT * FROM industry.airlines.flight\n)", sql);
        Assert.EndsWith("FROM cte_source_1 WHERE ({{GF_A_ACTIVE}} = 0)", sql);
    }

    [Fact]
    public void Sql_already_with_cte_or_not_using_one_is_unchanged()
    {
        Assert.Equal("WITH x AS (SELECT 1) SELECT * FROM x", DashboardSqlGenerationTool.WithVirtualCtes("WITH x AS (SELECT 1) SELECT * FROM x", Ctx()));
        // already defined: left alone
        var defined = "WITH cte_source_1 AS (SELECT 1) SELECT * FROM cte_source_1";
        Assert.Equal(defined, DashboardSqlGenerationTool.WithVirtualCtes(defined, Ctx()));
        Assert.Equal("SELECT * FROM industry.airlines.flight", DashboardSqlGenerationTool.WithVirtualCtes("SELECT * FROM industry.airlines.flight", Ctx()));
        // cte_source_10 is not cte_source_1
        Assert.Equal("SELECT * FROM cte_source_10", DashboardSqlGenerationTool.WithVirtualCtes("SELECT * FROM cte_source_10", Ctx()));
    }

    static void Enforce(List<DashboardSuggestion> s, OrchestrationContext c) =>
        typeof(DashboardAgent).GetMethod("EnforceMonthlyTrends", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { s, c });

    [Fact]
    public void Daily_column_labelled_month_becomes_monthly()
    {
        var w = new DashboardSuggestion
        {
            Title = "Monthly On-Time vs Delayed Flights", LayoutRole = "Trend", VisualPattern = "Trend",
            Dimensions = new() { new DimensionInfo { Id = "flight_date", Name = "Month", SqlAlias = "month", Expression = "cte_source_1.`flight_date`", SourceTableId = "cte_source_1" } },
        };
        Enforce(new() { w }, Ctx());
        Assert.Equal("DATE_TRUNC('MONTH', cte_source_1.`flight_date`)", w.Dimensions[0].Expression);
    }

    [Fact]
    public void Monthly_column_is_left_alone()
    {
        var w = new DashboardSuggestion
        {
            Title = "Revenue by Month", LayoutRole = "Trend", VisualPattern = "Trend",
            Dimensions = new() { new DimensionInfo { Id = "booking_month", Name = "Booking Month", SqlAlias = "booking_month", Expression = "booking_month", SourceTableId = "cte_source_2" } },
        };
        Enforce(new() { w }, Ctx());
        Assert.Equal("booking_month", w.Dimensions[0].Expression);
    }

    [Fact]
    public void Planner_notes_read_new_and_old_keys()
    {
        Assert.Equal(new[] { "a" }, JsonSerializer.Deserialize<DashboardStrategyPlan>("{\"notes\":[\"a\"]}")!.ThinkingProcess);
        Assert.Equal(new[] { "b" }, JsonSerializer.Deserialize<DashboardStrategyPlan>("{\"thinking_process\":[\"b\"]}")!.ThinkingProcess);
        Assert.Equal(new[] { "c" }, JsonSerializer.Deserialize<RefinedAnalyticBrief>("{\"notes\":[\"c\"]}")!.ThinkingProcess);
    }

    [Fact]
    public void Model_written_with_chain_gets_the_saved_query_first()
    {
        var sql = DashboardSqlGenerationTool.WithVirtualCtes("WITH cte_cleaning AS (SELECT * FROM cte_source_1) SELECT COUNT(*) FROM cte_cleaning", Ctx());
        Assert.StartsWith("WITH cte_source_1 AS (\n    SELECT * FROM industry.airlines.flight\n),\ncte_cleaning AS (", sql);
    }
}
