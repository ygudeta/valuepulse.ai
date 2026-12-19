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
/// Review round 3: one refused dataset or table does not stop the rest. It becomes a named skip in the run summary (the
/// missing privilege and the fix, never the raw error text) and every other dataset and table still syncs.
/// </summary>
public class SourceCatalogItemIsolationTests
{
    private const string Secret = "ya29.SECRET-TOKEN";

    /// <summary>Three datasets: ds2 refuses its table list, and table ds1.t_b refuses its read; the rest answer.</summary>
    private sealed class RefusingBq : IBigQueryCatalogApi
    {
        public CancellationTokenSource? CancelOnFirstTable { get; init; }
        public List<string> TablesRead { get; } = new();

        public Task<List<string>> ListDatasetsAsync(CancellationToken ct) => Task.FromResult(new List<string> { "ds1", "ds2", "ds3" });

        public Task<List<string>> ListTablesAsync(string dataset, CancellationToken ct) => dataset == "ds2"
            ? throw new InvalidOperationException($"403 Access Denied: Dataset p:ds2: Permission bigquery.tables.list denied (bearer {Secret})")
            : Task.FromResult(new List<string> { "t_a", "t_b" });

        public Task<BigQueryTableInfo> GetTableAsync(string dataset, string table, CancellationToken ct)
        {
            if (CancelOnFirstTable != null) { CancelOnFirstTable.Cancel(); ct.ThrowIfCancellationRequested(); }
            if (dataset == "ds1" && table == "t_b")
                throw new InvalidOperationException($"Access Denied: Table p:ds1.t_b: Permission bigquery.tables.get denied (bearer {Secret})");
            TablesRead.Add($"{dataset}.{table}");
            return Task.FromResult(new BigQueryTableInfo(dataset, table, $"About {dataset}.{table}",
                new Dictionary<string, string> { ["team"] = "ops" }, new Dictionary<string, string>()));
        }

        public Task<List<BigQueryGrant>> GetDatasetAccessAsync(string dataset, CancellationToken ct) =>
            Task.FromResult(new List<BigQueryGrant> { new(dataset, "group@example.test", "READER") });

