using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5, security): a platform with no read-only enforcement is refused, both when the SQL is checked
/// (Preview, Save, Re-check, chat) and when it reaches the execution tool. Every dependency is null, so reaching a
/// repository, the sqlglot service or the graph would throw and fail the test.
/// </summary>
public class VerifiedAnswerFailClosedTests
{
    private static OrchestrationContext Context(string? platform) => new()
    {
        Message = "Which superheroes have the highest strength?",
        Connection = new ConnectionDB { PlatformName = platform! },
    };

    [Theory]
    [InlineData("trino")]
    [InlineData("duckdb")]
    [InlineData("spark")]
    [InlineData("")]
    public async Task The_verified_check_refuses_a_platform_without_read_only_enforcement(string platform)
    {
        var svc = new VerifiedAnswerService(null!, null!, null!, null!, null!, NullLogger<VerifiedAnswerService>.Instance);
        var why = await svc.ReadOnlyErrorAsync("SELECT name FROM superhero", Context(platform));
        why.Should().NotBeNull().And.Contain("no read-only enforcement");
    }

    [Theory]
    [InlineData("trino")]
    [InlineData("duckdb")]
    public async Task The_execution_tool_refuses_a_read_only_run_on_such_a_platform_without_running_it(string platform)
    {
        var tool = new SqlExecutionTool(null!, null!, null!, null!, null!, null!, null!, null!);
        var result = await tool.ExecuteAsync(
            new Dictionary<string, object> { { "sql", "SELECT 1" }, { SqlExecutionTool.ReadOnlyParam, true } }, Context(platform)) as RichAgentResult;

        var qm = (result!.MainOutput as SqlGenerationResult)!.QueryResult;
        qm.Success.Should().BeFalse();
        qm.ErrorMessage.Should().Contain("no read-only enforcement");
    }
}
