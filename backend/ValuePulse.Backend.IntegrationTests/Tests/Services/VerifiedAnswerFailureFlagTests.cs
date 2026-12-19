using FluentAssertions;
using ValuePulse.Backend.API.Hubs;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Verified answers (A5): when a served entry's run fails, only an error saying the approved SQL is stale sends it to Needs
/// review. Access refusals and transient failures (timeouts, outages, rate limits) fall back to the normal answer.
/// </summary>
public class VerifiedAnswerFailureFlagTests
{
    [Theory]
    [InlineData("ERROR: column \"power\" does not exist")]
    [InlineData("ERROR: relation \"public.heroes\" does not exist")]
    [InlineData("ERROR: syntax error at or near \"FORM\"")]
    [InlineData("Invalid column name 'power'.")]
    [InlineData("Invalid object name 'dbo.heroes'.")]
    [InlineData("Incorrect syntax near the keyword 'FROM'.")]
    [InlineData("Unknown column 'power' in 'field list'")]
    [InlineData("Table 'hero.heroes' doesn't exist")]
    [InlineData("ORA-00904: \"POWER\": invalid identifier")]
    [InlineData("ORA-00942: table or view does not exist")]
    [InlineData("SQL compilation error: error line 1 at position 7 invalid identifier 'POWER'")]
    [InlineData("[UNRESOLVED_COLUMN.WITH_SUGGESTION] A column with name `power` cannot be resolved")]
    [InlineData("[TABLE_OR_VIEW_NOT_FOUND] The table or view `main`.`heroes` cannot be found")]
    [InlineData("Unrecognized name: power at [1:8]")]
    [InlineData("Not found: Table proj:ds.heroes was not found in location US")]
    [InlineData("Binder Error: Referenced column \"power\" not found in FROM clause!")]
    public void Stale_sql_errors_flag_the_entry(string error)
    {
        VerifiedAnswerService.LooksLikeStaleSql(error).Should().BeTrue();
        VerifiedAnswerService.FailureFlagsEntry(error).Should().BeTrue();
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("Execution Timeout Expired. The timeout period elapsed prior to completion of the operation.")]
    [InlineData("canceling statement due to statement timeout")]
    [InlineData("Connection refused (localhost:5432)")]
    [InlineData("503 Service Unavailable")]
    [InlineData("429 Too Many Requests: rate limit exceeded")]
    [InlineData("Quota exceeded: Your project exceeded quota for concurrent queries")]
    [InlineData("The warehouse is starting; try again shortly")]
    [InlineData("The query failed.")]
    [InlineData("The query could not be run.")]
    [InlineData("")]
    public void Transient_or_unknown_errors_do_not_flag_the_entry(string error)
    {
        VerifiedAnswerService.FailureFlagsEntry(error).Should().BeFalse();
    }

    [Theory]
    [InlineData("ERROR: permission denied for table heroes")]
    [InlineData("SQL compilation error: Object 'HEROES' does not exist or not authorized.")]
    [InlineData("User does not have access: Access Denied: Table proj:ds.heroes")]
    public void Access_errors_never_flag_the_entry(string error)
    {
        VerifiedAnswerService.FailureFlagsEntry(error).Should().BeFalse();
    }
}
