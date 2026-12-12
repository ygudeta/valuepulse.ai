using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// What a caller controls (headers, ids in the address, query text, filters) must not lose a row, put query text on it,
/// or widen what the log answers. The in-memory database takes any length, so the column limits are asserted here.
/// </summary>
public partial class AgentAuditTests
{
    private static async Task<List<ValuePulse.Backend.Models.DB.AccessEventDb>> StoredAsync(World world)
    {
        using var scope = world.Services.CreateScope();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessEvents);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7:51234, 10.0.0.1", "203.0.113.7:51234")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("not-an-address-not-an-address-not-an-address-not-an-address-not-an-address", "198.51.100.9")]
    [InlineData("<script>", "198.51.100.9")]
    public async Task A_forwarded_header_that_is_no_address_is_ignored(string header, string stored)
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST", inside: ctx =>
        {
            ctx.Request.Headers["X-Forwarded-For"] = header;
            ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("198.51.100.9");
            return Task.CompletedTask;
        });

        // the row is built when the action ends, from the request as it is then
        (await StoredAsync(world)).Should().ContainSingle().Which.Ip.Should().Be(stored);
    }

    [Fact]
    public async Task Long_values_from_the_caller_are_cut_to_the_column_and_the_row_is_kept()
    {
        var world = new World();
        var id = new string('9', 2000);
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST", route: new() { ["id"] = id }, inside: async ctx =>
        {
            ctx.Request.Headers.UserAgent = new string('a', 255) + "\U0001F600tail"; // the cut falls inside a character
            ctx.Request.Headers["X-Forwarded-For"] = "fe80::1%" + new string('1', 200);
            await ctx.RequestServices.GetRequiredService<AccessEventLog>()
                .WriteAsync(Company, "product", id, Agent, "productQuery", false, "not-granted");
        });

        var rows = await StoredAsync(world);
        rows.Should().HaveCount(2, "the action and the refused check");
        rows.Should().OnlyContain(r => r.ResourceId.Length == 512 && r.UserAgent!.Length == 255 && (r.Ip == null || r.Ip.Length <= 64));
    }

    [Fact]
    public async Task A_person_writing_a_long_id_is_cut_the_same_way()
    {
        var world = new World();
        using var scope = world.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AccessEventLog>()
            .WriteAsync(Company, "product", new string('x', 600), Person, "productQuery", true, "owner", detail: new string('d', 600));

        var row = (await StoredAsync(world)).Should().ContainSingle().Subject;
        (row.ResourceId.Length, row.Detail!.Length).Should().Be((512, 512));
    }

    [Theory]
    [InlineData("TABLE factory_test_secret")]
    [InlineData("table users; select 'factory-test-secret'")]
    [InlineData("product 7 -- factory-test-secret")]
    [InlineData("select 1 · table factory-test-secret")]
    [InlineData("select 1 · sql: table factory-test-secret")]
    public void An_agents_query_row_never_holds_SQL_whatever_it_starts_with(string sql)
    {
        var detail = AgentActionScope.QueryDetail(sql, "sales", "7");
        var kept = AgentActionScope.SafeDetail("query.run", "ok", detail);

        kept.Should().MatchRegex("^sql#[0-9A-F]{12} · table sales · product 7$");
        AgentActionScope.SafeDetail("query.run", "ok", AgentActionScope.QueryDetail(sql, null, null)).Should().MatchRegex("^sql#[0-9A-F]{12}$");
        detail.Should().EndWith("sql: " + sql, "people's rows still show the query");
    }

    [Fact]
    public async Task An_unknown_actor_filter_is_refused_by_the_list_and_the_export()
    {
        var world = new World();
        await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST");
        using var scope = world.Services.CreateScope();
        var controller = new AuditLogController(scope.ServiceProvider.GetRequiredService<AppDbContext>(), new Me(), null!, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                        new[] { new System.Security.Claims.Claim("scope", "roles:roleUpdate") }, "test")),
                },
            },
        };
        foreach (var actor in new[] { "agents", "Agent", "support", "x' or 1=1" })
        {
            var filter = new AuditLogController.Filter(null, null, null, null, null, null, null, null, Actor: actor);
            (await controller.List(filter, default)).Should().BeOfType<BadRequestObjectResult>(actor);
            (await controller.Csv(filter, default)).Should().BeOfType<BadRequestObjectResult>(actor);
        }
    }

    [Fact]
    public async Task The_log_stays_inside_the_company_and_pages_are_bounded()
    {
        var world = new World();
        for (var i = 0; i < 3; i++) await world.RequestAsync(Agent, Route("Wiki", "NewSpace"), "POST");
        using (var scope = world.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AccessEvents.Add(new() { CompanyId = Company + 1, ResourceKind = "wikispace", ResourceId = "1", UserId = Agent, Action = "wiki.NewSpace", Allowed = true, ActorType = "agent", AtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        (await world.LogAsync(new(null, null, null, null, null, null, null, null, Actor: "agent", Limit: 200))).Should().HaveCount(3);
        (await world.LogAsync(new(null, null, Agent, null, null, null, null, null, Skip: -5, Limit: 0))).Should().HaveCount(1);
    }
}
