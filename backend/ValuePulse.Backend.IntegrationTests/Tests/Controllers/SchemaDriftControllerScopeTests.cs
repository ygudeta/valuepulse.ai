using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.SchemaDrift;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Controllers;

/// <summary>
/// Schema change endpoints run against an in-memory database with the graph lookup (table → connection), the access guard and
/// the current user stubbed: another company's table is a 404 on every endpoint, history is per connection, a refresh is queued
/// once however many requests arrive together, and what-if uses the same rules as a real change.
/// </summary>
public class SchemaDriftControllerScopeTests
{
    private const long Company = 1, OtherCompany = 2, MyConn = 11, MySecondConn = 12, OtherConn = 21;
    private const string MyTable = "orders_k", OtherTable = "payroll_k", Unknown = "nope_k";

    private sealed class FakeUser : ICurrentUserContext
    {
        public long UserId { get; init; } = 100;
        public long CompanyId { get; init; } = Company;
        public long RoleId { get; init; } = 1;
    }

    private sealed class AllowAll : ITableAccessGuard
    {
        public readonly List<string> Checked = new();
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        { Checked.Add(tableKey); return Task.FromResult<string?>(null); }
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    private sealed class FakeJobs : IBackgroundJobClient
    {
        public int Created;
        public string Create(Job job, IState state) => (Interlocked.Increment(ref Created)).ToString();
        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }

    /// <summary>The controller with the graph's "which connection is this table on" answered from a map.</summary>
    private sealed class TestController : SchemaDriftController
    {
        private readonly Dictionary<string, long> _tableConnections;
        public TestController(AppDbContext db, ITableAccessGuard guard, ICurrentUserContext user, IBackgroundJobClient jobs, Dictionary<string, long> tableConnections)
            : base(db, null!, guard, user, new SchemaImpactService(null!, null!, null!, null!, null!, null!, null!), jobs)
        {
            _tableConnections = tableConnections;
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        }
        protected override Task<long> ConnectionOfAsync(string key) => Task.FromResult(_tableConnections.TryGetValue(key, out var c) ? c : 0L);
        protected override Task<List<string>> KeysIgnoringCaseAsync(string key) =>
            Task.FromResult(_tableConnections.Keys.Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    private sealed class DenyAll : ITableAccessGuard
    {
        public readonly List<string> Checked = new();
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default)
        { Checked.Add(tableKey); return Task.FromResult<string?>("You don't have technical access to this table."); }
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    private static readonly Dictionary<string, long> Graph = new() { [MyTable] = MyConn, [OtherTable] = OtherConn };

    private static (AppDbContext Db, InMemoryDatabaseRoot Root, string Name) NewDb()
    {
        var root = new InMemoryDatabaseRoot();
        var name = "schema-drift-" + Guid.NewGuid();
        return (Open(root, name), root, name);
    }

    private static AppDbContext Open(InMemoryDatabaseRoot root, string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name, root).Options);

    private static ConnectionDB Conn(long id, long company) => new()
    {
        Id = id, CompanyId = company, Name = "factory-test conn " + id, Type = "database", Status = "active", Note = "-", PlatformName = "snowflake", Resource = new(), Auth = new(),
    };

    private static string Cols(params (string Name, string Type)[] cols) => SchemaDiff.Serialize(cols.Select(c => new SchemaColumn(c.Name, c.Type, "YES")).ToList());

