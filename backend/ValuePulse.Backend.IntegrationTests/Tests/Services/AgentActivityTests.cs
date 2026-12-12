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
    [InlineData("mysql --password hunter22 -e x", "hunter22")]
    [InlineData("mysql -u root -phunter22 db", "hunter22")]
    [InlineData("deploy --token 'hunter22 x'", "hunter22")]
    [InlineData("curl -u admin:hunter22 https://x.test", "hunter22")]
    [InlineData("az x 'AccountName=a;AccountKey=hunter22=='", "hunter22")]
    [InlineData("curl 'https://a.test/b?sv=1&sig=hunter22'", "hunter22")]
    [InlineData("git clone https://hunter22@github.com/o/r", "hunter22")]
    [InlineData("redis-cli -u redis://:hunter22@localhost", "hunter22")]
    [InlineData("curl -d \"{\\\"password\\\":\\\"hunter22\\\"}\" x", "hunter22")]
    [InlineData("curl -H 'Cookie: a=1; sid=hunter22' x", "hunter22")]
    [InlineData("PASSWORD=ab&hunter22 run", "hunter22")]
    [InlineData("curl -su admin:hunter22 https://x.test", "hunter22")]
    [InlineData("curl -sb 'a=1; sid=hunter22' https://x.test", "hunter22")]
    [InlineData("mysql -e \"select 1;\" -phunter22", "hunter22")]
    [InlineData("export PASSWORD=\"hunter22 never closed", "hunter22")]
    public async Task Secrets_are_removed_even_when_the_runner_sent_them(string command, string secret)
    {
        var world = new World();
        await ReportAsync(world, Agent, Did("a", "Bash", command));
        (await RowsAsync(world)).Should().ContainSingle().Which.Detail.Should().Contain("[secret]").And.NotContain(secret);
    }

    [Theory]
    [InlineData("git push -u origin main")]
    [InlineData("git checkout -b feat/a")]
    [InlineData("dotnet test --filter AgentAuditTests")]
    public async Task Ordinary_commands_are_kept_as_they_were(string command)
    {
        var world = new World();
        await ReportAsync(world, Agent, Did("a", "Bash", command));
        (await RowsAsync(world)).Should().ContainSingle().Which.Detail.Should().Be(command);
    }

    [Fact]
    public async Task What_follows_a_secret_is_kept_and_long_tool_names_are_accepted()
    {
        var world = new World();
        var tool = "mcp__" + new string('a', 90);
        (await ReportAsync(world, Agent, Did("a", "Bash", "curl -b a=1 https://x.test && rm -rf build"), Did("b", tool, "x"))).Should().BeOfType<OkObjectResult>();
        (await RowsAsync(world)).Select(r => (r.Action, r.Detail)).Should().BeEquivalentTo(new[] { ("cli.command", "curl -b [secret] https://x.test && rm -rf build"), ("cli.tool", tool + ": x") });
    }

    [Fact]
    public async Task A_full_report_of_awkward_text_is_handled_quickly()
    {
        var world = new World();
        var awkward = new[] { "pwd", "token-", "://a", "mysql -p", "eyJ", "-u a" }.Select(p => string.Concat(Enumerable.Repeat(p, 4000 / p.Length + 1))).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        (await ReportAsync(world, Agent, Enumerable.Range(0, 200).Select(i => Did("x" + i, "Bash", awkward[i % awkward.Length])).ToArray())).Should().BeOfType<OkObjectResult>();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("API_KEY=hunter22", "a")]
    [InlineData("=HYPERLINK(1)", "a")]
    [InlineData("T7", "65-characters-long-0000000000000000000000000000000000000000000000")]
    public async Task Tasks_and_ids_must_be_short_references(string task, string id)
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("AgentActivity", "Report"), "POST", inside: async ctx =>
            (await new AgentActivityController(ctx.RequestServices.GetRequiredService<AccessEventLog>(), new Reporter(Agent))
                .Report(new("s1", task, new() { Did(id, "Bash", "ls") }), default)).Should().BeOfType<BadRequestObjectResult>());
        (await RowsAsync(world)).Should().NotContain(r => r.Channel == "cli");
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
