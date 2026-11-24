using ValuePulse.Backend.API.Hubs;

namespace GroundTests;

public class AnswerContextTests
{
    [Fact]
    public void Finds_top_level_aggregates_with_their_aliases()
    {
        var sql = @"WITH cte_cleaning AS (SELECT f.origin, f.revenue FROM flight f)
SELECT origin, SUM(COALESCE(revenue, 0)) AS total_revenue, COUNT(DISTINCT f.flight_id) AS flights, AVG(x) FROM cte_cleaning GROUP BY origin";
        var aggs = ChatAnswerContextService.Aggregates(sql);
        Assert.Equal(3, aggs.Count);
        Assert.Equal(("SUM(COALESCE(revenue, 0))", "Total revenue"), aggs[0]);
        Assert.Equal(("COUNT(DISTINCT f.flight_id)", "Flights"), aggs[1]);
        Assert.Null(aggs[2].Alias);
    }

    [Fact]
    public void Nested_aggregates_are_not_listed_twice()
    {
        var aggs = ChatAnswerContextService.Aggregates("SELECT SUM(revenue) / NULLIF(SUM(seats), 0) AS yield, MAX(SUM(x)) AS peak FROM t");
        Assert.Contains(aggs, a => a.Expr == "SUM(revenue)");
        Assert.Contains(aggs, a => a.Expr == "MAX(SUM(x))" && a.Alias == "Peak");
        Assert.DoesNotContain(aggs, a => a.Expr == "SUM(x)");
    }
}
