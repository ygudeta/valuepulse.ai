using System.Collections.Generic;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

public class AnswerComparisonTests
{
    private static OrchestrationContext Context()
    {
        var context = new OrchestrationContext();
        context.ScopedMetadata = new() { new() { TableVertex = new() { Key = "flights", FullName = "ops.flights" } } };
        return context;
    }

    [Theory]
    [InlineData("SELECT COUNT(*) AS total FROM ops.flights", "COUNT(*)")]
    [InlineData("select sum(f.seats) as seats\nfrom \"ops\".\"flights\" f limit 100;", "sum(seats)")]
    [InlineData("SELECT ROUND(AVG(flights.delay), 2) FROM flights", "ROUND(AVG(delay), 2)")]
    [InlineData("SELECT COUNT(DISTINCT `flight_id`) AS `total_flights` FROM `ops`.`flights` LIMIT 1000 OFFSET 0", "COUNT(DISTINCT `flight_id`)")]
    [InlineData("SELECT SUM(\"t1\".\"seats\") AS \"seats\" FROM \"ops\".\"flights\" AS \"t1\" LIMIT 1000 OFFSET 0", "SUM(\"seats\")")]
    public void One_figure_over_a_whole_table_can_be_compared(string sql, string expression)
    {
        var metric = KpiComparisonSql.AnswerMetric(sql, Context());

        Assert.NotNull(metric);
        Assert.Equal(expression, metric.Metrics[0].Expression);
        Assert.Equal("flights", metric.Metrics[0].SourceTableId);
    }

    [Theory]
    [InlineData("SELECT COUNT(*) FROM ops.flights WHERE origin = 'JFK'")]
    [InlineData("SELECT COUNT(*) FROM ops.flights f JOIN ops.crew c ON c.id = f.crew_id")]
    [InlineData("SELECT COUNT(*), SUM(seats) FROM ops.flights")]
    [InlineData("SELECT origin FROM ops.flights")]
    [InlineData("SELECT COUNT(*) FROM ops.flights GROUP BY origin")]
    [InlineData("SELECT COUNT(*) FROM ops.unknown")]
    [InlineData("WITH x AS (SELECT 1) SELECT COUNT(*) FROM x")]
    [InlineData("SELECT (SELECT COUNT(*) FROM ops.crew) FROM ops.flights")]
    public void A_narrowed_or_unclear_answer_gets_no_change(string sql) =>
        Assert.Null(KpiComparisonSql.AnswerMetric(sql, Context()));