    private static async Task<(long MyChange, long OtherChange)> SeedAsync(AppDbContext db)
    {
        db.Connections.AddRange(Conn(MyConn, Company), Conn(MySecondConn, Company), Conn(OtherConn, OtherCompany));
        db.SchemaSnapshots.AddRange(
            new SchemaSnapshotDb { CompanyId = Company, ConnectionId = MyConn, TableKey = MyTable, TableName = "orders", TakenAt = DateTime.UtcNow.AddHours(-2), ColumnsJson = Cols(("id", "integer"), ("amount", "integer")) },
            // the same key on another connection of the same company: newer, and with a column the real table does not have
            new SchemaSnapshotDb { CompanyId = Company, ConnectionId = MySecondConn, TableKey = MyTable, TableName = "orders", TakenAt = DateTime.UtcNow, ColumnsJson = Cols(("id", "integer"), ("second_only", "text")) },
            new SchemaSnapshotDb { CompanyId = OtherCompany, ConnectionId = OtherConn, TableKey = OtherTable, TableName = "payroll", TakenAt = DateTime.UtcNow, ColumnsJson = Cols(("salary", "integer")) });
        var mine = new SchemaChangeDb { CompanyId = Company, ConnectionId = MyConn, TableKey = MyTable, TableName = "orders", ChangesJson = SchemaDiff.Serialize(new[] { new SchemaChange("added", "amount", null, "integer", false) }), Safe = 1 };
        var second = new SchemaChangeDb { CompanyId = Company, ConnectionId = MySecondConn, TableKey = MyTable, TableName = "orders", ChangesJson = "[]" };
        var theirs = new SchemaChangeDb { CompanyId = OtherCompany, ConnectionId = OtherConn, TableKey = OtherTable, TableName = "payroll", ChangesJson = SchemaDiff.Serialize(new[] { new SchemaChange("removed", "salary", "integer", null, true) }), Breaking = 1 };
        db.SchemaChanges.AddRange(mine, second, theirs);
        db.SchemaRefreshes.Add(new SchemaRefreshDb { CompanyId = Company, ConnectionId = MyConn, Status = "failed", Error = "Npgsql.NpgsqlException: Failed to connect to 10.0.0.5:5432 password=hunter2" });
        await db.SaveChangesAsync();
        return (mine.Id, theirs.Id);
    }

    private static JsonElement Body(ActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value);

    private static void ShouldBeNotFound(ActionResult r, string message)
    {
        r.Should().BeOfType<NotFoundObjectResult>();
        Body(r).GetProperty("message").GetString().Should().Be(message);
    }

    [Fact]
    public async Task Another_companys_table_is_not_found_on_every_endpoint_like_an_unknown_one()
    {
        var (db, _, _) = NewDb();
        var (_, otherChange) = await SeedAsync(db);
        var guard = new AllowAll();
        var jobs = new FakeJobs();
        var c = new TestController(db, guard, new FakeUser(), jobs, Graph);

        foreach (var key in new[] { OtherTable, "Table/" + OtherTable, Unknown })
        {
            ShouldBeNotFound(await c.Table(key, default), SchemaDriftController.TableNotFound);
            ShouldBeNotFound(await c.WhatIf(key, new WhatIfRequest { Column = "salary" }, default), SchemaDriftController.TableNotFound);
            ShouldBeNotFound(await c.Refresh(key, default), SchemaDriftController.TableNotFound);
        }
        ShouldBeNotFound(await c.ChangeImpact(otherChange, default), SchemaDriftController.ChangeNotFound);
        ShouldBeNotFound(await c.Review(otherChange, default), SchemaDriftController.ChangeNotFound);
        ShouldBeNotFound(await c.ChangeImpact(999_999, default), SchemaDriftController.ChangeNotFound);

        guard.Checked.Should().BeEmpty("ownership is confirmed before anything else");
        jobs.Created.Should().Be(0);
        (await db.JobExecutions.CountAsync()).Should().Be(0);
        (await db.SchemaChanges.SingleAsync(x => x.Id == otherChange)).ReviewedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_change_whose_table_now_resolves_to_another_companys_connection_is_not_found()
    {
        var (db, _, _) = NewDb();
        var (myChange, _) = await SeedAsync(db);
        var moved = new Dictionary<string, long> { [MyTable] = OtherConn };
        var c = new TestController(db, new AllowAll(), new FakeUser(), new FakeJobs(), moved);
        ShouldBeNotFound(await c.ChangeImpact(myChange, default), SchemaDriftController.ChangeNotFound);
        ShouldBeNotFound(await c.Review(myChange, default), SchemaDriftController.ChangeNotFound);
    }

    [Fact]
    public async Task History_is_only_the_tables_own_connection_and_no_raw_error_is_shown()
    {
        var (db, _, _) = NewDb();
        var (myChange, _) = await SeedAsync(db);
        var c = new TestController(db, new AllowAll(), new FakeUser(), new FakeJobs(), Graph);

        var body = Body(await c.Table(MyTable, default));
        body.GetProperty("snapshots").GetArrayLength().Should().Be(1);
        body.GetProperty("current").GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("Name").GetString()).Should().Equal("id", "amount");
        body.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Should().Equal(myChange);
        var error = body.GetProperty("lastRefresh").GetProperty("error").GetString();
        error.Should().Be(SchemaDiff.FailedMessage);
        error.Should().NotContain("Npgsql").And.NotContain("hunter2");
    }

