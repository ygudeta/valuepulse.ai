using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>
/// A verified (human-approved) answer runs exactly as approved: once, with no quoted-column rewrite and no AI repair. When it
/// fails the database error comes back plainly and nothing else is answered in its place.
/// </summary>
public class VerbatimSqlTests
{
    private sealed class RecordingExec : SqlExecutionTool
    {
        public RecordingExec() : base(null!, null!, null!, null!, null!, null!, null!, null!) { }
        public List<string> Ran { get; } = new();
        public string Error { get; set; } = "column \"Hero Name\" does not exist";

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

    private static OrchestrationContext Context() => new()
    {
        Message = "How many heroes?",
        Connection = new ConnectionDB { PlatformName = "postgres" },
    };

    [Fact]
    public async Task A_failing_verified_query_runs_once_unchanged_and_reports_the_error()
    {
        var exec = new RecordingExec();
        // a single-quoted column the quoted-column fixer would rewrite on a normal answer
        const string approved = "SELECT 'Hero Name', COUNT(*) FROM heroes GROUP BY 'Hero Name'";

        var result = await Agent(exec).ExecuteVerbatimSqlAsync("How many heroes?", approved, Context());

        exec.Ran.Should().ContainSingle().Which.Should().Be(approved);
        result.Success.Should().BeFalse();
        result.ShouldTerminate.Should().BeTrue();
        result.Output.Should().Be(exec.Error);
    }

    [Fact]
    public async Task A_failing_verified_query_is_never_sent_to_ai_repair()
    {
        var exec = new RecordingExec { Error = "syntax error at or near \"FORM\"" };
        const string approved = "SELECT name FORM heroes";

        var act = () => Agent(exec).ExecuteVerbatimSqlAsync("Hero names", approved, Context());

        (await act.Should().NotThrowAsync()).Subject.Success.Should().BeFalse();
        exec.Ran.Should().Equal(approved);
    }
}
