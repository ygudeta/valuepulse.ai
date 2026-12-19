using System.Reflection;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Review fixes for the catalog details sync: source details and run summaries follow the asset's read rule, the catalog
/// tag filter never lists a table the caller can't read, the source guard refuses anything but one plain read (and the
/// catalog queries pass the shared read-only guard too), and accepting a source description saves the history first.
/// </summary>
public class SourceCatalogAccessTests
{
    private static readonly ClaimsPrincipal Someone = new(new ClaimsIdentity());

    private sealed class Guard : ITableAccessGuard
    {
        private readonly HashSet<string> _allowed;
        private readonly HashSet<string> _hidden;
        public Guard(IEnumerable<string> allowed, IEnumerable<string>? hidden = null) { _allowed = allowed.ToHashSet(); _hidden = (hidden ?? Array.Empty<string>()).ToHashSet(); }
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(_allowed.Contains(tableKey) ? null : "You don't have technical access to this table.");
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>(_hidden));
    }

    private static AppDbContext Db()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("source-access-" + Guid.NewGuid()).Options);
        SourceDetailDb D(long id, string table, string kind, string name, string value, string column = "") => new()
        {
            Id = id, CompanyId = 1, ConnectionId = 5, Platform = "databricks", TableKey = table, SchemaName = "sales", TableName = table,
            ColumnKey = column, ColumnName = column, Kind = kind, Name = name, Value = value, ValueHash = SourceCatalogSyncService.Hash(value), SyncedAt = DateTime.UtcNow,
        };
        db.SourceDetails.AddRange(
            D(1, "open_t", "tag", "pii", "no"),
            D(2, "secret_t", "tag", "pii", "no"),
            D(3, "secret_t", "description", "description", "Salaries by person"),
            D(4, "open_t", "description", "description", "Orders placed online"),
            D(5, "open_t", "description", "description", "Order total", column: "c1"));
        db.SaveChanges();
        return db;
    }

    // ----- 1. source details and run summaries follow the asset

    [Fact]
    public void Source_details_of_an_asset_need_the_same_read_right_as_the_asset_page()
    {
        var attr = typeof(SourceCatalogController).GetMethod(nameof(SourceCatalogController.ForTable))!.GetCustomAttribute<TableAccessAttribute>();
        attr.Should().NotBeNull();
        typeof(TableAccessAttribute).GetField("_permission", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(attr).Should().Be("repositoryDetailsRead");
    }

    [Fact]
    public async Task Readable_keeps_only_tables_the_caller_may_read_and_drops_hidden_ones()
    {
        var ok = await SourceCatalogAccess.ReadableAsync(new Guard(new[] { "a", "b" }, hidden: new[] { "b" }), Someone, new[] { "a", "b", "c" }, default);
        ok.Should().BeEquivalentTo(new[] { "a" });
    }

    private static List<Dictionary<string, string>> Skips(params (string Area, string Reason)[] s) =>
        s.Select(x => new Dictionary<string, string> { ["area"] = x.Area, ["reason"] = x.Reason, ["fix"] = "grant it" }).ToList();

    [Fact]
    public async Task A_run_summary_never_names_a_table_the_caller_cannot_read()
    {
        var skips = Skips(
            ("Descriptions and labels: table ds.secret_t", "Missing privilege: bigquery.tables.get"),
            ("Descriptions and labels: table ds.other_secret", "Missing privilege: bigquery.tables.get"),
            ("Descriptions and labels: table ds.open_t", "Missing privilege: bigquery.tables.get"),
            ("Descriptions and labels: table ds.not_in_catalog", "Missing privilege: bigquery.tables.get"),
            ("Source access: dataset ds", "Missing privilege: bigquery.datasets.get"));
        var keys = new Dictionary<string, string> { ["secret_t"] = "k-secret", ["other_secret"] = "k-other", ["open_t"] = "k-open" };
        var guard = new Guard(new[] { "k-open" });

        var visible = await SourceCatalogAccess.VisibleSkipsAsync(skips,
            () => Task.FromResult<Func<string, string, string?>>((_, t) => keys.GetValueOrDefault(t)),
            k => SourceCatalogAccess.ReadableAsync(guard, Someone, k, default));

        var text = string.Join("\n", visible.Select(v => v["area"] + " " + v["reason"]));
        text.Should().NotContain("secret").And.NotContain("not_in_catalog");
        visible.Should().Contain(v => v["area"] == "Descriptions and labels: table ds.open_t");
        visible.Should().Contain(v => v["area"] == "Source access: dataset ds");
        visible.Should().ContainSingle(v => v["area"] == "Descriptions and labels: 3 table(s) you can't see" && v["reason"] == "Missing privilege: bigquery.tables.get");
    }

    [Fact]
    public async Task A_run_summary_without_table_names_is_shown_as_is_and_the_catalog_is_not_loaded()
    {
        var skips = Skips(("Tags", "Missing privilege: x"));
        var loaded = false;
        var visible = await SourceCatalogAccess.VisibleSkipsAsync(skips,
            () => { loaded = true; return Task.FromResult<Func<string, string, string?>>((_, _) => null); },
            _ => Task.FromResult(new HashSet<string>()));
        visible.Should().BeEquivalentTo(skips);
        loaded.Should().BeFalse();
    }

    // ----- 2. the catalog tag filter

    [Fact]
    public async Task Tag_filter_for_a_denied_user_returns_nothing()
    {
        var keys = await SourceCatalogAccess.TagFilterKeysAsync(Db(), new Guard(Array.Empty<string>()), Someone, 1, "pii:no", null, default);
        keys.Should().BeEmpty();
    }

    [Fact]
    public async Task Tag_filter_keeps_only_readable_tables_and_respects_the_ids_the_list_was_narrowed_to()
    {
        var db = Db();
        (await SourceCatalogAccess.TagFilterKeysAsync(db, new Guard(new[] { "open_t" }), Someone, 1, "pii", null, default))
            .Should().BeEquivalentTo(new[] { "open_t" });
        // a restricted table stays out even when the caller narrowed the list to it
        (await SourceCatalogAccess.TagFilterKeysAsync(db, new Guard(new[] { "open_t" }), Someone, 1, "pii", new[] { "secret_t" }, default))
            .Should().BeEmpty();
        // hidden tables (of hidden products) never show, even when the table check would allow them
        (await SourceCatalogAccess.TagFilterKeysAsync(db, new Guard(new[] { "open_t", "secret_t" }, hidden: new[] { "secret_t" }), Someone, 1, "pii", null, default))
            .Should().BeEquivalentTo(new[] { "open_t" });
        // another company's tags are not read
        (await SourceCatalogAccess.TagFilterKeysAsync(db, new Guard(new[] { "open_t", "secret_t" }), Someone, 2, "pii", null, default)).Should().BeEmpty();
    }

    // ----- 3. the source guard

    private sealed class FakeSql : ISourceSql
    {
        public Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct) => Task.FromResult(new List<Dictionary<string, string?>>());
    }

    [Theory]
    [InlineData("WITH x AS (DELETE FROM t RETURNING *) SELECT * FROM x")]
    [InlineData("WITH x AS (INSERT INTO t VALUES (1) RETURNING id) SELECT * FROM x")]
    [InlineData("WITH x AS (UPDATE t SET a = 1 RETURNING a) SELECT * FROM x")]
    [InlineData("WITH x AS (SELECT 1 AS a) MERGE INTO t USING x ON t.a = x.a WHEN MATCHED THEN DELETE")]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1;")]
    [InlineData("SELECT pg_sleep(10)")]
    [InlineData("SELECT * FROM t WHERE x = system$wait(5)")]
    [InlineData("SELECT ai_query('m', 'p')")]
    [InlineData("SELECT \"fn\"(1)")]
    [InlineData("SELECT nextval ('s')")]
    [InlineData("SELECT a FROM t -- ' ; DROP TABLE t")]
    [InlineData("SELECT a FROM t /* ; DROP TABLE t */")]
    [InlineData("SELECT 'a\\' ; DROP TABLE t; --'")]
    [InlineData("SELECT 'never closed")]
    [InlineData("SELECT \"never closed")]
    [InlineData("SELECT $$x$$")]
    [InlineData("SHOW TABLES")]
    [InlineData("DESCRIBE t")]
    [InlineData("")]
    public async Task The_source_guard_refuses_writable_ctes_several_statements_side_effect_functions_and_hiding(string sql)
    {
        var guard = new ReadOnlySql(new FakeSql());
        var act = () => guard.QueryAsync(sql, CancellationToken.None);
        await act.Should().ThrowAsync<SourceWriteRefusedException>();
        guard.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task The_shared_read_only_guard_is_a_second_check_that_can_refuse()
    {
        var guard = new ReadOnlySql(new FakeSql(), _ => "refused by the shared guard");
        var act = () => guard.QueryAsync("SELECT a FROM t", CancellationToken.None);
        (await act.Should().ThrowAsync<SourceWriteRefusedException>()).WithMessage("refused by the shared guard");
        guard.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("main")]
    [InlineData("cat`; DROP TABLE x --")]
    public async Task Every_Databricks_catalog_query_passes_both_guards(string catalog)
    {
        var guard = new ReadOnlySql(new FakeSql(), LiveSourceCatalogReaderFactory.SharedGuard("databricks"));
        var r = await new DatabricksCatalogReader(guard, catalog).ReadAsync(CancellationToken.None);
        r.Skips.Should().BeEmpty();
        guard.Sent.Should().HaveCount(5);
    }

    [Theory]
    [InlineData("ANALYTICS")]
    [InlineData("D'\\; DROP TABLE x --")]
    [InlineData("D\"; DROP TABLE x --")]
    public async Task Every_Snowflake_catalog_query_passes_both_guards(string database)
    {
        var guard = new ReadOnlySql(new FakeSql(), LiveSourceCatalogReaderFactory.SharedGuard("snowflake"));
        var r = await new SnowflakeCatalogReader(guard, database).ReadAsync(CancellationToken.None);
        r.Skips.Should().BeEmpty();
        guard.Sent.Should().HaveCount(4);
    }

    // ----- 4. accepting a source description

    private sealed class Store : ISourceDescriptionStore
    {
        private readonly AppDbContext _db;
        public Dictionary<string, string?> Text { get; } = new() { [""] = "Our own wording", ["c1"] = "Column text" };
        public bool FailNextSet { get; set; }
        public int HistoryRowsWhenSet { get; private set; } = -1;
        public Store(AppDbContext db) => _db = db;
        public Task<(bool Found, string? Text)> GetAsync(string tableKey, string columnKey, CancellationToken ct) =>
            Task.FromResult(Text.TryGetValue(columnKey, out var t) ? (true, t) : (false, (string?)null));
        public async Task SetAsync(string tableKey, string columnKey, string text, CancellationToken ct)
        {
            if (HistoryRowsWhenSet < 0) HistoryRowsWhenSet = await _db.SourceDetailAccepts.CountAsync(ct);
            if (FailNextSet) { FailNextSet = false; throw new InvalidOperationException("graph down"); }
            Text[columnKey] = text;
        }
    }

    [Fact]
    public async Task Accept_saves_the_history_before_changing_the_page()
    {
        var db = Db();
        var store = new Store(db);
        var r = await SourceDescriptionAccept.AcceptAsync(db, store, 1, 7, "open_t", 4, default);

        r.Outcome.Should().Be(SourceDescriptionAccept.Outcome.Accepted);
        store.HistoryRowsWhenSet.Should().Be(1); // the history row was already saved when the page changed
        store.Text[""].Should().Be("Orders placed online");
        var h = await db.SourceDetailAccepts.SingleAsync();
        h.PreviousText.Should().Be("Our own wording");
        h.AcceptedText.Should().Be("Orders placed online");
        h.ById.Should().Be(7);
        (await db.SourceDetails.SingleAsync(d => d.Id == 4)).AppliedText.Should().Be("Orders placed online");
    }

    [Fact]
    public async Task Accept_puts_everything_back_when_the_page_cannot_be_changed()
    {
        var db = Db();
        var store = new Store(db) { FailNextSet = true };
        var r = await SourceDescriptionAccept.AcceptAsync(db, store, 1, 7, "open_t", 5, default);

        r.Outcome.Should().Be(SourceDescriptionAccept.Outcome.Failed);
        store.Text["c1"].Should().Be("Column text");
        (await db.SourceDetailAccepts.CountAsync()).Should().Be(0);
        (await db.SourceDetails.SingleAsync(d => d.Id == 5)).AppliedText.Should().BeNull();
    }

    [Fact]
    public async Task Accept_of_another_tables_or_companys_detail_or_a_missing_page_changes_nothing()
    {
        var db = Db();
        var store = new Store(db);
        (await SourceDescriptionAccept.AcceptAsync(db, store, 1, 7, "open_t", 3, default)).Outcome.Should().Be(SourceDescriptionAccept.Outcome.DetailNotFound);
        (await SourceDescriptionAccept.AcceptAsync(db, store, 2, 7, "open_t", 4, default)).Outcome.Should().Be(SourceDescriptionAccept.Outcome.DetailNotFound);
        store.Text.Remove("");
        (await SourceDescriptionAccept.AcceptAsync(db, store, 1, 7, "open_t", 4, default)).Outcome.Should().Be(SourceDescriptionAccept.Outcome.TargetNotFound);
        (await db.SourceDetailAccepts.CountAsync()).Should().Be(0);
    }
}
