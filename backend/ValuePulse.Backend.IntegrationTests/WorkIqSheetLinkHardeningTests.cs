using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>
/// Linked sheets hardening: the server never runs client SQL, queries run in the scope of the refresher or the schedule owner,
/// only the scheduler runs schedules, a schedule that loses its source or access stops (and never retries forever), and the
/// share notice counts people accurately.
/// </summary>
public sealed class WorkIqSheetLinkHardeningTests
{
    // ---- A4: the statement a link runs is one read-only SELECT ----

    [Theory]
    [InlineData("SELECT * FROM sales")]
    [InlineData("select a, b from t where x = 'a;b'")]
    [InlineData("SELECT * FROM sales;")]
    [InlineData("-- the totals; by region\nSELECT region, sum(amount) FROM sales GROUP BY region")]
    [InlineData("WITH r AS (SELECT 1 AS n) SELECT n FROM r")]
    [InlineData("SELECT \"update\" FROM t")]
    [InlineData("SELECT updated_at, created_by FROM t /* delete later */")]
    public void A_single_select_is_linkable(string sql) => Assert.Null(SheetLinkService.SingleSelectProblem(sql));

    [Theory]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1; DROP TABLE sales")]
    [InlineData("DELETE FROM sales")]
    [InlineData("UPDATE sales SET amount = 0")]
    [InlineData("INSERT INTO sales VALUES (1)")]
    [InlineData("SELECT * INTO copy FROM sales")]
    [InlineData("WITH d AS (DELETE FROM sales RETURNING *) SELECT * FROM d")]
    [InlineData("CREATE TABLE x AS SELECT 1")]
    [InlineData("CALL do_something()")]
    [InlineData("SELECT * FROM sales FOR UPDATE")]
    [InlineData("   ")]
    [InlineData("")]
    public void Anything_else_is_refused(string sql) => Assert.NotNull(SheetLinkService.SingleSelectProblem(sql));

    // ---- A1: the create payload carries ids, and SQL in it is seen (and refused by CreateAsync) ----

