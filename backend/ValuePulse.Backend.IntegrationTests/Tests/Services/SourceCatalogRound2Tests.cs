using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Review round 2: duplicate table names do not fail the sync; a Dataplex lookup refused for some tables is a named skip.</summary>
public class SourceCatalogRound2Tests
{
    private sealed class Targets : ICatalogTargets
    {
        public Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct) => Task.FromResult(new List<TargetTable>
        {
            new("t1", "sales", "orders", null, new(), null),
            new("t2", "SALES", "Orders", null, new(), null), // same name in another catalog, differing only by case
        });
        public Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct) => Task.CompletedTask;
        public Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct) => Task.CompletedTask;
        public Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Readers : ISourceCatalogReaderFactory
    {
        private sealed class R : ISourceCatalogReader
        {
            public string Platform => "Databricks";
            public Task<SourceReadResult> ReadAsync(CancellationToken ct)
            {
                var r = new SourceReadResult();
                r.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Tag, "pii", "no"));
                return Task.FromResult(r);
            }
        }
        public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) => (new R(), null);
    }

    [Fact]
    public async Task Sync_with_the_same_table_name_twice_does_not_fail_and_says_so()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Connections.Add(new ConnectionDB { Id = 5, CompanyId = 1, Name = "dbx", PlatformName = "databricks", Type = "databricks", Status = "active", Note = "", Auth = new(), Resource = new ResourceDetailPost { Catalog = "main" } });
        db.SaveChanges();
        var svc = new SourceCatalogSyncService(db, new Targets(), new Readers(), NullLogger<SourceCatalogSyncService>.Instance);
        var s = await svc.SyncAsync(1, 5, "manual", 1, CancellationToken.None);
        s.Should().NotBeNull();
        s!.Status.Should().Be("partial");
        s.Added.Should().Be(1);
        s.Skips.Should().Contain(x => x.Area == "Objects with the same name");
    }

    private sealed class PartialBq : IBigQueryCatalogApi
    {
        public Task<List<string>> ListDatasetsAsync(CancellationToken ct) => Task.FromResult(new List<string> { "ds" });
        public Task<List<string>> ListTablesAsync(string dataset, CancellationToken ct) => Task.FromResult(new List<string> { "a", "b" });
        public Task<BigQueryTableInfo> GetTableAsync(string dataset, string table, CancellationToken ct) =>
            Task.FromResult(new BigQueryTableInfo(dataset, table, null, new Dictionary<string, string>(), new Dictionary<string, string>()));
        public Task<List<BigQueryGrant>> GetDatasetAccessAsync(string dataset, CancellationToken ct) => Task.FromResult(new List<BigQueryGrant>());
        public Task<List<BigQueryAspect>> ListAspectsAsync(IReadOnlyList<BigQueryTableInfo> tables, CancellationToken ct) =>
            throw new DataplexPartialException(new() { new("ds", "a", null, "governance", "{}") }, denied: 1, failed: 1);
    }

    [Fact]
    public async Task BigQuery_dataplex_refused_for_some_tables_keeps_what_was_read_and_names_the_skips()
    {
        var r = await new BigQueryCatalogReader(new PartialBq()).ReadAsync(CancellationToken.None);
        r.Items.Should().Contain(i => i.Name == "aspect:governance");
        r.Skips.Should().Contain(s => s.Area == "Dataplex aspects" && s.Reason.Contains("Permission denied") && s.Fix.Contains("catalogViewer"));
        r.Skips.Should().Contain(s => s.Area == "Dataplex aspects" && s.Reason.Contains("did not answer"));
    }
}