    [Fact]
    public async Task What_if_rejects_a_column_that_is_not_in_the_latest_snapshot_of_this_connection()
    {
        var (db, _, _) = NewDb();
        await SeedAsync(db);
        var c = new TestController(db, new AllowAll(), new FakeUser(), new FakeJobs(), Graph);

        var typo = await c.WhatIf(MyTable, new WhatIfRequest { Column = "amonut" }, default);
        typo.Should().BeOfType<BadRequestObjectResult>();
        Body(typo).GetProperty("message").GetString().Should().Contain("amonut").And.Contain("not in the latest snapshot");

        // a column only the other connection's table has is not this table's column
        (await c.WhatIf(MyTable, new WhatIfRequest { Column = "second_only" }, default)).Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task What_if_a_widening_retype_has_no_impacts_like_a_real_safe_change()
    {
        var (db, _, _) = NewDb();
        var (myChange, _) = await SeedAsync(db);
        // the impact service has no graph or database: reaching the impact search would throw
        var c = new TestController(db, new AllowAll(), new FakeUser(), new FakeJobs(), Graph);

        var r = Body(await c.WhatIf(MyTable, new WhatIfRequest { Action = "retype", Column = "AMOUNT", NewType = "bigint" }, default));
        r.GetProperty("breaking").GetBoolean().Should().BeFalse();
        r.GetProperty("column").GetString().Should().Be("amount");
        r.GetProperty("impact").GetProperty("Items").GetArrayLength().Should().Be(0);
        r.GetProperty("impact").GetProperty("Hidden").GetInt32().Should().Be(0);

        // the real safe-only change gives the same empty answer
        var real = Body(await c.ChangeImpact(myChange, default));
        real.GetProperty("Items").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Many_refresh_requests_at_once_queue_one_job()
    {
        var (db, root, name) = NewDb();
        await SeedAsync(db);
        var jobs = new FakeJobs();
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(async _ =>
        {
            await using var own = Open(root, name);
            var c = new TestController(own, new AllowAll(), new FakeUser(), jobs, Graph);
            await Task.Yield();
            return Body(await c.Refresh(MyTable, default)).GetProperty("started").GetBoolean();
        }));
        results.Count(x => x).Should().Be(1);
        jobs.Created.Should().Be(1);
        await using var check = Open(root, name);
        (await check.JobExecutions.CountAsync(j => j.ConnectionId == MyConn && j.JobType == JobType.MetadataExtraction)).Should().Be(1);
    }

    [Fact]
    public async Task The_gate_queues_again_once_the_last_refresh_finished()
    {
        var (db, _, _) = NewDb();
        await SeedAsync(db);
        var conn = await db.Connections.SingleAsync(x => x.Id == MyConn);
        var first = await SchemaRefreshGate.TryQueueAsync(db, conn, default);
        first.Should().NotBeNull();
        (await SchemaRefreshGate.TryQueueAsync(db, conn, default)).Should().BeNull();
        first!.Status = JobStatus.Succeeded;
        await db.SaveChangesAsync();
        (await SchemaRefreshGate.TryQueueAsync(db, conn, default)).Should().NotBeNull();
    }

    /// <summary>
    /// The advisory lock that makes the check-and-insert atomic across app instances: while one transaction holds a connection's
    /// lock, another waits for it; a different connection is not blocked. Runs only when TEST_POSTGRES_CONNECTION names a scratch
    /// Postgres; it never falls back to a local app database.
    /// </summary>
    [Fact]
    public async Task The_postgres_lock_serialises_refreshes_of_one_connection_only()
    {
        var cs = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (string.IsNullOrWhiteSpace(cs)) return; // opt-in: no scratch Postgres named, the in-process tests above still run
        AppDbContext Pg() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).Options);
        await using var a = Pg();
        try { await a.Database.OpenConnectionAsync(); }
        catch (Exception) { return; } // no Postgres here: the in-process tests above still run
        await using var b = Pg();
        await using var other = Pg();
        var id = 900_000_000L + Random.Shared.Next(1_000_000);