    [Fact]
    public void A_create_payload_with_sql_keeps_it_visible_so_it_can_be_refused()
    {
        var p = JsonSerializer.Deserialize<SheetLinkCreate>(
            """{"sheet":"S","sourceKind":"table","tableId":"123","sql":"select * from secret.payroll"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.NotNull(p.Extra);
        Assert.Contains(p.Extra!.Keys, k => k.Equals("sql", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("123", p.TableId);

        var clean = JsonSerializer.Deserialize<SheetLinkCreate>("""{"sheet":"S","sourceKind":"query","queryId":"7"}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(clean.Extra == null || clean.Extra.Count == 0);
        Assert.Equal("7", clean.QueryId);
    }

    // ---- A3: the query runs in the scope of the person it runs as ----

    [Fact]
    public async Task The_work_runs_in_a_scope_where_the_given_person_is_the_current_user_and_the_callers_context_comes_back()
    {
        var services = new ServiceCollection();
        services.AddHttpContextAccessor();
        services.AddScoped<ScopeMarker>();
        await using var root = services.BuildServiceProvider();
        var scopes = root.GetRequiredService<IServiceScopeFactory>();
        var accessor = root.GetRequiredService<IHttpContextAccessor>();

        var refresher = Person(15, "Ana Analyst");
        var owner = Person(7, "Olga Owner");
        var outer = new DefaultHttpContext { User = Person(99, "Caller") };
        accessor.HttpContext = outer;

        var seenByRefresh = await SheetLinkService.RunAsAsync(scopes, refresher, sp => Task.FromResult(IdOf(sp.GetRequiredService<IHttpContextAccessor>().HttpContext!.User)));
        Assert.Equal("15", seenByRefresh);
        Assert.Same(outer, accessor.HttpContext); // the request that asked is untouched

        accessor.HttpContext = null; // the scheduler has no request
        var seenBySchedule = await SheetLinkService.RunAsAsync(scopes, owner, async sp =>
        {
            await Task.Yield();
            return IdOf(sp.GetRequiredService<IHttpContextAccessor>().HttpContext!.User);
        });
        Assert.Equal("7", seenBySchedule);
        Assert.Null(accessor.HttpContext); // and nobody's identity is left behind

        var a = await SheetLinkService.RunAsAsync(scopes, refresher, sp => Task.FromResult(sp.GetRequiredService<ScopeMarker>()));
        var b = await SheetLinkService.RunAsAsync(scopes, refresher, sp => Task.FromResult(sp.GetRequiredService<ScopeMarker>()));
        Assert.NotSame(a, b); // each run has its own scope
    }

    private sealed class ScopeMarker { }
    private static string IdOf(ClaimsPrincipal p) => p.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private static ClaimsPrincipal Person(long id, string name) =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, name) }, "test"));

    // ---- A5: only the scheduler runs schedules ----

    [Fact]
    public void There_is_no_endpoint_that_runs_a_schedule()
    {
        var methods = typeof(SheetLinksController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.Name.Contains("RunScheduled", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes().OfType<Microsoft.AspNetCore.Mvc.RouteAttribute>().Any(r => r.Template?.Contains("run-scheduled") == true));
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes().OfType<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any(r => r.Template?.Contains("run-scheduled") == true));
    }

    [Fact]
    public void Running_a_schedule_takes_no_caller_to_trust()
    {
        var run = typeof(SheetLinkService).GetMethod(nameof(SheetLinkService.RunScheduledAsync))!;
        Assert.Equal(new[] { typeof(string), typeof(CancellationToken) }, run.GetParameters().Select(p => p.ParameterType).ToArray());
    }

    // ---- A7, A8: a schedule that loses its source or access stops; other failures stop after three in a row ----

    private static SheetLinkDoc Scheduled() => new()
    {
        Key = "k1", OwnerId = 7, OwnerName = "Olga Owner", SourceName = "factory-test Recent Sales", Schedule = "hourly",
        NextRunAt = DateTime.UtcNow, Rows = 90, Version = 4,
    };

    // The service is made without its stores: persisting fails and is swallowed (as when the store is down), so what is left to
    // look at is the link's own state, which is what the schedule's rules decide.
    private static async Task<SheetLinkException> Failed(SheetLinkDoc l, string origin, int status, string message)
    {
        var svc = (SheetLinkService)RuntimeHelpers.GetUninitializedObject(typeof(SheetLinkService));
        var m = typeof(SheetLinkService).GetMethod("FailedAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return await (Task<SheetLinkException>)m.Invoke(svc, new object?[] { l, 7L, "Olga Owner", 7L, "Olga Owner", origin, status, message })!;
    }

    [Theory]
    [InlineData(403, "You can't read this table.")]
    [InlineData(404, "This table is no longer in the catalog.")]
    [InlineData(400, "relation \"public.factory_test_daily_sales\" does not exist")]
    [InlineData(400, "permission denied for table factory_test_daily_sales")]
    public async Task Losing_the_source_or_the_access_stops_the_schedule_at_once(int status, string message)
    {
        var l = Scheduled();
        Assert.True(SheetLinkService.SourceOrAccessGone(status, message));
        await Failed(l, "schedule", status, message);
        Assert.NotNull(l.StoppedAt);
        Assert.Null(l.NextRunAt);
        Assert.False(string.IsNullOrWhiteSpace(l.StopReason));
        Assert.False(string.IsNullOrWhiteSpace(l.StopFix));
        Assert.Equal(90, l.Rows); // the stored values are not touched
        Assert.Equal(4, l.Version);
    }

    [Theory]
    [InlineData(400, "canceling statement due to statement timeout")]
    [InlineData(400, "connection reset by peer")]
    [InlineData(500, "The refresh could not finish: timeout")]
    public void Other_errors_are_not_source_loss(int status, string message) => Assert.False(SheetLinkService.SourceOrAccessGone(status, message));

    [Fact]
    public async Task Three_failed_runs_in_a_row_stop_the_schedule_and_it_never_retries_forever()
    {
        var l = Scheduled();
        await Failed(l, "schedule", 400, "connection reset by peer");
        Assert.Equal(1, l.FailedRuns);
        Assert.Null(l.StoppedAt);
        await Failed(l, "schedule", 500, "The refresh could not finish: timeout");
        Assert.Equal(2, l.FailedRuns);
        Assert.Null(l.StoppedAt);
        await Failed(l, "schedule", 400, "connection reset by peer");
        Assert.NotNull(l.StoppedAt);
        Assert.Null(l.NextRunAt);
        Assert.Contains("failed 3 times in a row", l.StopReason);
        Assert.Contains("connection reset by peer", l.StopReason); // the last message is kept
        Assert.False(string.IsNullOrWhiteSpace(l.StopFix));
    }

    [Fact]
    public async Task A_success_in_between_starts_the_count_again()
    {
        var l = Scheduled();
        await Failed(l, "schedule", 400, "connection reset");
        await Failed(l, "schedule", 400, "connection reset");
        Assert.Equal(2, l.FailedRuns);
        // a good run resets the counter (RunAndStoreAsync does exactly this) ...
        l.FailedRuns = 0;
        await Failed(l, "schedule", 400, "connection reset");
        await Failed(l, "schedule", 400, "connection reset");
        Assert.Null(l.StoppedAt);
        Assert.Equal(2, l.FailedRuns);
    }

    [Fact]
    public async Task A_refused_manual_refresh_tells_the_person_and_leaves_the_schedule_alone()
    {
        var l = Scheduled();
        var told = await Failed(l, "person", 403, "You don't have access to this table.");
        Assert.Equal(403, told.Status);
        Assert.StartsWith("Not refreshed", told.Message);
        Assert.Contains("stored values are unchanged", told.Message);
        Assert.Null(l.StoppedAt);
        Assert.Equal(0, l.FailedRuns);
    }

    [Fact]
    public async Task A_failed_manual_refresh_does_not_count_towards_stopping_the_schedule()
    {
        var l = Scheduled();
        for (var i = 0; i < 5; i++) await Failed(l, "person", 400, "connection reset");
        Assert.Null(l.StoppedAt);
        Assert.Equal(0, l.FailedRuns);
    }

    // ---- A13: the share notice counts people accurately ----

    private static WorkIqService.AccessEntryDto E(long user, string name, string role = "editor", string? team = null, string via = "direct", int members = 0) =>
        new() { UserId = user, Name = name, Role = role, TeamKey = team, Via = via, Members = members };

    [Fact]
    public void An_unshared_file_has_nobody_to_tell()
    {
        var (people, teams, names) = SheetLinkService.Audience(new[] { E(7, "Olga Owner", "owner") }, 7);
        Assert.Equal(0, people);
        Assert.Equal(0, teams);
        Assert.Empty(names);
    }

    [Fact]
    public void One_person_and_one_team_count_once_each_and_a_team_is_not_its_members()
    {
        var access = new[]
        {
            E(7, "Olga Owner", "owner"),
            E(15, "Ana Analyst"),
            E(0, "Finance", "viewer", team: "t-fin", members: 12),
        };
        var (people, teams, names) = SheetLinkService.Audience(access, 7);
        Assert.Equal(1, people);
        Assert.Equal(1, teams);
        Assert.Equal(new[] { "Ana Analyst", "Finance" }, names);
    }

    [Fact]
    public void A_person_shared_directly_and_through_a_folder_is_one_person_and_the_one_linking_is_not_counted()
    {
        var access = new[]
        {
            E(7, "Olga Owner", "owner"),
            E(15, "Ana Analyst", "editor", via: "direct"),
            E(15, "Ana Analyst", "viewer", via: "Reports"),
            E(16, "Tom Team lead", "editor", via: "Reports"),
            E(13, "Bea Business", "viewer"), // the person linking
            E(0, "Finance", "viewer", team: "t-fin"),
            E(0, "Finance", "editor", team: "t-fin", via: "Reports"),
        };
        var (people, teams, _) = SheetLinkService.Audience(access, 13);
        Assert.Equal(2, people); // Ana and Tom
        Assert.Equal(1, teams);
    }

    [Fact]
    public void People_who_are_gone_from_the_company_are_not_counted()
    {
        var (people, _, _) = SheetLinkService.Audience(new[] { E(7, "Olga Owner", "owner"), E(44, "") }, 7);
        Assert.Equal(0, people);
    }
}
