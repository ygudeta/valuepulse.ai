using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A15: what a sync brings in (the table's description and tags) reaches PulseIQ's context marked "From source": the sync
/// writes the note on the catalog table, and the semantic model of a data product, the chat context and the glossary tool
/// all carry it. Owners and grants never go into it.
/// </summary>
public class SourceCatalogPulseIqContextTests
{
    private sealed class Targets : ICatalogTargets
    {
        public readonly Dictionary<string, string?> Notes = new();
        public Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct) =>
            Task.FromResult(new List<TargetTable> { new("t1", "ACME_SALES", "REVENUE_BY_SEGMENT", null, new(), null) });
        public Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct) { Notes[tableKey] = note; return Task.CompletedTask; }
        public Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct) => Task.CompletedTask;
        public Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Readers : ISourceCatalogReaderFactory
    {
        private sealed class R : ISourceCatalogReader
        {
            public string Platform => "Snowflake";
            public Task<SourceReadResult> ReadAsync(CancellationToken ct)
            {
                var r = new SourceReadResult();
                r.Items.Add(new SourceItem("ACME_SALES", "REVENUE_BY_SEGMENT", null, SourceKind.Description, "description", "factory-test: orders placed on the web shop, one row per order."));
                r.Items.Add(new SourceItem("ACME_SALES", "REVENUE_BY_SEGMENT", null, SourceKind.Tag, "factory-test-tier", "gold"));
                r.Items.Add(new SourceItem("ACME_SALES", "REVENUE_BY_SEGMENT", null, SourceKind.Tag, "factory-test-pii", "no"));
                r.Items.Add(new SourceItem("ACME_SALES", "REVENUE_BY_SEGMENT", null, SourceKind.Owner, "owner", "factory-test data team"));
                r.Items.Add(new SourceItem("ACME_SALES", "REVENUE_BY_SEGMENT", null, SourceKind.Grant, "factory-test-analysts", "SELECT"));
                return Task.FromResult(r);
            }
        }
        public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) => (new R(), null);
    }

    /// <summary>Runs a sync and returns the catalog table as PulseIQ loads it for a data product, with the note the sync wrote.</summary>
    private static async Task<TableEmbeddingDto> SyncedTable()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("pulseiq-source-" + Guid.NewGuid()).Options);
        db.Connections.Add(new ConnectionDB { Id = 42, CompanyId = 1, Name = "snow", PlatformName = "snowflake", Type = "snowflake", Status = "active", Note = "", Auth = new(), Resource = new ResourceDetailPost() });
        await db.SaveChangesAsync();
        var targets = new Targets();
        var s = await new SourceCatalogSyncService(db, targets, new Readers(), NullLogger<SourceCatalogSyncService>.Instance).SyncAsync(1, 42, "manual", 1, CancellationToken.None);
        s!.Status.Should().Be("ok");
        return new TableEmbeddingDto
        {
            TableVertex = new TableVertex
            {
                Key = "t1", Id = "Table/t1", Name = "REVENUE_BY_SEGMENT", FullName = "VALUEPULSE_DEV.ACME_SALES.REVENUE_BY_SEGMENT", SchemaName = "ACME_SALES",
                DataBaseName = "VALUEPULSE_DEV", SourceNote = targets.Notes["t1"],
            },
        };
    }

    private static void IsTheSourceNote(string text)
    {
        text.Should().Contain("From source (snowflake, synced ");
        text.Should().Contain("description: factory-test: orders placed on the web shop, one row per order.");
        text.Should().Contain("tags: factory-test-pii=no, factory-test-tier=gold");
        text.Should().NotContain("factory-test data team", "owners are not put in PulseIQ's context");
        text.Should().NotContain("factory-test-analysts", "grants are not put in PulseIQ's context");
    }

    [Fact]
    public async Task The_sync_writes_a_From_source_note_with_description_and_tags_only()
    {
        IsTheSourceNote((await SyncedTable()).TableVertex.SourceNote!);
    }

    [Fact]
    public async Task A_data_products_semantic_model_carries_the_note_marked_From_source()
    {
        var table = await SyncedTable();
        var view = new SemanticViewWithProfilesDto
        {
            View = new SemanticViewVertex { TableId = "Table/t1", Measures = new(), Dimensions = new() { new Dimension { Name = "SEGMENT", Expression = "SEGMENT" } } },
            Profiles = new(),
        };
        var yaml = global::SemanticModelMapper.ToSemanticModelYaml(new() { view }, null, "snowflake", new() { table });
        var line = yaml.Split('\n').Single(l => l.TrimStart().StartsWith("source_details:"));
        IsTheSourceNote(line);
        line.Should().Contain("say \"From source\" when you quote it");

        // a table with no synced details gets no line
        var plain = new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t1", Id = "Table/t1", Name = "REVENUE_BY_SEGMENT", FullName = "x" } };
        global::SemanticModelMapper.ToSemanticModelYaml(new() { view }, null, "snowflake", new() { plain }).Should().NotContain("source_details");
    }

    [Fact]
    public async Task The_chat_context_and_the_table_summaries_carry_the_note()
    {
        var table = await SyncedTable();
        var block = global::SemanticModelMapper.SourceDetailsBlock(new() { table });
        block.Should().Contain("say they are \"From source\"");
        IsTheSourceNote(block);
        global::SemanticModelMapper.SourceDetailsBlock(new()).Should().BeEmpty();
        IsTheSourceNote(global::SemanticModelMapper.ToSemanticModel(new() { table }));
        IsTheSourceNote(global::SemanticModelMapper.ToSemanticModelRich(new() { table }));
    }

    [Fact]
    public async Task The_glossary_tool_answers_with_the_note()
    {
        var table = await SyncedTable();
        var context = new OrchestrationContext { ScopedMetadata = new() { table } };
        var entry = (GlossaryEntry)await new SemanticGlossaryTool().ExecuteAsync(new Dictionary<string, object> { ["term"] = "REVENUE_BY_SEGMENT" }, context);
        IsTheSourceNote(entry.TechnicalDetails);
    }

    [Fact]
    public void A_very_long_source_note_is_capped_in_the_prompt()
    {
        var table = new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t1", Id = "Table/t1", Name = "T", SourceNote = "From source (snowflake, synced 2026-12-19): description: " + new string('x', 5000) } };
        global::SemanticModelMapper.SourceDetailsBlock(new() { table }).Length.Should().BeLessThan(700);
    }
}