        await using var txA = await a.Database.BeginTransactionAsync();
        await SchemaRefreshGate.LockAsync(a, id, default);

        await using var txOther = await other.Database.BeginTransactionAsync();
        var otherConn = SchemaRefreshGate.LockAsync(other, id + 1, default);
        (await Task.WhenAny(otherConn, Task.Delay(5000))).Should().Be(otherConn, "another connection's refresh is not blocked");
        await txOther.CommitAsync();

        await using var txB = await b.Database.BeginTransactionAsync();
        var waiting = SchemaRefreshGate.LockAsync(b, id, default);
        (await Task.WhenAny(waiting, Task.Delay(700))).Should().NotBe(waiting, "the same connection waits for the first refresh");
        await txA.CommitAsync();
        (await Task.WhenAny(waiting, Task.Delay(5000))).Should().Be(waiting);
        await txB.CommitAsync();
    }

    [Fact]
    public async Task A_case_variant_of_the_key_is_the_same_table_for_the_access_check_and_the_history()
    {
        var (db, _, _) = NewDb();
        var (myChange, _) = await SeedAsync(db);
        var guard = new AllowAll();
        var c = new TestController(db, guard, new FakeUser(), new FakeJobs(), Graph);

        foreach (var id in new[] { "ORDERS_K", " Table/Orders_K ", "table/orders_k" })
        {
            var body = Body(await c.Table(id, default));
            body.GetProperty("snapshots").GetArrayLength().Should().Be(1);
            body.GetProperty("changes").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).Should().Equal(myChange);
            (await c.WhatIf(id, new WhatIfRequest { Action = "retype", Column = "amount", NewType = "bigint" }, default)).Should().BeOfType<OkObjectResult>();
        }
        guard.Checked.Should().OnlyContain(k => k == MyTable, "the access check reads the same stored key the history is looked up by");
    }

    [Fact]
    public async Task A_case_variant_of_another_companys_key_is_still_not_found()
    {
        var (db, _, _) = NewDb();
        await SeedAsync(db);
        var guard = new AllowAll();
        var c = new TestController(db, guard, new FakeUser(), new FakeJobs(), Graph);
        foreach (var id in new[] { "PAYROLL_K", "Table/Payroll_K" })
        {
            ShouldBeNotFound(await c.Table(id, default), SchemaDriftController.TableNotFound);
            ShouldBeNotFound(await c.Refresh(id, default), SchemaDriftController.TableNotFound);
        }
        guard.Checked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_table_the_caller_may_not_read_is_refused_without_its_schema()
    {
        var (db, _, _) = NewDb();
        await SeedAsync(db);
        var c = new TestController(db, new DenyAll(), new FakeUser(), new FakeJobs(), Graph);
        var r = await c.Table("ORDERS_K", default);
        ((ObjectResult)r).StatusCode.Should().Be(403);
        Body(r).ToString().Should().NotContain("amount");
    }

    [Fact]
    public async Task PulseIQ_answers_only_about_a_table_of_the_askers_company_that_they_may_read()
    {
        var (db, _, _) = NewDb();
        await SeedAsync(db);
        var user = new ClaimsPrincipal();
        var candidates = new List<(string, long)> { (OtherTable, OtherConn), (MyTable, MyConn) };

        var deny = new DenyAll();
        (await SchemaImpactQuestion.FirstReadableAsync(db, deny, Company, user, candidates, default)).Should().BeNull();
        deny.Checked.Should().Equal(new[] { MyTable }, "another company's table is skipped before any access check");

        (await SchemaImpactQuestion.FirstReadableAsync(db, new AllowAll(), Company, user, candidates, default)).Should().Be(MyTable);
        (await SchemaImpactQuestion.FirstReadableAsync(db, new AllowAll(), Company, user, new List<(string, long)> { (OtherTable, OtherConn) }, default)).Should().BeNull();
    }
}
