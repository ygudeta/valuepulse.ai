using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;

namespace ValuePulse.Backend.API.Services.Catalog;

public sealed record TargetColumn(string Key, string Name, string? Description);
public sealed record TargetTable(string Key, string Schema, string Name, string? Description, List<TargetColumn> Columns, string? SourceNote = null, string? Database = null);

/// <summary>The catalog pages the sync fills in: reads what is there and writes a description only when it is empty or the sync's own.</summary>
public interface ICatalogTargets
{
    Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct);
    Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct);
    Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct);
    /// <summary>The one-line "From source" note PulseIQ reads (description and tags); null clears it.</summary>
    Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct);
}

/// <summary>Builds the reader for a connection: live by platform. (The development fixture seam replaces it in local test slots.)</summary>
public interface ISourceCatalogReaderFactory
{
    /// <summary>The reader and the read-only guard that records every statement sent; null when the platform has no catalog reader.</summary>
    (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB connection);
}

public sealed class LiveSourceCatalogReaderFactory : ISourceCatalogReaderFactory
{
    public static bool Supports(string? platform) => (platform ?? "").ToLowerInvariant() is "databricks" or "snowflake" or "bigquery";

    /// <summary>
    /// The shared read-only SQL guard (the one verified answers use) for this platform, as the source guard's second check:
    /// every catalog statement must pass both.
    /// </summary>
    public static Func<string, string?> SharedGuard(string platform) => sql => ValuePulse.Backend.API.Hubs.ReadOnlySqlGuard.Check(sql, platform);

    public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c)
    {
        switch ((c.PlatformName ?? "").ToLowerInvariant())
        {
            case "databricks":
            {
                var x = new DatabricksSqlMetadataExtractor(c.Resource.Host, c.Auth.Credentials.Password, c.Resource.Cluster);
                var guard = new ReadOnlySql(new DatabricksSourceSql(x), SharedGuard("databricks"));
                return (new DatabricksCatalogReader(guard, c.Resource.Catalog ?? ""), guard);
            }
            case "snowflake":
            {
                var guard = new ReadOnlySql(new SnowflakeSourceSql(SnowflakeRepository.ConnectionStringOf(c)), SharedGuard("snowflake"));
                return (new SnowflakeCatalogReader(guard, c.Resource.Database ?? ""), guard);
            }
            case "bigquery":
                return (new BigQueryCatalogReader(new BigQueryCatalogApi(c.Resource.Project, BigQueryRepository.BuildServiceAccountJson(c.Auth.Credentials, c.Resource), c.Resource.Dataset, c.Resource.Region)), null);
            default:
                return null;
        }
    }
}

/// <summary>
/// Local test slots only (Development, and only when VP_SOURCE_CATALOG_FIXTURE names a JSON file): the reader returns the
/// recorded items of that file instead of calling a warehouse that has no credentials on the machine. Never active elsewhere.
/// </summary>
public sealed class DevFixtureSourceCatalogReaderFactory : ISourceCatalogReaderFactory
{
    private readonly ISourceCatalogReaderFactory _live;
    private readonly string? _path;
    public DevFixtureSourceCatalogReaderFactory(ISourceCatalogReaderFactory live, string? path) { _live = live; _path = path; }

    private sealed class Fixture : ISourceCatalogReader
    {
        private readonly string _file; private readonly string _platform;
        public Fixture(string file, string platform) { _file = file; _platform = platform; }
        public string Platform => _platform;
        public Task<SourceReadResult> ReadAsync(CancellationToken ct)
        {
            var res = new SourceReadResult();
            using var doc = JsonDocument.Parse(File.ReadAllText(_file));
            foreach (var i in doc.RootElement.GetProperty("items").EnumerateArray())
                res.Items.Add(new SourceItem(i.GetProperty("schema").GetString()!, i.GetProperty("table").GetString()!,
                    i.TryGetProperty("column", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null,
                    Enum.Parse<SourceKind>(i.GetProperty("kind").GetString()!, true), i.GetProperty("name").GetString()!,
                    i.TryGetProperty("value", out var v) ? v.GetString() : null));
            if (doc.RootElement.TryGetProperty("skips", out var skips))
                foreach (var s in skips.EnumerateArray())
                    res.Skips.Add(new SourceSkip(s.GetProperty("area").GetString()!, s.GetProperty("reason").GetString()!, s.GetProperty("fix").GetString()!));
            return Task.FromResult(res);
        }
    }