    // the SQL engine's one-figure pipeline (as written for real answers): drop NULLs of the measure, aggregate, select
    [Theory]
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue AS revenue FROM \"ops\".\"flights\" t1 WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT SUM(revenue) AS total_revenue FROM cte_cleaning) SELECT total_revenue FROM cte_aggregation", "SUM(revenue)")]
    [InlineData("WITH cte_cleaning AS (\n  SELECT t1.orders\n  FROM \"ops\".\"flights\" t1\n  WHERE t1.orders IS NOT NULL\n),\ncte_aggregation AS (\n  SELECT SUM(t1.orders) AS total_orders\n  FROM cte_cleaning t1\n)\nSELECT t1.total_orders\nFROM cte_aggregation t1", "SUM(orders)")]
    [InlineData("WITH cte_cleaning AS (\n  SELECT t1.sale_id\n  FROM \"ops\".\"flights\" AS t1\n  WHERE t1.sale_id IS NOT NULL\n),\ncte_aggregation AS (\n  SELECT COUNT(t1.sale_id) AS sales_record_count\n  FROM cte_cleaning AS t1\n),\nfinal_select AS (\n  SELECT t1.sales_record_count\n  FROM cte_aggregation AS t1\n)\nSELECT t1.sales_record_count\nFROM final_select AS t1\nLIMIT 1000", "COUNT(sale_id)")]
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue FROM \"ops\".\"flights\" t1 WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT SUM(revenue) AS total_revenue FROM cte_cleaning) SELECT total_revenue FROM cte_aggregation", "SUM(revenue)")]
    // as executed: normalised, every name quoted, the row limit added
    [InlineData("WITH \"cte_cleaning\" AS (SELECT \"t1\".\"revenue\" FROM \"ops\".\"flights\" AS \"t1\" WHERE \"t1\".\"revenue\" IS NOT NULL), \"cte_aggregation\" AS (SELECT SUM(\"revenue\") AS \"total_revenue\" FROM \"cte_cleaning\") SELECT \"total_revenue\" FROM \"cte_aggregation\" LIMIT 1000 OFFSET 0", "SUM(\"revenue\")")]
    public void The_engines_cleaning_pipeline_over_a_whole_table_can_be_compared(string sql, string expression)
    {
        var metric = KpiComparisonSql.AnswerMetric(sql, Context());

        Assert.NotNull(metric);
        Assert.Equal(expression, metric.Metrics[0].Expression);
        Assert.Equal("flights", metric.Metrics[0].SourceTableId);
    }

    [Theory]
    // another condition than "the measure is not null" narrows the figure
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue FROM ops.flights t1 WHERE t1.revenue IS NOT NULL AND t1.origin = 'JFK'), cte_aggregation AS (SELECT SUM(t1.revenue) AS r FROM cte_cleaning t1) SELECT t1.r FROM cte_aggregation t1")]
    // NULLs dropped from one column, another column summed
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue, t1.seats FROM ops.flights t1 WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT SUM(t1.seats) AS r FROM cte_cleaning t1) SELECT t1.r FROM cte_aggregation t1")]
    // COUNT(*) after dropping NULLs counts non-null values, not rows
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue FROM ops.flights t1 WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT COUNT(*) AS r FROM cte_cleaning t1) SELECT t1.r FROM cte_aggregation t1")]
    // a join in the cleaning step
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue FROM ops.flights t1 JOIN ops.crew c ON c.id = t1.crew_id WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT SUM(t1.revenue) AS r FROM cte_cleaning t1) SELECT t1.r FROM cte_aggregation t1")]
    // the final select reads another step than the aggregation
    [InlineData("WITH cte_cleaning AS (SELECT t1.revenue FROM ops.flights t1 WHERE t1.revenue IS NOT NULL), cte_aggregation AS (SELECT SUM(t1.revenue) AS r FROM cte_cleaning t1) SELECT t1.revenue FROM cte_cleaning t1")]
    public void A_narrowed_cleaning_pipeline_gets_no_change(string sql) =>
        Assert.Null(KpiComparisonSql.AnswerMetric(sql, Context()));

    // a pinned answer's comparison: kept in the card's shape, dropped when it is not a comparison
    [Fact]
    public void A_pinned_answer_keeps_its_comparison()
    {
        var json = System.Text.Json.JsonDocument.Parse("{\"current\":12.5,\"previous\":10,\"days\":30,\"betterWhen\":\"lower\",\"asOf\":\"2026-12-18\",\"format\":\"currency\",\"extra\":\"x\"}").RootElement;
        var c = KpiComparison.Pinned(json);

        Assert.NotNull(c);
        Assert.Equal(new[] { "current", "previous", "days", "betterWhen", "asOf" }, c.Keys);
        Assert.Equal(12.5, c["current"]);
        Assert.Equal(10.0, c["previous"]);
        Assert.Equal(30, c["days"]);
        Assert.Equal("lower", c["betterWhen"]);
        Assert.Equal("2026-12-18", c["asOf"]);
    }

    [Theory]
    [InlineData("{\"Current\":5,\"Previous\":4}", 30, "higher")]
    [InlineData("{\"current\":5,\"previous\":4,\"days\":9999,\"betterWhen\":\"<b>\",\"asOf\":\"<script>\"}", 30, "higher")]
    public void A_pinned_comparison_falls_back_to_safe_values(string text, int days, string better)
    {
        var c = KpiComparison.Pinned(System.Text.Json.JsonDocument.Parse(text).RootElement);

        Assert.NotNull(c);
        Assert.Equal(days, c["days"]);
        Assert.Equal(better, c["betterWhen"]);
        Assert.Null(c["asOf"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"current\":5}")]
    [InlineData("{\"current\":\"5\",\"previous\":4}")]
    public void A_pinned_value_that_is_not_a_comparison_is_dropped(string text) =>
        Assert.Null(KpiComparison.Pinned(System.Text.Json.JsonDocument.Parse(text).RootElement));

    [Fact]
    public void A_pin_without_a_comparison_has_none() => Assert.Null(KpiComparison.Pinned(null));
}
