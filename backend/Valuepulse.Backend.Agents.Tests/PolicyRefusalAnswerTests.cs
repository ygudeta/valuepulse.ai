using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Helper;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>
/// A47 / A13: when a masking policy the source can't enforce (MariaDB, ClickHouse) refuses PulseIQ's query, PulseIQ answers
/// with the guard's own refusal, the same policy, column and reason Explorer shows, instead of a generic apology; it does not
/// rewrite the query around the policy or ask the AI to rephrase.
/// </summary>
public class PolicyRefusalAnswerTests
{
    private sealed class RefusingExec : SqlExecutionTool
    {
        public RefusingExec(string error) : base(null!, null!, null!, null!, null!, null!, null!, null!) => Error = error;
        public List<string> Ran { get; } = new();
        public string Error { get; }

        public override Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            Ran.Add(parameters["sql"].ToString()!);
            return Task.FromResult<object>(new RichAgentResult
            {
                MainOutput = new SqlGenerationResult { QueryResult = new QueryModel { Success = false, ErrorMessage = Error } },
            });
        }
    }

    // Every other tool is null: a repair (SQL generation tool) or clarification call would throw and fail the test.
    private static SqlAgent Agent(SqlExecutionTool exec) =>
        new(null!, exec, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, NullLogger<SqlAgent>.Instance);

    private static OrchestrationContext Context(string platform) => new()
    {
        Message = "List every email address in factory_test_laps.",
        Connection = new ConnectionDB { PlatformName = platform },
    };

    private static readonly RestrictedColumn Email = new() { Table = "factory_test_laps", Schema = "bird", Column = "email", Label = "Email addresses" };

    [Theory]
    [InlineData("mariadb")]
    [InlineData("clickhouse")]
    public async Task A_masking_refusal_is_the_answer_word_for_word_with_no_repair(string platform)
    {
        const string sql = "SELECT email FROM factory_test_laps";
        // the exact text Explorer shows for the same query
        var refusal = MaskingPolicyGuard.Check(platform, sql, new[] { Email });
        refusal.Should().NotBeNull();
        var exec = new RefusingExec(refusal!);

        var result = await Agent(exec).ExecuteDirectSqlAsync("Emails", sql, Context(platform));

        exec.Ran.Should().ContainSingle("a refused query is not rewritten and re-run around the policy");
        result.Success.Should().BeFalse();
        result.ShouldTerminate.Should().BeTrue();
        var summary = result.Output.Should().BeOfType<RichAgentResult>().Which.Summary;
        summary.Should().Be(refusal);
        summary.Should().Contain("factory_test_laps.email").And.Contain("Restricted data (Email addresses)")
            .And.Contain(platform == "mariadb" ? "MariaDB has no column masking" : "ClickHouse has row policies but no column masking")
            .And.Contain("wasn't run");
    }

    [Fact]
    public async Task A_star_query_refusal_is_shown_as_is()
    {
        var refusal = MaskingPolicyGuard.Check("mariadb", "SELECT * FROM factory_test_laps", new[] { Email })!;
        var result = await Agent(new RefusingExec(refusal)).ExecuteDirectSqlAsync("All laps", "SELECT * FROM factory_test_laps", Context("mariadb"));
        result.Output.Should().BeOfType<RichAgentResult>().Which.Summary.Should().Be(refusal);
    }

    [Fact]
    public async Task The_catalog_unreadable_refusal_is_also_final()
    {
        // fail closed: no graph to read the policies from, on an engine that can't mask, refuses (and PulseIQ says so)
        var conn = new ConnectionDB { Id = 7, PlatformName = "clickhouse" };
        var refusal = await MaskingPolicyGuard.CheckAsync(null, conn, "SELECT lap_id FROM factory_test_laps", systemRun: false);
        refusal.Should().NotBeNull().And.Contain("couldn't be read");
        MaskingPolicyGuard.IsRefusal(refusal).Should().BeTrue();
        var exec = new RefusingExec(refusal!);
        var result = await Agent(exec).ExecuteDirectSqlAsync("Laps", "SELECT lap_id FROM factory_test_laps", Context("clickhouse"));
        exec.Ran.Should().ContainSingle();
        result.Output.Should().BeOfType<RichAgentResult>().Which.Summary.Should().Be(refusal);
    }

    [Theory]
    [InlineData("Refused: factory_test_laps.email is covered by the masking policy \"Restricted data\", and x.", true)]
    [InlineData("Refused: this source has columns covered by a masking policy (such as t.c, \"Restricted data\"), and x.", true)]
    [InlineData("Refused: the masking policies for this source couldn't be read just now, and x, so the query wasn't run.", true)]
    [InlineData("This MariaDB connection is read-only: only a single SELECT query can run, nothing was changed.", false)]
    [InlineData("Unknown column 'emial' in 'field list'", false)]
    [InlineData("column \"masking policy\" does not exist", false)]
    [InlineData(null, false)]
    public void Only_the_guards_refusals_count(string? error, bool expected) =>
        MaskingPolicyGuard.IsRefusal(error).Should().Be(expected);

    [Fact]
    public async Task Other_errors_still_go_to_repair()
    {
        // a plain database error is not a policy refusal: the repair path runs (here it hits the null generation tool)
        var exec = new RefusingExec("Unknown column 'emial' in 'field list'");
        var act = () => Agent(exec).ExecuteDirectSqlAsync("Emails", "SELECT emial FROM factory_test_laps", Context("mariadb"));
        await act.Should().ThrowAsync<NullReferenceException>();
    }
}
