using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SystemHealth;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>System health: states, plain causes, redaction, cache and timeout, tenant scoping and access.</summary>
public class SystemHealthTests
{
    private const long Co = 10, Other = 11;
    private const string Secret = "hunter2-S3cr3t";
    // Built from pieces so no token-shaped literal sits in the source (secret scanners flag it).
    private static readonly string FakeJwt = string.Join(".", "ey" + "JhbGciOiJIUzI1NiJ9", "abc", "def");

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly SystemHealthCache _cache = new();

    private sealed class Sources : IHealthSources
    {
        public int Tests;
        public Func<long, Task<string?>> OnTest = _ => Task.FromResult<string?>(null);
        public List<EngineRef> Engines = new();
        public Task PingDatabaseAsync(CancellationToken ct) => Task.CompletedTask;
        public Task PingGraphAsync(CancellationToken ct) => Task.CompletedTask;
        public Exception? ListError;
        public Task<List<EngineRef>> ListEnginesAsync(CancellationToken ct) => ListError != null ? Task.FromException<List<EngineRef>>(ListError) : Task.FromResult(Engines);
        public async Task<string?> TestConnectionAsync(long companyId, long connectionId, CancellationToken ct)
        {
            Interlocked.Increment(ref Tests);
            return await OnTest(connectionId);
        }
    }

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => 1;
        public long CompanyId => Co;
        public long RoleId => 1;
    }

    private sealed class Audit : AccessEventLog
    {
        public readonly List<string> Written = new();
        public Audit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Written.Add($"{action}:{detail}");
            return Task.CompletedTask;
        }
    }

    private static IConfiguration Config(params (string, string)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build();

    private SystemHealthService Service(Sources src, IConfiguration? cfg = null) => new(_db, src, cfg ?? Config(), _cache);

    private async Task<long> AddConnectionAsync(string name, long company = Co)
    {
        var c = new ConnectionDB { CompanyId = company, Name = name, Status = "connected", PlatformName = "postgresql", Type = "database", Note = "",
            Resource = new ValuePulse.Backend.Models.API.Resources.ResourceDetailPost(), Auth = new ValuePulse.Backend.Models.API.Settings.ConnectionFullAuth() };
        _db.Connections.Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private static int ClosedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string Json(object o) => JsonSerializer.Serialize(o);

    // A3
    [Fact]
    public async Task A_connection_to_a_closed_port_is_failing_with_a_plain_cause()
    {
        var id = await AddConnectionAsync("factory-test closed port");
        var src = new Sources { OnTest = _ => Task.FromResult<string?>("Failed to connect to 127.0.0.1:1: Connection refused") };
        var row = (await Service(src).ReportAsync(Co, default)).Rows.Single(r => r.Key == $"connection:{id}");
        row.State.Should().Be(HealthStates.Failing);
        row.CauseCode.Should().Be("refused");
        row.Cause.Should().Contain("refused");
        row.Fix.Should().NotBeNullOrWhiteSpace();
        row.CheckedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_service_on_a_closed_local_port_is_failing_and_an_open_one_is_healthy()
    {
        var open = new TcpListener(IPAddress.Loopback, 0);
        open.Start();
        try
        {
            var cfg = Config(("Collab:SmtpHost", "127.0.0.1"), ("Collab:SmtpPort", ClosedPort().ToString()),
                ("Voice:BaseUrl", $"http://127.0.0.1:{((IPEndPoint)open.LocalEndpoint).Port}"));
            var rows = (await Service(new Sources(), cfg).ReportAsync(Co, default)).Rows;
            rows.Single(r => r.Key == "mail").State.Should().Be(HealthStates.Failing);
            rows.Single(r => r.Key == "mail").CauseCode.Should().Be("refused");
            rows.Single(r => r.Key == "voice").State.Should().Be(HealthStates.Healthy);
        }
        finally { open.Stop(); }
    }

    // A1, A2, A4
    [Fact]
    public async Task Every_part_has_one_of_three_states_and_not_set_up_is_not_failing()
    {
        var report = await Service(new Sources()).ReportAsync(Co, default);
        var keys = report.Rows.Select(r => r.Key).ToList();
        keys.Should().Contain(new[] { "database", "graph", "vector", "sqlhelper", "solver", "voice", "mail", "meetings" });
        report.Rows.Should().OnlyContain(r => r.State == HealthStates.Healthy || r.State == HealthStates.Failing || r.State == HealthStates.NotSetUp);
        var voice = report.Rows.Single(r => r.Key == "voice");
        voice.State.Should().Be(HealthStates.NotSetUp);
        voice.SetUpLink.Should().NotBeNullOrWhiteSpace();
        report.Rows.Where(r => r.State == HealthStates.NotSetUp).Should().OnlyContain(r => r.CauseCode == "not_set_up");
        report.Rows.Single(r => r.Key == "database").State.Should().Be(HealthStates.Healthy);
    }

    // A6
    [Fact]
    public async Task A_check_that_never_answers_ends_at_the_timeout_as_failing()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await SystemHealthCache.RunWithTimeoutAsync(async c => { await Task.Delay(TimeSpan.FromMinutes(5), CancellationToken.None); return HealthOutcome.Healthy(); },
            TimeSpan.FromMilliseconds(300), default);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        outcome.State.Should().Be(HealthStates.Failing);
        outcome.Cause.Code.Should().Be("timed_out");
        _cache.Timeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    // A7
    [Fact]
    public async Task Opening_the_page_twice_does_not_run_the_checks_again_and_there_is_no_hosted_service()
    {
        var id = await AddConnectionAsync("factory-test cached");
        var src = new Sources();
        var svc = Service(src);
        var first = await svc.ReportAsync(Co, default);
        var second = await svc.ReportAsync(Co, default);
        src.Tests.Should().Be(1);
        second.Rows.Single(r => r.Key == $"connection:{id}").CheckedAt.Should().Be(first.Rows.Single(r => r.Key == $"connection:{id}").CheckedAt);
        typeof(SystemHealthService).Should().NotBeAssignableTo<IHostedService>();
        typeof(SystemHealthCache).Should().NotBeAssignableTo<IHostedService>();
        typeof(SystemHealthService).Assembly.GetTypes().Where(t => typeof(BackgroundService).IsAssignableFrom(t) && t.Namespace == typeof(SystemHealthService).Namespace)
            .Should().BeEmpty();
    }

    // A5
    [Fact]
    public async Task Check_now_re_runs_only_that_row_and_turns_healthy_once_fixed()
    {
        var a = await AddConnectionAsync("factory-test a");
        var b = await AddConnectionAsync("factory-test b");
        var broken = true;
        var calls = new Dictionary<long, int>();
        var src = new Sources
        {
            OnTest = id =>
            {
                lock (calls) calls[id] = calls.GetValueOrDefault(id) + 1;
                return Task.FromResult<string?>(id == a && broken ? "connection refused" : null);
            },
        };
        var svc = Service(src);
        (await svc.ReportAsync(Co, default)).Rows.Single(r => r.Key == $"connection:{a}").State.Should().Be(HealthStates.Failing);
        broken = false;
        var row = await svc.CheckNowAsync(Co, $"connection:{a}", default);
        row!.State.Should().Be(HealthStates.Healthy);
        calls[a].Should().Be(2);
        calls[b].Should().Be(1);
    }

    [Fact]
    public async Task Two_Check_now_requests_at_once_run_the_check_once()
    {
        var id = await AddConnectionAsync("factory-test busy");
        var src = new Sources { OnTest = async _ => { await Task.Delay(300); return null; } };
        var svc = Service(src);
        await Task.WhenAll(svc.CheckNowAsync(Co, $"connection:{id}", default), svc.CheckNowAsync(Co, $"connection:{id}", default));
        src.Tests.Should().Be(1);
    }

    // A9
    [Fact]
    public async Task Secrets_in_errors_never_reach_the_response()
    {
        var bad = $"Npgsql.NpgsqlException: password authentication failed for user \"sa\" Host=db.internal;Port=5432;Username=sa;Password={Secret};\n   at Npgsql.Foo.Bar() in /src/Npgsql/Foo.cs:line 42\n   at System.Threading.Tasks.Task.Run()";
        var ok = await AddConnectionAsync("factory-test redaction");
        var thrown = await AddConnectionAsync("factory-test thrown");
        var src = new Sources
        {
            OnTest = id => id == thrown
                ? throw new InvalidOperationException(bad, new Exception($"{"postgres"}://sa:{Secret}@db.internal/x token={FakeJwt}"))
                : Task.FromResult<string?>(bad),
        };
        _db.JobExecutions.Add(new JobExecution { CompanyId = Co, JobName = "Metadata refresh", JobType = JobType.MetadataExtraction, Status = JobStatus.Failed, Error = bad, ConnectionId = ok, FinishedAt = DateTime.UtcNow, HangfireJobId = "h1" });
        _db.AgentEvents.Add(new AgentEventDb { CompanyId = Co, AgentId = 7, Source = "mention", Summary = $"my password is {Secret}", State = "failed", Error = bad, UpdatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        var svc = Service(src);
        var report = await svc.ReportAsync(Co, default);
        var checkNow = await svc.CheckNowAsync(Co, $"connection:{thrown}", default);
        foreach (var json in new[] { Json(report), Json(checkNow!) })
        {
            json.Should().NotContain(Secret).And.NotContain("Password=").And.NotContain("db.internal").And.NotContain("Npgsql")
                .And.NotContain("line 42").And.NotContain("   at ").And.NotContain("eyJ").And.NotContain("postgres://");
        }
        report.Rows.Single(r => r.Key == $"connection:{ok}").CauseCode.Should().Be("rejected");
        report.Rows.Single(r => r.Key == $"connection:{thrown}").State.Should().Be(HealthStates.Failing);
    }

    // A8
    [Fact]
    public async Task Recent_failed_jobs_and_agent_events_are_listed_with_the_connection_behind_them()
    {
        var id = await AddConnectionAsync("factory-test source");
        _db.JobExecutions.AddRange(
            new JobExecution { CompanyId = Co, JobName = "Metadata refresh", JobType = JobType.MetadataExtraction, Status = JobStatus.Failed, Error = "Connection refused", ConnectionId = id, FinishedAt = DateTime.UtcNow.AddHours(-1), HangfireJobId = "h1" },
            new JobExecution { CompanyId = Co, JobName = "Too old", JobType = JobType.MetadataExtraction, Status = JobStatus.Failed, Error = "x", FinishedAt = DateTime.UtcNow.AddDays(-30), HangfireJobId = "h2" },
            new JobExecution { CompanyId = Co, JobName = "Fine", JobType = JobType.MetadataExtraction, Status = JobStatus.Succeeded, FinishedAt = DateTime.UtcNow, HangfireJobId = "h3" },
            new JobExecution { CompanyId = Other, JobName = "Someone else's", JobType = JobType.MetadataExtraction, Status = JobStatus.Failed, Error = "x", FinishedAt = DateTime.UtcNow, HangfireJobId = "h4" });
        _db.AgentEvents.Add(new AgentEventDb { CompanyId = Co, AgentId = 7, Source = "schedule", State = "failed", Error = "timed out", UpdatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        var events = (await Service(new Sources()).ReportAsync(Co, default)).Events;
        events.Should().HaveCount(2);
        var job = events.Single(e => e.Kind == "job");
        job.Name.Should().Be("Metadata refresh");
        job.CauseCode.Should().Be("refused");
        job.RelatedKey.Should().Be($"connection:{id}");
        job.RelatedName.Should().Be("factory-test source");
        events.Single(e => e.Kind == "agent").CauseCode.Should().Be("timed_out");
        events.Single(e => e.Kind == "agent").RelatedKey.Should().BeNull();
    }

    [Fact]
    public async Task Other_companies_connections_and_engines_are_not_listed_or_checkable()
    {
        var mine = await AddConnectionAsync("factory-test mine");
        var theirs = await AddConnectionAsync("factory-test theirs", Other);
        var svc = Service(new Sources());
        var keys = (await svc.ReportAsync(Co, default)).Rows.Select(r => r.Key).ToList();
        keys.Should().Contain($"connection:{mine}").And.NotContain($"connection:{theirs}");
        (await svc.CheckNowAsync(Co, $"connection:{theirs}", default)).Should().BeNull();
        (await svc.CheckNowAsync(Co, "engine:nope", default)).Should().BeNull();
    }

    [Fact]
    public async Task Nothing_added_yet_reads_not_set_up_not_failing()
    {
        var rows = (await Service(new Sources()).ReportAsync(Co, default)).Rows;
        rows.Single(r => r.Key == "connections").State.Should().Be(HealthStates.NotSetUp);
        rows.Single(r => r.Key == "engines").State.Should().Be(HealthStates.NotSetUp);
        rows.Single(r => r.Key == "engines").SetUpLink.Should().Be("/connections");
    }

    [Fact]
    public async Task Engines_that_cannot_be_listed_read_could_not_list_not_not_set_up()
    {
        var src = new Sources { ListError = new InvalidOperationException($"{"http"}://root:{Secret}@arango.internal:8529 Connection refused") };
        var report = await Service(src).ReportAsync(Co, default);
        var row = report.Rows.Single(r => r.Key == "engines");
        row.State.Should().Be(HealthStates.Failing);
        row.Cause.Should().StartWith("Could not list engines.").And.Contain("refused").And.NotContain("No engine has been added");
        row.CauseCode.Should().Be("refused");
        row.SetUpLink.Should().BeNull();
        Json(report).Should().NotContain(Secret).And.NotContain("arango.internal");
        // Check now on it reports the same and is not a 404
        (await Service(src).CheckNowAsync(Co, "engines", default))!.State.Should().Be(HealthStates.Failing);
        // once the list reads again and is empty, it is Not set up again
        src.ListError = null;
        (await Service(src).ReportAsync(Co, default)).Rows.Single(r => r.Key == "engines").State.Should().Be(HealthStates.NotSetUp);
    }

    [Fact]
    public async Task An_engine_with_an_address_that_cannot_be_read_is_failing_and_only_an_empty_one_is_not_set_up()
    {
        var src = new Sources { Engines = new() { new("e1", "Odd", "not a valid address ::"), new("e2", "Blank", " ") } };
        var rows = (await Service(src).ReportAsync(Co, default)).Rows;
        var odd = rows.Single(r => r.Key == "engine:e1");
        odd.State.Should().Be(HealthStates.Failing);
        odd.CauseCode.Should().Be("bad_address");
        rows.Single(r => r.Key == "engine:e2").State.Should().Be(HealthStates.NotSetUp);
    }

    [Fact]
    public async Task Engines_listing_that_hangs_ends_at_the_timeout_as_failing()
    {
        _cache.Timeout = TimeSpan.FromMilliseconds(200);
        var src = new HangingEngines();
        var row = (await new SystemHealthService(_db, src, Config(), _cache).ReportAsync(Co, default)).Rows.Single(r => r.Key == "engines");
        row.State.Should().Be(HealthStates.Failing);
        row.CauseCode.Should().Be("timed_out");
        // the listing itself is told to stop, so it does not keep running after the page has answered
        (await Task.WhenAny(src.Stopped.Task, Task.Delay(2000))).Should().Be(src.Stopped.Task);
    }

    private sealed class HangingEngines : IHealthSources
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task PingDatabaseAsync(CancellationToken ct) => Task.CompletedTask;
        public Task PingGraphAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<List<EngineRef>> ListEnginesAsync(CancellationToken ct)
        {
            var hang = new TaskCompletionSource<List<EngineRef>>();
            ct.Register(() => { Stopped.TrySetResult(); hang.TrySetCanceled(ct); });
            return hang.Task;
        }
        public Task<string?> TestConnectionAsync(long companyId, long connectionId, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task More_than_100_connections_and_engines_are_all_listed_and_all_checked_on_open()
    {
        var ids = new List<long>();
        for (var i = 0; i < 150; i++) ids.Add(await AddConnectionAsync($"factory-test {i:D3}"));
        var src = new Sources { Engines = Enumerable.Range(0, 120).Select(i => new EngineRef($"e{i:D3}", $"Engine {i:D3}", "")).ToList() };
        var svc = Service(src);
        var rows = (await svc.ReportAsync(Co, default)).Rows;

        rows.Where(r => r.Key.StartsWith("connection:")).Select(r => r.Key).Should().BeEquivalentTo(ids.Select(id => $"connection:{id}"));
        rows.Count(r => r.Key.StartsWith("engine:")).Should().Be(120);
        // every row is checked on opening the page and is exactly Healthy, Failing or Not set up
        src.Tests.Should().Be(150);
        rows.Should().OnlyContain(r => r.State == HealthStates.Healthy || r.State == HealthStates.Failing || r.State == HealthStates.NotSetUp);
        rows.Should().OnlyContain(r => r.CheckedAt != null);
        rows.Where(r => r.Key.StartsWith("connection:")).Should().OnlyContain(r => r.State == HealthStates.Healthy);
        rows.Where(r => r.Key.StartsWith("engine:")).Should().OnlyContain(r => r.State == HealthStates.NotSetUp);

        // a second opening within the cache time uses the cached results; Check now runs one row again
        var last = $"connection:{ids[^1]}";
        (await svc.ReportAsync(Co, default)).Rows.Single(r => r.Key == last).State.Should().Be(HealthStates.Healthy);
        src.Tests.Should().Be(150);
        (await svc.CheckNowAsync(Co, last, default))!.State.Should().Be(HealthStates.Healthy);
        src.Tests.Should().Be(151);
    }

    [Theory]
    [InlineData("Connection refused", "refused")]
    [InlineData("The operation has timed out.", "timed_out")]
    [InlineData("No such host is known", "host_not_found")]
    [InlineData("Login failed for user 'sa'", "rejected")]
    [InlineData("The SSL connection could not be established", "tls")]
    [InlineData("something odd", "unknown")]
    public void Error_texts_map_to_the_fixed_vocabulary(string text, string code) => HealthCauses.FromMessage(text).Code.Should().Be(code);

    // A10
    private SystemHealthController Controller(params string[] scopes)
    {
        var c = new SystemHealthController(Service(new Sources()), new Me(), new Audit(_db));
        c.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) },
        };
        return c;
    }

    [Fact]
    public async Task A_user_without_the_admin_permission_is_refused_and_gets_no_health_data()
    {
        await AddConnectionAsync("factory-test hidden");
        var bea = Controller("connections:connectionsList", "products:productsList");
        var get = await bea.Get(default) as ObjectResult;
        get!.StatusCode.Should().Be(403);
        Json(get.Value!).Should().NotContain("hidden").And.NotContain("rows");
        var check = await bea.Check(new SystemHealthController.CheckRequest("database"), default) as ObjectResult;
        check!.StatusCode.Should().Be(403);
        (await Controller().Get(default) as ObjectResult)!.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task The_admin_is_allowed_and_check_now_is_audited()
    {
        var audit = new Audit(_db);
        var owner = new SystemHealthController(Service(new Sources()), new Me(), audit)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "aimodels:aimodelsList") }, "test")) } },
        };
        (await owner.Get(default) as OkObjectResult).Should().NotBeNull();
        (await owner.Check(new SystemHealthController.CheckRequest("database"), default) as OkObjectResult).Should().NotBeNull();
        audit.Written.Should().Contain("health.check:database");
        (await owner.Check(new SystemHealthController.CheckRequest("connection:999"), default)).Should().BeOfType<NotFoundObjectResult>();
    }
}
