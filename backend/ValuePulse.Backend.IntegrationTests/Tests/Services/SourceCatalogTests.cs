using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Catalog details from warehouse catalogs. The readers are tested at the connector boundary with recorded rows (no
/// warehouse credentials on this machine): what each platform's reader asks for, what it turns into, what it skips and why,
/// and that nothing but a read statement is ever sent. The sync is tested on an in-memory database with a fake catalog.
/// </summary>
public class SourceCatalogTests
{
    private sealed class FakeSql : ISourceSql
    {
        private readonly Func<string, List<Dictionary<string, string?>>> _answer;
        public FakeSql(Func<string, List<Dictionary<string, string?>>> answer) => _answer = answer;
        public Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct) => Task.FromResult(_answer(sql));
    }

    private static Dictionary<string, string?> Row(params (string, string?)[] cells) => cells.ToDictionary(c => c.Item1, c => c.Item2);

    // ----- the read-only guard (A14)

    [Theory]
    [InlineData("INSERT INTO t VALUES (1)")]
    [InlineData("ALTER TABLE t SET TAGS ('a' = 'b')")]
    [InlineData("COMMENT ON TABLE t IS 'x'")]
    [InlineData("GRANT SELECT ON t TO u")]
    [InlineData("SELECT 1; DROP TABLE t")]
    [InlineData("CREATE TAG x")]
    [InlineData("SELECT * FROM t WHERE x = (UPDATE t SET a = 1)")]
    public async Task Guard_refuses_anything_that_would_write_change_structure_grant_or_tag(string sql)
    {
        var guard = new ReadOnlySql(new FakeSql(_ => new()));
        var act = () => guard.QueryAsync(sql, CancellationToken.None);
        await act.Should().ThrowAsync<SourceWriteRefusedException>();
        guard.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Guard_lets_reads_through_and_ignores_keywords_inside_text_values()
    {
        var guard = new ReadOnlySql(new FakeSql(_ => new()));
        await guard.QueryAsync("SELECT comment FROM t WHERE tag_name = 'set drop grant'", CancellationToken.None);
        await guard.QueryAsync("WITH x AS (SELECT a FROM t) SELECT a FROM x", CancellationToken.None);
        guard.Sent.Should().HaveCount(2);
    }

    // ----- Databricks (A2, A10)

    private static List<Dictionary<string, string?>> DbxAnswer(string sql)
    {
        if (sql.Contains(".information_schema.tables"))
            return new() { Row(("table_schema", "sales"), ("table_name", "factory_test_orders"), ("comment", "Orders placed online"), ("table_owner", "data-team")) };
        if (sql.Contains(".information_schema.columns"))
            return new() { Row(("table_schema", "sales"), ("table_name", "factory_test_orders"), ("column_name", "total"), ("comment", "Order total in EUR")) };
        if (sql.Contains("table_tags")) return new() { Row(("schema_name", "sales"), ("table_name", "factory_test_orders"), ("tag_name", "pii"), ("tag_value", "no")) };
        if (sql.Contains("column_tags")) return new();
        if (sql.Contains("table_privileges")) return new() { Row(("grantee", "analysts"), ("table_schema", "sales"), ("table_name", "factory_test_orders"), ("privilege_type", "SELECT")) };
        return new();
    }

    [Fact]
    public async Task Databricks_reads_comments_owner_tags_and_privileges_with_reads_only()
    {
        var guard = new ReadOnlySql(new FakeSql(DbxAnswer));
        var r = await new DatabricksCatalogReader(guard, "main").ReadAsync(CancellationToken.None);
        r.Skips.Should().BeEmpty();
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Column == null && i.Value == "Orders placed online");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Column == "total");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Owner && i.Value == "data-team");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Tag && i.Name == "pii" && i.Value == "no");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Grant && i.Name == "analysts" && i.Value == "SELECT");
        guard.Sent.Should().OnlyContain(s => s.TrimStart().StartsWith("SELECT"));
    }

    [Fact]
    public async Task Databricks_a_refused_part_is_skipped_with_the_privilege_and_the_rest_still_syncs()
    {
        var guard = new ReadOnlySql(new FakeSql(sql => sql.Contains("table_privileges")
            ? throw new InvalidOperationException("403 PERMISSION_DENIED: user cannot select")
            : DbxAnswer(sql)));
        var r = await new DatabricksCatalogReader(guard, "main").ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description);
        r.Items.Should().NotContain(i => i.Kind == SourceKind.Grant);
        var skip = r.Skips.Should().ContainSingle().Subject;
        skip.Area.Should().Be("Source access");
        skip.Reason.Should().Contain("Missing privilege").And.Contain("table_privileges");
        skip.Fix.Should().NotBeEmpty();
        skip.Reason.Should().NotContain("cannot select"); // the raw error text is not kept
    }

    // ----- Snowflake (A3)

    [Fact]
    public async Task Snowflake_reads_comments_tags_and_grants()
    {
        var guard = new ReadOnlySql(new FakeSql(sql =>
        {
            if (sql.Contains("INFORMATION_SCHEMA.TABLES")) return new() { Row(("table_schema", "PUBLIC"), ("table_name", "FACTORY_TEST_T"), ("comment", "A test table"), ("table_owner", "SYSADMIN")) };
            if (sql.Contains("INFORMATION_SCHEMA.COLUMNS")) return new();
            if (sql.Contains("tag_references")) return new() { Row(("object_schema", "PUBLIC"), ("object_name", "FACTORY_TEST_T"), ("column_name", null), ("tag_name", "SENSITIVITY"), ("tag_value", "low")) };
            if (sql.Contains("TABLE_PRIVILEGES")) return new() { Row(("grantee", "ANALYST"), ("table_schema", "PUBLIC"), ("table_name", "FACTORY_TEST_T"), ("privilege_type", "SELECT")) };
            return new();
        }));
        var r = await new SnowflakeCatalogReader(guard, "DEMO").ReadAsync(CancellationToken.None);
        r.Skips.Should().BeEmpty();
        r.Items.Should().Contain(i => i.Kind == SourceKind.Tag && i.Name == "SENSITIVITY" && i.Value == "low");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Grant && i.Name == "ANALYST");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Value == "A test table");
        guard.Sent.Should().OnlyContain(s => s.TrimStart().StartsWith("SELECT"));
    }

    [Fact]
    public async Task Snowflake_edition_without_tags_skips_the_tags_with_the_reason_and_comments_still_sync()
    {
        var guard = new ReadOnlySql(new FakeSql(sql =>
        {
            if (sql.Contains("tag_references")) throw new InvalidOperationException("SQL compilation error: tags are not supported in this edition");
            if (sql.Contains("INFORMATION_SCHEMA.TABLES")) return new() { Row(("table_schema", "PUBLIC"), ("table_name", "T"), ("comment", "Hello")) };
            return new();
        }));
        var r = await new SnowflakeCatalogReader(guard, "DEMO").ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Value == "Hello");
        var skip = r.Skips.Should().ContainSingle().Subject;
        skip.Area.Should().Be("Tags");
        skip.Reason.Should().Contain("Enterprise");
    }

    [Fact]
    public async Task Snowflake_database_name_with_a_quote_cannot_break_out_of_the_statement()
    {
        var guard = new ReadOnlySql(new FakeSql(_ => new()));
        await new SnowflakeCatalogReader(guard, "D'\\; DROP TABLE x --").ReadAsync(CancellationToken.None);
        guard.Sent.Should().NotBeEmpty();
        // the name stays inside one quoted literal: the quote is doubled and the backslash doubled (Snowflake treats \ as an escape)
        guard.Sent.Should().OnlyContain(s => !s.Contains("snowflake.account_usage") || s.Contains("= 'D''\\\\; DROP TABLE x --' AND"));
    }

    // ----- BigQuery (A4)

    private sealed class FakeBq : IBigQueryCatalogApi
    {
        public bool Dataplex { get; init; }
        public Task<List<string>> ListDatasetsAsync(CancellationToken ct) => Task.FromResult(new List<string> { "ds" });
        public Task<List<string>> ListTablesAsync(string dataset, CancellationToken ct) => Task.FromResult(new List<string> { "factory_test_t" });
        public Task<BigQueryTableInfo> GetTableAsync(string dataset, string table, CancellationToken ct) => Task.FromResult(
            new BigQueryTableInfo("ds", "factory_test_t", "A table", new Dictionary<string, string> { ["team"] = "growth", ["owner"] = "ana@example.test" }, new Dictionary<string, string> { ["id"] = "Row id" }));
        public Task<List<BigQueryGrant>> GetDatasetAccessAsync(string dataset, CancellationToken ct) => Task.FromResult(new List<BigQueryGrant> { new("ds", "group@example.test", "READER") });
        public Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct) =>
            Dataplex ? Task.FromResult(new List<BigQueryAspect> { new("ds", "factory_test_t", null, "governance", "{\"tier\":\"gold\"}") })
                     : throw new DataplexNotEnabledException("off");
    }

    [Fact]
    public async Task BigQuery_reads_description_labels_and_dataset_access_and_lists_dataplex_as_skipped_when_off()
    {
        var r = await new BigQueryCatalogReader(new FakeBq { Dataplex = false }).ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Column == null && i.Value == "A table");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Column == "id");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Tag && i.Name == "team" && i.Value == "growth");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Owner && i.Value == "ana@example.test");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Grant && i.Name == "group@example.test");
        r.Skips.Should().ContainSingle(s => s.Area == "Dataplex aspects" && s.Reason.Contains("not enabled"));
    }

    [Fact]
    public async Task BigQuery_dataplex_aspects_appear_only_when_enabled()
    {
        var r = await new BigQueryCatalogReader(new FakeBq { Dataplex = true }).ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Name == "aspect:governance");
        r.Skips.Should().BeEmpty();
    }

    // ----- the sync (A1, A6, A9, A11)

    private sealed class FakeTargets : ICatalogTargets
    {
        public Dictionary<string, string?> Tables { get; } = new() { ["t1"] = null };
        public Dictionary<string, string?> Columns { get; } = new() { ["c1"] = null };
        public Dictionary<string, string?> Notes { get; } = new() { ["t1"] = null };
        public Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct) => Task.FromResult(new List<TargetTable>
        {
            new("t1", "sales", "orders", Tables["t1"], new() { new TargetColumn("c1", "total", Columns["c1"]) }, Notes["t1"]),
        });
        public Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct) { Notes[tableKey] = note; return Task.CompletedTask; }
        public Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct) { Tables[tableKey] = text; return Task.CompletedTask; }
        public Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct) { Columns[columnKey] = text; return Task.CompletedTask; }
    }

    private sealed class FakeReaders : ISourceCatalogReaderFactory
    {
        public SourceReadResult Result { get; set; } = new();
        private sealed class R : ISourceCatalogReader
        {
            private readonly SourceReadResult _r; public R(SourceReadResult r) => _r = r;
            public string Platform => "Databricks";
            public Task<SourceReadResult> ReadAsync(CancellationToken ct) => Task.FromResult(_r);
        }
        public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) => (new R(Result), null);
    }

    private static (AppDbContext db, SourceCatalogSyncService svc, FakeTargets targets, FakeReaders readers) Setup()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Connections.Add(new ConnectionDB { Id = 5, CompanyId = 1, Name = "dbx", PlatformName = "databricks", Type = "databricks", Status = "active", Note = "", Auth = new(), Resource = new ResourceDetailPost { Catalog = "main" } });
        db.SaveChanges();
        var targets = new FakeTargets();
        var readers = new FakeReaders();
        readers.Result.Items.AddRange(new[]
        {
            new SourceItem("sales", "orders", null, SourceKind.Description, "description", "Orders placed online"),
            new SourceItem("sales", "orders", "total", SourceKind.Description, "description", "Order total"),
            new SourceItem("sales", "orders", null, SourceKind.Tag, "pii", "no"),
            new SourceItem("sales", "orders", null, SourceKind.Owner, "owner", "data-team"),
            new SourceItem("sales", "orders", null, SourceKind.Grant, "analysts", "SELECT"),
        });
        return (db, new SourceCatalogSyncService(db, targets, readers, NullLogger<SourceCatalogSyncService>.Instance), targets, readers);
    }

    [Fact]
    public async Task Sync_adds_everything_once_and_fills_empty_descriptions()
    {
        var (db, svc, targets, _) = Setup();
        var s = (await svc.SyncAsync(1, 5, "manual", 7, default))!;
        s.Added.Should().Be(5);
        s.Updated.Should().Be(0);
        s.KeptEdit.Should().Be(0);
        targets.Tables["t1"].Should().Be("Orders placed online");
        targets.Columns["c1"].Should().Be("Order total");
        (await db.SourceDetails.CountAsync()).Should().Be(5);
        (await db.SourceSyncRuns.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task PulseIQ_reads_a_from_source_note_with_description_and_tags_but_no_owner_or_grant()
    {
        var (_, svc, targets, _) = Setup();
        await svc.SyncAsync(1, 5, "manual", 7, default);
        var note = targets.Notes["t1"]!;
        note.Should().StartWith("From source (databricks");
        note.Should().Contain("Orders placed online").And.Contain("pii=no");
        note.Should().NotContain("data-team").And.NotContain("analysts");
    }

    [Fact]
    public async Task Sync_twice_without_a_source_change_adds_nothing_updates_nothing_and_makes_no_duplicates()
    {
        var (db, svc, _, _) = Setup();
        await svc.SyncAsync(1, 5, "manual", 7, default);
        var s = (await svc.SyncAsync(1, 5, "schedule", null, default))!;
        // a due scheduled run records its own summary
        (await db.SourceSyncRuns.CountAsync(r => r.Trigger == "schedule")).Should().Be(1);
        s.Added.Should().Be(0);
        s.Updated.Should().Be(0);
        s.Unchanged.Should().Be(5);
        (await db.SourceDetails.CountAsync()).Should().Be(5);
        (await db.SourceDetails.CountAsync(d => d.Kind == "tag")).Should().Be(1);
        (await db.SourceDetails.CountAsync(d => d.Kind == "owner")).Should().Be(1);
        (await db.SourceDetails.CountAsync(d => d.Kind == "grant")).Should().Be(1);
    }

    [Fact]
    public async Task A_persons_edit_is_never_overwritten_and_the_source_text_is_kept_beside_it()
    {
        var (db, svc, targets, readers) = Setup();
        await svc.SyncAsync(1, 5, "manual", 7, default);
        targets.Tables["t1"] = "Our own wording"; // a person edits the page
        readers.Result.Items.RemoveAll(i => i.Kind == SourceKind.Description && i.Column == null);
        readers.Result.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Description, "description", "Orders (changed at the source)"));
        var s = (await svc.SyncAsync(1, 5, "manual", 7, default))!;
        s.KeptEdit.Should().Be(1);
        targets.Tables["t1"].Should().Be("Our own wording");
        var row = await db.SourceDetails.SingleAsync(d => d.Kind == "description" && d.ColumnKey == "");
        row.Value.Should().Be("Orders (changed at the source)");
    }

    [Fact]
    public async Task A_change_at_the_source_updates_the_text_the_sync_itself_wrote()
    {
        var (_, svc, targets, readers) = Setup();
        await svc.SyncAsync(1, 5, "manual", 7, default);
        readers.Result.Items.RemoveAll(i => i.Kind == SourceKind.Description && i.Column == null);
        readers.Result.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Description, "description", "Orders v2"));
        var s = (await svc.SyncAsync(1, 5, "manual", 7, default))!;
        s.Updated.Should().Be(1);
        s.KeptEdit.Should().Be(0);
        targets.Tables["t1"].Should().Be("Orders v2");
    }

    [Theory]
    [InlineData(null, null, "src", SourceCatalogSyncService.DescriptionOutcome.Write)]
    [InlineData("", null, "src", SourceCatalogSyncService.DescriptionOutcome.Write)]
    [InlineData("src", null, "src", SourceCatalogSyncService.DescriptionOutcome.Same)]
    [InlineData("old src", "old src", "src", SourceCatalogSyncService.DescriptionOutcome.Write)]
    [InlineData("typed by a person", "old src", "src", SourceCatalogSyncService.DescriptionOutcome.Kept)]
    [InlineData("typed by a person", null, "src", SourceCatalogSyncService.DescriptionOutcome.Kept)]
    public void Decide_never_replaces_text_somebody_else_wrote(string? current, string? applied, string source, SourceCatalogSyncService.DescriptionOutcome expected) =>
        SourceCatalogSyncService.Decide(current, applied, source).Should().Be(expected);

    [Fact]
    public async Task What_the_source_no_longer_holds_is_hidden_but_a_skipped_part_is_not_treated_as_gone()
    {
        var (db, svc, _, readers) = Setup();
        await svc.SyncAsync(1, 5, "manual", 7, default);
        readers.Result.Items.RemoveAll(i => i.Kind == SourceKind.Tag);
        readers.Result.Skips.Add(new SourceSkip("Source access", "Missing privilege: x", "grant it"));
        readers.Result.Items.RemoveAll(i => i.Kind == SourceKind.Grant);
        var s = (await svc.SyncAsync(1, 5, "manual", 7, default))!;
        (await db.SourceDetails.CountAsync(d => d.Kind == "tag")).Should().Be(0); // gone, not left behind
        (await db.SourceDetails.SingleAsync(d => d.Kind == "grant")).RemovedAt.Should().BeNull();
        s.Skipped.Should().Be(1);
        s.Status.Should().Be("partial");
    }

    [Fact]
    public async Task Sync_never_touches_permissions_roles_or_sharing()
    {
        var (db, svc, _, _) = Setup();
        var before = (await db.ResourceGrants.CountAsync(), await db.Roles.CountAsync(), await db.ResourceGrantPermissions.CountAsync(), await db.ResourceGrantPrincipals.CountAsync());
        await svc.SyncAsync(1, 5, "manual", 7, default); // the source reports a SELECT grant for "analysts"
        var after = (await db.ResourceGrants.CountAsync(), await db.Roles.CountAsync(), await db.ResourceGrantPermissions.CountAsync(), await db.ResourceGrantPrincipals.CountAsync());
        after.Should().Be(before);
    }

    [Fact]
    public async Task A_source_of_another_company_or_an_unsupported_platform_is_not_synced()
    {
        var (db, svc, _, _) = Setup();
        (await svc.SyncAsync(2, 5, "manual", 7, default)).Should().BeNull();
        db.Connections.Add(new ConnectionDB { Id = 6, CompanyId = 1, Name = "pg", PlatformName = "postgresql", Type = "postgresql", Status = "active", Note = "", Auth = new(), Resource = new ResourceDetailPost() });
        await db.SaveChangesAsync();
        (await svc.SyncAsync(1, 6, "manual", 7, default)).Should().BeNull();
    }
}
