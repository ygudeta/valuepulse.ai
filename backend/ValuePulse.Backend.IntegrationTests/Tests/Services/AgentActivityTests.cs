using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Command-line activity an agent reports lands in the audit log, under its own account only.</summary>
public partial class AgentAuditTests
{
    private sealed class Reporter(long id) : ICurrentUserContext
    {
        public long UserId => id;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private static AgentActivityController.ActivityEvent Did(string id, string tool, string subject, string outcome = "done", DateTime? at = null) =>
        new(id, at ?? DateTime.UtcNow.AddMinutes(-1), tool, subject, outcome);

    private static async Task<IActionResult> ReportAsync(World world, long who, params AgentActivityController.ActivityEvent[] events)
    {
        IActionResult? result = null;
        await world.RequestAsync(who, Route("AgentActivity", "Report"), "POST", inside: async ctx =>
        {
            var controller = new AgentActivityController(ctx.RequestServices.GetRequiredService<AccessEventLog>(), new Reporter(who));
            result = await controller.Report(new("s1", "T7", events.ToList()), default);
        });
        return result!;
    }

    private static async Task<List<AccessEventDb>> RowsAsync(World world)
    {
        using var scope = world.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
    }

    [Fact]
    public async Task Reported_commands_edits_and_blocked_attempts_are_one_row_each_under_the_agent()
    {
        var world = new World();
        (await ReportAsync(world, Agent, Did("a", "Bash", "dotnet test"), Did("b", "Edit", "src/a.cs"), Did("c", "Bash", "git push", "blocked"), Did("d", "Bash", "ls nope", "failed")))
            .Should().BeOfType<OkObjectResult>();

        var rows = await RowsAsync(world);
        rows.Should().HaveCount(4, "the report itself leaves no row");
        rows.Should().OnlyContain(r => r.UserId == Agent && r.CompanyId == Company && r.ActorType == "agent" && r.Channel == "cli" && r.ResourceId == "T7");
        rows.Select(r => (r.Action, r.Detail)).Should().BeEquivalentTo(new[] { ("cli.command", "dotnet test"), ("cli.edit", "src/a.cs"), ("cli.command", "git push"), ("cli.command", "ls nope") });
        var log = await world.LogAsync();
        log.Select(e => S(e, "result")).Should().BeEquivalentTo("success", "success", "denied", "failed");
        log.Select(e => S(e, "summary")).Should().Contain("Ran a command on the command line for T7").And.Contain("Changed a file on the command line for T7");
    }

    [Fact]
    public async Task Sending_a_report_again_adds_nothing()
    {
        var world = new World();
        await ReportAsync(world, Agent, Did("a", "Bash", "ls"));
        await ReportAsync(world, Agent, Did("a", "Bash", "ls"), Did("b", "Bash", "pwd"));
        (await RowsAsync(world)).Select(r => r.RequestId).Should().Equal("a", "b");
    }

    [Theory]
    [InlineData(Person)]
    [InlineData(Integration)]
    public async Task People_and_other_integrations_cannot_report(long who)
    {
        var world = new World();
        (await ReportAsync(world, who, Did("a", "Bash", "ls"))).Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        (await RowsAsync(world)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("curl -H 'Authorization: Bearer abcdef123456' http://localhost", "abcdef123456")]
    [InlineData("PGPASSWORD=hunter22 psql", "hunter22")]
    [InlineData("psql postgres://me:hunter22@localhost/db", "hunter22")]
    [InlineData("run --x eyJhbGciOiJI.eyJzdWIiOiIx.sig", "eyJzdWIiOiIx")]
    [InlineData("export API_KEY=\"hunter22 and more\"", "hunter22")]
    public async Task Secrets_are_removed_even_when_the_runner_sent_them(string command, string secret)
    {
        var world = new World();
        await ReportAsync(world, Agent, Did("a", "Bash", command));
        (await RowsAsync(world)).Should().ContainSingle().Which.Detail.Should().Contain("[secret]").And.NotContain(secret);
    }

    [Fact]
    public async Task Bad_reports_are_refused_whole_and_impossible_times_become_now()
    {
        var world = new World();
        (await ReportAsync(world, Agent)).Should().BeOfType<BadRequestObjectResult>();
        (await ReportAsync(world, Agent, Did("a", "Bash", "ls"), Did("b", "Bash", "ls", "great"))).Should().BeOfType<BadRequestObjectResult>();
        (await ReportAsync(world, Agent, Enumerable.Range(0, 201).Select(i => Did("x" + i, "Bash", "ls")).ToArray())).Should().BeOfType<BadRequestObjectResult>();
        (await RowsAsync(world)).Should().NotContain(r => r.Channel == "cli");

        await ReportAsync(world, Agent, Did("f", "Bash", "ls", at: DateTime.UtcNow.AddDays(3)));
        (await RowsAsync(world)).Single(r => r.Channel == "cli").AtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }
}