    public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) =>
        !string.IsNullOrWhiteSpace(_path) && File.Exists(_path) ? (new Fixture(_path, c.PlatformName ?? ""), null) : _live.Create(c);
}

/// <summary>Live targets: the catalog graph.</summary>
public sealed class ArangoCatalogTargets : ICatalogTargets
{
    private readonly ArangoGraphService _graph;
    public ArangoCatalogTargets(ArangoGraphService graph) { _graph = graph; }

    public async Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct)
    {
        var result = new List<TargetTable>();
        foreach (var db in await _graph.GetMetadataByConnectionIdNew(connectionId.ToString()))
            foreach (var s in db.Schemas ?? new())
                foreach (var t in s.TableDTOs ?? new())
                    result.Add(new TargetTable(t.Table.Key, s.Schema?.Name ?? t.Table.SchemaName ?? "", t.Table.Name, t.Table.Summary,
                        (t.Columns ?? new()).Select(c => new TargetColumn(c.Key, c.Name, c.Description)).ToList(), t.Table.SourceNote, db.Database?.Name));
        return result;
    }

    public async Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct)
    {
        var t = await _graph.GetVertexByIdAsync<TableVertex>("Table/" + tableKey);
        if (t == null) return;
        t.SourceNote = note;
        await _graph.UpdateVertexAsync("Table", tableKey, t);
    }

    public async Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct)
    {
        var t = await _graph.GetVertexByIdAsync<TableVertex>("Table/" + tableKey);
        if (t == null) return;
        t.Summary = text;
        t.LastUpdatedAt = DateTime.UtcNow;
        await _graph.UpdateVertexAsync("Table", tableKey, t);
    }

    public async Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct)
    {
        var c = await _graph.GetVertexByIdAsync<ColumnVertex>("Column/" + columnKey);
        if (c == null) return;
        c.Description = text;
        await _graph.UpdateVertexAsync("Column", columnKey, c);
    }
}

public sealed record SourceSyncSummary(long RunId, string Status, int Added, int Updated, int Unchanged, int KeptEdit, int Skipped, List<SourceSkip> Skips);

/// <summary>
/// Brings what a warehouse catalog knows (descriptions, tags or labels, owners, grants) into ValuePulse. It only reads the
/// source. Source values live in their own table; a description is written to the catalog page only when that page has no
/// text or only text the sync itself wrote, so a person's edit always stays (and the source text is shown beside it).
/// Grants and owners are information: nothing here touches ValuePulse permissions, roles or sharing.
/// </summary>
public sealed class SourceCatalogSyncService
{
    private readonly AppDbContext _db;
    private readonly ICatalogTargets _targets;
    private readonly ISourceCatalogReaderFactory _readers;
    private readonly AccessEventLog? _audit;
    private readonly ILogger<SourceCatalogSyncService> _logger;

    public SourceCatalogSyncService(AppDbContext db, ICatalogTargets targets, ISourceCatalogReaderFactory readers, ILogger<SourceCatalogSyncService> logger, AccessEventLog? audit = null)
    { _db = db; _targets = targets; _readers = readers; _logger = logger; _audit = audit; }

