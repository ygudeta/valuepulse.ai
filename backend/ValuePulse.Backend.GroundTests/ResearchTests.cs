using ValuePulse.Backend.API.Hubs;

namespace GroundTests;

public class ResearchTests
{
    [Fact]
    public void Finds_every_top_level_json_object_including_a_correction()
    {
        var text = "{\n \"sql\": \"SELECT '}' AS x\", \"explanation\": \"a \\\"quoted\\\" brace }\"\n}\n\nCorrection: the SQL above is wrong.\n\n```json\n{ \"sql\": \"SELECT 1\", \"answer_basis\": { \"metric\": \"Booking revenue\" } }\n```";
        var objects = LlmJsonHelper.JsonObjects(text);
        Assert.Equal(2, objects.Count);
        Assert.Contains("SELECT '}' AS x", objects[0]);
        Assert.Contains("Booking revenue", objects[1]);
    }

    [Theory]
    [InlineData("Failed to parse the SQL generation output. Content: {...}", "could not be written")]
    [InlineData("Databricks query failed: [UNRESOLVED_COLUMN.WITH_SUGGESTION] A column ...", "column the data doesn't have")]
    [InlineData("[TABLE_OR_VIEW_NOT_FOUND] x", "table that isn't available")]
    [InlineData("socket closed", "failed against the data")]
    public void Step_errors_are_plain(string error, string expected)
    {
        var text = ChatResearchService.FriendlyError(error);
        Assert.Contains(expected, text);
        Assert.DoesNotContain("SQLSTATE", text);
    }
}

public class FriendlyFailureTests
{
    [Theory]
    [InlineData("Anthropic request failed: Your credit balance is too low to access the Anthropic API", "out of credit")]
    [InlineData("Status Code: 429 rate_limit_error", "busy")]
    [InlineData("Databricks query failed: SQLSTATE 42703", "couldn't get the data")]
    [InlineData("Object reference not set", "Something went wrong")]
    public void Plain(string error, string expected)
    {
        var text = AgentOrchestrator.FriendlyFailure(new Exception(error));
        Assert.Contains(expected, text);
        Assert.DoesNotContain("Anthropic", text);
        Assert.DoesNotContain("SQLSTATE", text);
    }
}

public class UnlimitedSqlTests
{
    [Theory]
    [InlineData("WITH a AS (SELECT x FROM t ORDER BY x LIMIT 5) SELECT * FROM a ORDER BY y DESC\nLIMIT\n  1000 OFFSET 0", "WITH a AS (SELECT x FROM t ORDER BY x LIMIT 5) SELECT * FROM a")]
    [InlineData("SELECT * FROM t ORDER BY `total_revenue` DESC LIMIT 1000;", "SELECT * FROM t")]
    [InlineData("SELECT * FROM t OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY", "SELECT * FROM t")]
    [InlineData("SELECT a, SUM(b) FROM t GROUP BY a", "SELECT a, SUM(b) FROM t GROUP BY a")]
    public void Strips_only_the_outer_limit_and_order(string sql, string expected) =>
        Assert.Equal(expected, Valuepulse.Backend.Agents.Agents.Sql.SqlAgent.Unlimited(sql));
}

public class SqlFormatTests
{
    [Fact]
    public void Keeps_spaces_around_quoted_names_and_trims_inside()
    {
        var f = ValuePulse.Backend.API.Hubs.Mapper.SqlFormatterHelper.Format("WITH `cte_cleaning` AS (SELECT ` f ` . `flight_id` AS `flight_id` FROM `industry`.`airlines`.`flight` AS f) SELECT * FROM `cte_cleaning`");
        var one = System.Text.RegularExpressions.Regex.Replace(f, @"\s+", " ");
        Assert.Contains("WITH `cte_cleaning` AS", one);
        Assert.Contains("`f`.`flight_id` AS `flight_id`", f);
        Assert.Contains("FROM `industry`.`airlines`.`flight`", one);
        Assert.DoesNotContain("`AS", f);
    }
}

public class BenchmarkCompareTests
{
    private static ValuePulse.Backend.API.Hubs.Mapper.AnswerFiguresDto F(long rows, double? total, double? avg, double? max) =>
        new() { Rows = rows, Total = total, Average = avg, Max = max };

    [Fact]
    public void Same_figures_pass() => Assert.Equal("pass", PulseIqFeedbackService.Compare(F(305, 100000, 328, 855), F(305, 100400, 329, 855)).Status);

    [Fact]
    public void Different_source_fails_and_says_what_changed()
    {
        var (status, note) = PulseIqFeedbackService.Compare(F(9, 99080000, null, 15960000), F(9, 4266000, null, 765000));
        Assert.Equal("fail", status);
        Assert.Contains("total", note);
        Assert.Contains("highest", note);
    }

    [Fact]
    public void Rates_compare_on_the_average() =>
        Assert.Equal("fail", PulseIqFeedbackService.Compare(F(9, null, 0.0529, 0.0567), F(9, null, 0.06, 0.0567)).Status);

    [Fact]
    public void No_figures_in_the_new_answer_fails() =>
        Assert.Equal("fail", PulseIqFeedbackService.Compare(F(9, 1, 1, 1), null).Status);
}