        public Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct) => Task.FromResult(new List<BigQueryAspect>());
    }

    [Fact]
    public async Task BigQuery_a_refused_dataset_and_a_refused_table_are_named_skips_and_the_rest_is_read()
    {
        var api = new RefusingBq();
        var r = await new BigQueryCatalogReader(api).ReadAsync(CancellationToken.None);

        api.TablesRead.Should().BeEquivalentTo("ds1.t_a", "ds3.t_a", "ds3.t_b");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Schema == "ds1" && i.Table == "t_a");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Schema == "ds3" && i.Table == "t_b");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Grant && i.Schema == "ds3" && i.Table == "t_a");
        r.Items.Should().NotContain(i => i.Schema == "ds2");
        r.Items.Should().NotContain(i => i.Schema == "ds1" && i.Table == "t_b");

        r.Skips.Should().HaveCount(2);
        r.Skips.Should().Contain(s => s.Area == "Descriptions and labels: dataset ds2" && s.Reason.Contains("bigquery.tables.list") && s.Fix.Contains("metadataViewer"));
        r.Skips.Should().Contain(s => s.Area == "Descriptions and labels: table ds1.t_b" && s.Reason.Contains("bigquery.tables.get"));
        r.Skips.Should().OnlyContain(s => !s.Reason.Contains(Secret) && !s.Fix.Contains(Secret) && !s.Area.Contains(Secret) && !s.Reason.Contains("Access Denied"));
    }

    [Fact]
    public async Task BigQuery_a_refused_dataset_access_list_skips_only_that_dataset()
    {
        var api = new AccessRefusedBq();
        var r = await new BigQueryCatalogReader(api).ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Grant && i.Schema == "ds1");
        r.Items.Should().NotContain(i => i.Kind == SourceKind.Grant && i.Schema == "ds2");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Schema == "ds2");
        r.Skips.Should().ContainSingle(s => s.Area == "Source access: dataset ds2" && s.Reason.Contains("bigquery.datasets.get"));
    }

    private sealed class AccessRefusedBq : IBigQueryCatalogApi
    {
        public Task<List<string>> ListDatasetsAsync(CancellationToken ct) => Task.FromResult(new List<string> { "ds1", "ds2" });
        public Task<List<string>> ListTablesAsync(string dataset, CancellationToken ct) => Task.FromResult(new List<string> { "t" });
        public Task<BigQueryTableInfo> GetTableAsync(string dataset, string table, CancellationToken ct) =>
            Task.FromResult(new BigQueryTableInfo(dataset, table, "d", new Dictionary<string, string>(), new Dictionary<string, string>()));
        public Task<List<BigQueryGrant>> GetDatasetAccessAsync(string dataset, CancellationToken ct) => dataset == "ds2"
            ? throw new InvalidOperationException("403 forbidden")
            : Task.FromResult(new List<BigQueryGrant> { new(dataset, "group@example.test", "READER") });
        public Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct) => Task.FromResult(new List<BigQueryAspect>());
    }

    [Fact]
    public async Task BigQuery_cancelling_the_run_still_stops_it()
    {
        using var cts = new CancellationTokenSource();
        var act = () => new BigQueryCatalogReader(new RefusingBq { CancelOnFirstTable = cts }).ReadAsync(cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class Targets : ICatalogTargets
    {
        public Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct) => Task.FromResult(new List<TargetTable>
        {
            new("k1a", "ds1", "t_a", null, new(), null),
            new("k1b", "ds1", "t_b", null, new(), null),
            new("k2a", "ds2", "t_a", null, new(), null),
            new("k3a", "ds3", "t_a", null, new(), null),
            new("k3b", "ds3", "t_b", null, new(), null),
        });
        public Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct) => Task.CompletedTask;
        public Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct) => Task.CompletedTask;
        public Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Readers : ISourceCatalogReaderFactory
    {
        public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) => (new BigQueryCatalogReader(new RefusingBq()), null);
    }

    [Fact]
    public async Task Sync_run_summary_lists_the_refused_dataset_and_table_by_name_and_syncs_the_others()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Connections.Add(new ConnectionDB { Id = 9, CompanyId = 1, Name = "bq", PlatformName = "bigquery", Type = "bigquery", Status = "active", Note = "", Auth = new(), Resource = new ResourceDetailPost { Project = "p" } });
        db.SaveChanges();
        var svc = new SourceCatalogSyncService(db, new Targets(), new Readers(), NullLogger<SourceCatalogSyncService>.Instance);

        var s = (await svc.SyncAsync(1, 9, "manual", 1, CancellationToken.None))!;

        s.Status.Should().Be("partial");
        s.Skips.Should().Contain(x => x.Area == "Descriptions and labels: dataset ds2");
        s.Skips.Should().Contain(x => x.Area == "Descriptions and labels: table ds1.t_b");
        s.Skips.Should().OnlyContain(x => !x.Reason.Contains(Secret));
        // ds1.t_a, ds3.t_a, ds3.t_b: description + label + grant each
        s.Added.Should().Be(9);
        (await db.SourceDetails.Select(d => d.TableKey).Distinct().ToListAsync()).Should().BeEquivalentTo("k1a", "k3a", "k3b");
        var run = await db.SourceSyncRuns.SingleAsync();
        run.SkipsJson.Should().Contain("ds2").And.Contain("ds1.t_b").And.NotContain(Secret);
    }

    // ----- the SQL readers: one refused view does not lose the others read in the same area

    private sealed class FakeSql : ISourceSql
    {
        private readonly Func<string, List<Dictionary<string, string?>>> _answer;
        public FakeSql(Func<string, List<Dictionary<string, string?>>> answer) => _answer = answer;
        public Task<List<Dictionary<string, string?>>> QueryAsync(string sql, CancellationToken ct) => Task.FromResult(_answer(sql));
    }

    private static Dictionary<string, string?> Row(params (string, string?)[] cells) => cells.ToDictionary(c => c.Item1, c => c.Item2);

    [Fact]
    public async Task Databricks_refused_column_tags_keep_table_tags_and_refused_columns_keep_table_descriptions()
    {
        var guard = new ReadOnlySql(new FakeSql(sql =>
        {
            if (sql.Contains("column_tags") || sql.Contains(".information_schema.columns")) throw new InvalidOperationException("PERMISSION_DENIED");
            if (sql.Contains("table_tags")) return new() { Row(("schema_name", "s"), ("table_name", "t"), ("tag_name", "pii"), ("tag_value", "no")) };
            if (sql.Contains(".information_schema.tables")) return new() { Row(("table_schema", "s"), ("table_name", "t"), ("comment", "Hello"), ("table_owner", "o")) };
            return new();
        }));
        var r = await new DatabricksCatalogReader(guard, "main").ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Tag && i.Name == "pii");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Value == "Hello");
        r.Skips.Select(s => s.Area).Should().BeEquivalentTo("Column tags", "Column descriptions");
    }

    [Fact]
    public async Task Snowflake_refused_columns_keep_table_descriptions()
    {
        var guard = new ReadOnlySql(new FakeSql(sql =>
        {
            if (sql.Contains("INFORMATION_SCHEMA.COLUMNS")) throw new InvalidOperationException("Insufficient privileges");
            if (sql.Contains("INFORMATION_SCHEMA.TABLES")) return new() { Row(("table_schema", "PUBLIC"), ("table_name", "T"), ("comment", "Hello"), ("table_owner", "SYSADMIN")) };
            return new();
        }));
        var r = await new SnowflakeCatalogReader(guard, "DEMO").ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Kind == SourceKind.Description && i.Value == "Hello");
        r.Items.Should().Contain(i => i.Kind == SourceKind.Owner && i.Value == "SYSADMIN");
        r.Skips.Should().ContainSingle(s => s.Area == "Column descriptions" && s.Reason.Contains("Missing privilege"));
    }
}