    public static string Hash(string? v) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v ?? ""))).ToLowerInvariant();
    private static string KindName(SourceKind k) => k.ToString().ToLowerInvariant();

    public async Task<SourceSyncSummary?> SyncAsync(long companyId, long connectionId, string trigger, long? byId, CancellationToken ct)
    {
        var conn = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == companyId, ct);
        if (conn == null || !LiveSourceCatalogReaderFactory.Supports(conn.PlatformName)) return null;

        var run = new SourceSyncRunDb { CompanyId = companyId, ConnectionId = connectionId, Platform = conn.PlatformName ?? "", Trigger = trigger, ById = byId };
        var skips = new List<SourceSkip>();
        int added = 0, updated = 0, unchanged = 0, kept = 0;
        try
        {
            var made = _readers.Create(conn);
            if (made == null) return null;
            var read = await made.Value.Reader.ReadAsync(ct);
            skips.AddRange(read.Skips);

            var tables = await _targets.LoadAsync(connectionId, ct);
            // the same schema.table can exist in several catalogs/databases, or differ only by case: the first one wins, the rest are reported
            var byTable = new Dictionary<(string, string), TargetTable>();
            var ambiguous = 0;
            foreach (var t in tables)
                if (!byTable.TryAdd((t.Schema.ToLowerInvariant(), t.Name.ToLowerInvariant()), t)) ambiguous++;
            if (ambiguous > 0) skips.Add(new SourceSkip("Objects with the same name", $"{ambiguous} table(s) share a schema and name with another table on this connection, so their details were not brought in", "Sync a source that holds one catalog or database per connection, or rename the duplicate."));
            var existing = await _db.SourceDetails.Where(d => d.ConnectionId == connectionId).ToListAsync(ct);
            var now = DateTime.UtcNow;
            var notInCatalog = 0;

            foreach (var item in read.Items.Distinct())
            {
                if (!byTable.TryGetValue((item.Schema.ToLowerInvariant(), item.Table.ToLowerInvariant()), out var table)) { notInCatalog++; continue; }
                TargetColumn? col = null;
                if (item.Column != null)
                {
                    col = table.Columns.FirstOrDefault(c => string.Equals(c.Name, item.Column, StringComparison.OrdinalIgnoreCase));
                    if (col == null) { notInCatalog++; continue; }
                }
                var kind = KindName(item.Kind);
                var colKey = col?.Key ?? "";
                var value = item.Value ?? "";
                // a description has one value per object; every other kind is one row per distinct value
                var hash = item.Kind == SourceKind.Description ? Hash("") : Hash(value);
                var row = existing.FirstOrDefault(d => d.TableKey == table.Key && d.ColumnKey == colKey && d.Kind == kind && d.Name == item.Name && d.ValueHash == hash);
                var state = "same";
                if (row == null)
                {
                    row = new SourceDetailDb
                    {
                        CompanyId = companyId, ConnectionId = connectionId, Platform = conn.PlatformName ?? "", TableKey = table.Key, ColumnKey = colKey,
                        SchemaName = table.Schema, TableName = table.Name, ColumnName = col?.Name ?? "", Kind = kind, Name = item.Name,
                        Value = value, ValueHash = hash, FirstSeenAt = now, SyncedAt = now,
                    };
                    _db.SourceDetails.Add(row);
                    existing.Add(row);
                    state = "new";
                }
                else
                {
                    if (row.Value != value || row.RemovedAt != null) state = "changed";
                    row.Value = value; row.RemovedAt = null; row.SyncedAt = now;
                }

                var keptEdit = false;
                if (item.Kind == SourceKind.Description)
                {
                    var current = col != null ? col.Description : table.Description;
                    var outcome = Decide(current, row.AppliedText, value);
                    if (outcome == DescriptionOutcome.Write)
                    {
                        if (col != null) await _targets.SetColumnDescriptionAsync(col.Key, value, ct); else await _targets.SetTableDescriptionAsync(table.Key, value, ct);
                        row.AppliedText = value;
                    }
                    else if (outcome == DescriptionOutcome.Same) row.AppliedText = value;
                    else keptEdit = true;
                }
                if (keptEdit) kept++;
                else if (state == "new") added++;
                else if (state == "changed") updated++;
                else unchanged++;
            }

            // what the source no longer holds is hidden, not deleted (a re-add brings it back); a part that was skipped is not "gone"
            foreach (var d in existing.Where(d => d.RemovedAt == null && d.SyncedAt < now && !SkippedKind(skips, d.Kind)).ToList())
            {
                updated++;
                // tags, owners and grants carry no state: they are simply gone; a description row stays hidden (it remembers
                // what the sync wrote, so a person's text is still told apart if the source adds it back) and is purged later
                if (d.Kind == "description") d.RemovedAt = now; else { _db.SourceDetails.Remove(d); existing.Remove(d); }
            }
            foreach (var old in existing.Where(d => d.RemovedAt != null && d.RemovedAt < now.AddDays(-30)).ToList())
            {
                _db.SourceDetails.Remove(old); existing.Remove(old);
            }
            // the note PulseIQ reads: description and tags, marked as from the source (owners and grants are not put in it)
            foreach (var t in tables)
            {
                var note = SourceNoteOf(existing.Where(d => d.TableKey == t.Key && d.ColumnKey == "" && d.RemovedAt == null).ToList());
                if (!string.Equals(note, t.SourceNote, StringComparison.Ordinal)) await _targets.SetTableSourceNoteAsync(t.Key, note, ct);
            }
            if (notInCatalog > 0) skips.Add(new SourceSkip("Objects not in the catalog", $"{notInCatalog} detail(s) belong to objects ValuePulse has not catalogued", "Run the source's metadata refresh, then sync again."));

            run.Status = skips.Count == 0 ? "ok" : "partial";
        }
        catch (SourceWriteRefusedException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Catalog details sync failed for connection {ConnectionId}", connectionId);
            run.Status = "failed";
            skips.Add(new SourceSkip("Sync", "The source could not be read", "Check the connection with Test connection, then sync again."));
        }

        run.Added = added; run.Updated = updated; run.Unchanged = unchanged; run.KeptEdit = kept; run.Skipped = skips.Count;
        run.SkipsJson = JsonSerializer.Serialize(skips);
        run.FinishedAt = DateTime.UtcNow;
        _db.SourceSyncRuns.Add(run);
        var setting = await _db.SourceSyncSettings.FirstOrDefaultAsync(s => s.ConnectionId == connectionId, ct);
        if (setting != null) setting.LastRunAt = run.FinishedAt;
        await _db.SaveChangesAsync(ct);

        if (_audit != null)
        {
            // counts only: no owner, grantee or description text goes into the audit trail
            try
            {
                await _audit.WriteAsync(companyId, "connection", connectionId.ToString(), byId ?? 0, "catalog.source-sync", run.Status != "failed", "catalog",
                    detail: $"{trigger} sync of {run.Platform}: {added} added, {updated} updated, {unchanged} unchanged, {kept} kept your edit, {skips.Count} skipped", collapse: false, ct: ct);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not write the audit entry for connection {ConnectionId}", connectionId); }
        }
        return new SourceSyncSummary(run.Id, run.Status, added, updated, unchanged, kept, skips.Count, skips);
    }

    /// <summary>The recurring job Hangfire runs for a source with a schedule; the run's summary is stored like a manual one.</summary>
    public Task RunScheduledAsync(long companyId, long connectionId, CancellationToken ct) => SyncAsync(companyId, connectionId, "schedule", null, ct);

    public static string JobId(long connectionId) => $"connection-{connectionId}-catalog-details";

    /// <summary>
    /// When connections are deleted: stop their scheduled catalog-details job and mark everything the sync stored for them
    /// (details with owner and grantee names, accept history, schedule setting, run history) for removal, only in the given
    /// company. The rows are removed by the caller's next SaveChanges, together with the connections themselves.
    /// </summary>
    public static async Task ForgetConnectionsAsync(AppDbContext db, Hangfire.IRecurringJobManager jobs, long companyId, IReadOnlyCollection<long> connectionIds, CancellationToken ct = default)
    {
        if (connectionIds.Count == 0) return;
        foreach (var id in connectionIds) jobs.RemoveIfExists(JobId(id));
        var details = await db.SourceDetails.Where(d => d.CompanyId == companyId && connectionIds.Contains(d.ConnectionId)).ToListAsync(ct);
        var detailIds = details.Select(d => d.Id).ToList();
        if (detailIds.Count > 0)
            db.SourceDetailAccepts.RemoveRange(await db.SourceDetailAccepts.Where(a => a.CompanyId == companyId && detailIds.Contains(a.DetailId)).ToListAsync(ct));
        db.SourceDetails.RemoveRange(details);
        db.SourceSyncSettings.RemoveRange(await db.SourceSyncSettings.Where(s => s.CompanyId == companyId && connectionIds.Contains(s.ConnectionId)).ToListAsync(ct));
        db.SourceSyncRuns.RemoveRange(await db.SourceSyncRuns.Where(r => r.CompanyId == companyId && connectionIds.Contains(r.ConnectionId)).ToListAsync(ct));
    }

    /// <summary>Cron for a frequency; null for none.</summary>
    public static string? Cron(string? frequency) => frequency switch { "daily" => "0 3 * * *", "weekly" => "0 3 * * 1", _ => null };

    // A skipped part (a whole section, or one BigQuery dataset or table: "Descriptions and labels: table ds.t") keeps what
    // was synced before for that kind rather than hiding it as gone.
    private static bool SkippedKind(List<SourceSkip> skips, string kind) => skips.Any(s => kind switch
    {
        "description" or "owner" => s.Area.StartsWith("Descriptions") || s.Area == "Column descriptions",
        "tag" => s.Area is "Tags" or "Column tags" or "Dataplex aspects" || s.Area.StartsWith("Descriptions"),
        // BigQuery grants are per table, so a table that could not be read has no grants this run either
        "grant" => s.Area.StartsWith("Source access") || s.Area.StartsWith("Descriptions and labels"),
        _ => false,
    }) || skips.Any(s => s.Area is "Sync" or "Datasets");

    /// <summary>"From source (Databricks, synced 2026-12-19): description: …; tags: pii=no, finance" or null when there is nothing.</summary>
    public static string? SourceNoteOf(List<SourceDetailDb> tableLevel)
    {
        var parts = new List<string>();
        if (tableLevel.FirstOrDefault(d => d.Kind == "description") is { } desc) parts.Add($"description: {desc.Value}");
        var tags = tableLevel.Where(d => d.Kind == "tag").OrderBy(d => d.Name).ThenBy(d => d.Value).Select(d => d.Value == "" ? d.Name : $"{d.Name}={d.Value}").ToList();
        if (tags.Count > 0) parts.Add("tags: " + string.Join(", ", tags));
        if (parts.Count == 0) return null;
        var first = tableLevel.Where(d => d.Kind is "description" or "tag").OrderByDescending(d => d.SyncedAt).First();
        return $"From source ({first.Platform}, synced {first.SyncedAt:yyyy-MM-dd}): " + string.Join("; ", parts);
    }

    public enum DescriptionOutcome { Write, Same, Kept, Nothing }

    /// <summary>
    /// What to do with a source description given the text on the catalog page: write it when the page is empty or holds only
    /// what the sync wrote earlier; nothing to do when it already matches; keep the page's text when anyone else wrote it.
    /// </summary>
    public static DescriptionOutcome Decide(string? current, string? appliedText, string source)
    {
        if (string.IsNullOrWhiteSpace(current)) return DescriptionOutcome.Write;
        if (string.Equals(current, source, StringComparison.Ordinal)) return DescriptionOutcome.Same;
        if (appliedText != null && string.Equals(current, appliedText, StringComparison.Ordinal)) return DescriptionOutcome.Write;
        return DescriptionOutcome.Kept;
    }
}
