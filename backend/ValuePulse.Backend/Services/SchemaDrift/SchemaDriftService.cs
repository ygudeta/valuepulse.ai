using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.SchemaDrift;

public sealed class GraphColumnRow
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public string? Nullable { get; set; }
    public long? Seen { get; set; }
}

public sealed class GraphTableRow
{
    public string Key { get; set; } = "";
    public string? Name { get; set; }
    public string? SchemaName { get; set; }
    public string? FullName { get; set; }
    public string? Kind { get; set; }
    public long? Seen { get; set; }
    public bool Removed { get; set; }
    public List<GraphColumnRow> Columns { get; set; } = new();
}

/// <summary>
/// Compares each metadata refresh with the previous snapshot. It reads what the refresh just wrote to the graph (a table or
/// column not touched by this run is gone from the source), stores snapshots and labelled changes next to the graph, and never
/// changes the graph itself, so descriptions people wrote stay where they are. A failed, empty or suspiciously partial
/// refresh keeps the last good snapshot and reports nothing as removed.
/// </summary>
public sealed class SchemaDriftService
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly CollabChatService _chat;
    private readonly ILogger<SchemaDriftService> _log;

    public SchemaDriftService(AppDbContext db, ArangoGraphService graph, CollabChatService chat, ILogger<SchemaDriftService> log)
    { _db = db; _graph = graph; _chat = chat; _log = log; }

    public static long Ms(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    /// <summary>Every table of a connection with its columns, as the graph holds them.</summary>
    public async Task<List<GraphTableRow>> GraphTablesAsync(long connectionId, CancellationToken ct = default)
    {
        const string aql = @"
FOR d IN Database
  FILTER TO_STRING(d.connectionId) == @c OR TO_STRING(d.ConnectionId) == @c
  FOR t IN 2..2 OUTBOUND d._id HasSchema, HasTable
    FILTER IS_SAME_COLLECTION('Table', t)
    RETURN DISTINCT {
      Key: t._key, Name: t.name, SchemaName: t.schemaName, FullName: t.fullName, Kind: t.type,
      Seen: t.lastSeenAt == null ? null : DATE_TIMESTAMP(t.lastSeenAt), Removed: t.removedAt != null,
      Columns: (FOR c IN 1..1 OUTBOUND t._id HasColumn
                 RETURN { Name: c.name, Type: NOT_NULL(c.dataType, c.DataType), Nullable: NOT_NULL(c.isNullable, c.IsNullable),
                          Seen: c.lastSeenAt == null ? null : DATE_TIMESTAMP(c.lastSeenAt) })
    }";
        return await _graph.QueryAsync<GraphTableRow>(aql, new Dictionary<string, object> { ["c"] = connectionId.ToString() });
    }

    private static List<SchemaColumn> ColumnsOf(string json) => SchemaDiff.ReadList<SchemaColumn>(json);

    /// <summary>
    /// Called by the metadata job after every run (scheduled or manual). Never throws: a problem here must not fail the refresh.
    /// </summary>
    public async Task CaptureAsync(ConnectionDB connection, DateTime runStartedUtc, bool runFailed, string? error, CancellationToken ct = default)
    {
        // the raw error is logged here; only a plain message is stored and shown
        if (runFailed && !string.IsNullOrWhiteSpace(error)) _log.LogWarning("Metadata refresh failed for connection {Connection}: {Error}", connection.Id, error);
        try { await CaptureCoreAsync(connection, runStartedUtc, runFailed, error, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Schema drift check failed for connection {Connection}", connection.Id);
            try { DiscardPendingDriftEntities(); await RecordRefreshAsync(connection, "failed", "The change check could not run.", 0, 0, ct); } catch { /* nothing more to do */ }
        }
    }

    /// <summary>
    /// Drops only this feature's unsaved rows from the shared scoped context. The context is also held by the
    /// running job (JobExecution, the connection), so it must never be cleared as a whole.
    /// </summary>
    private void DiscardPendingDriftEntities()
    {
        foreach (var e in _db.ChangeTracker.Entries().ToList())
            if (e.Entity is SchemaSnapshotDb or SchemaChangeDb or SchemaRefreshDb
                && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                e.State = EntityState.Detached;
    }

    private async Task RecordRefreshAsync(ConnectionDB c, string status, string? error, int tables, int changes, CancellationToken ct)
    {
        _db.SchemaRefreshes.Add(new SchemaRefreshDb { CompanyId = c.CompanyId, ConnectionId = c.Id, Status = status, Error = error is { Length: > 400 } ? error[..400] : error, Tables = tables, Changes = changes });
        await _db.SaveChangesAsync(ct);
    }

    private async Task CaptureCoreAsync(ConnectionDB c, DateTime runStart, bool runFailed, string? error, CancellationToken ct)
    {
        // the newest snapshot of every table of this connection
        var all = await _db.SchemaSnapshots.AsNoTracking().Where(s => s.CompanyId == c.CompanyId && s.ConnectionId == c.Id).ToListAsync(ct);
        var latest = all.GroupBy(s => s.TableKey).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Id).First());
        var knownBefore = latest.Values.Count(s => !s.Dropped);

        List<GraphTableRow> tables = new();
        if (!runFailed)
        {
            try { tables = await GraphTablesAsync(c.Id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Schema drift: the metadata graph could not be read for connection {Connection}", c.Id);
                runFailed = true; error = null;
            }
        }
        var since = Ms(runStart);
        var seen = tables.Where(t => !t.Removed && t.Seen >= since).ToList();
        var verdict = SchemaDiff.Judge(knownBefore, seen.Count, runFailed, error);
        if (verdict.Status != "ok")
        {
            await RecordRefreshAsync(c, verdict.Status, verdict.Reason, seen.Count, 0, ct);
            return;
        }

        var made = new List<SchemaChangeDb>();
        var now = DateTime.UtcNow;
        var graphByKey = tables.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());
        var seenKeys = seen.Select(t => t.Key).ToHashSet();
        // a table or column the run did not touch is only reported gone when the source confirms it (where the source can be asked)
        var unseen = latest.Where(x => !x.Value.Dropped && !seenKeys.Contains(x.Key)).Select(x => x.Key).ToList();
        HashSet<string>? presentAtSource = null;
        var sourceColumns = new Dictionary<string, HashSet<string>>();
        try
        {
            var toCheck = unseen.Where(k => graphByKey.TryGetValue(k, out var g) && !g.Removed).Select(k => graphByKey[k]).Concat(seen).ToList();
            var found = await SourceStateAsync(c, toCheck, ct);
            if (found != null) { presentAtSource = found.Value.Tables; sourceColumns = found.Value.Columns; }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Schema drift: source check failed for connection {Connection}", c.Id); 
            // the source could not be reached: that is not evidence of a drop, so every table the graph still has counts as present
            presentAtSource = unseen.ToHashSet(); sourceColumns = new(); }
        // snapshots and their changes are stored together or not at all
        // the app's retrying execution strategy only allows a transaction inside the strategy: a retry starts the write over
        var attempt = 0;
        await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
        if (attempt++ > 0) { _db.ChangeTracker.Clear(); made.Clear(); }
        await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
        foreach (var t in seen)
        {
            sourceColumns.TryGetValue(t.Key, out var stillAtSource);
            var cols = ColumnsToCompare(t.Columns, since, stillAtSource);
            if (cols.Count == 0) continue; // columns not written this run: nothing reliable to compare
            latest.TryGetValue(t.Key, out var prev);
            var snapshotJson = SchemaDiff.Serialize(cols.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList());
            if (prev == null || prev.Dropped)
            {
                _db.SchemaSnapshots.Add(new SchemaSnapshotDb { CompanyId = c.CompanyId, ConnectionId = c.Id, TableKey = t.Key, TableName = t.Name ?? t.Key, TakenAt = now, ColumnsJson = snapshotJson });
                continue;
            }
            var changes = SchemaDiff.Diff(ColumnsOf(prev.ColumnsJson), cols);
            if (changes.Count == 0) continue;
            var snap = new SchemaSnapshotDb { CompanyId = c.CompanyId, ConnectionId = c.Id, TableKey = t.Key, TableName = t.Name ?? t.Key, TakenAt = now, ColumnsJson = snapshotJson };
            _db.SchemaSnapshots.Add(snap);
            await _db.SaveChangesAsync(ct);
            var change = NewChange(c, t.Key, snap.TableName, prev.Id, snap.Id, changes, now);
            _db.SchemaChanges.Add(change);
            made.Add(change);
        }
        var gone = DroppedKeys(unseen, graphByKey, presentAtSource);
        foreach (var (key, prev) in latest.Where(x => gone.Contains(x.Key)))
        {
            var snap = new SchemaSnapshotDb { CompanyId = c.CompanyId, ConnectionId = c.Id, TableKey = key, TableName = prev.TableName, TakenAt = now, ColumnsJson = "[]", Dropped = true };
            _db.SchemaSnapshots.Add(snap);
            await _db.SaveChangesAsync(ct);
            var change = NewChange(c, key, prev.TableName, prev.Id, snap.Id, new List<SchemaChange> { new("dropped", "", null, null, true) }, now);
            _db.SchemaChanges.Add(change);
            made.Add(change);
        }
        _db.SchemaRefreshes.Add(new SchemaRefreshDb { CompanyId = c.CompanyId, ConnectionId = c.Id, Status = "ok", Tables = seen.Count, Changes = made.Count });
        await _db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        });

        foreach (var ch in made.Where(m => m.Breaking > 0)) await NotifyAsync(c, ch, ct);
    }

    /// <summary>
    /// The columns to compare: those this run wrote, plus any the run did not touch but the source still has (a table that failed
    /// half way must not look like it lost columns). <paramref name="stillAtSource"/> is null when the source cannot be asked.
    /// </summary>
    public static List<SchemaColumn> ColumnsToCompare(IEnumerable<GraphColumnRow> columns, long since, ISet<string>? stillAtSource) =>
        columns.Where(x => !string.IsNullOrWhiteSpace(x.Name) && (x.Seen >= since || (stillAtSource != null && stillAtSource.Contains(x.Name!.ToLowerInvariant()))))
            .Select(x => new SchemaColumn(x.Name!, x.Type ?? "", x.Nullable)).ToList();

    /// <summary>
    /// Which tables the run did not see are really gone: removed from the graph, or (when the source can be asked,
    /// <paramref name="presentAtSource"/> not null) absent from the source. A table that is still at the source but was not
    /// refreshed (its extraction failed) is never reported as dropped. When the source cannot be asked (sources other than
    /// Postgres) not being touched by the run is no evidence: only a table the graph itself removed or no longer has counts,
    /// and the last snapshot of every other table is kept. Only called after a refresh judged ok.
    /// </summary>
    public static HashSet<string> DroppedKeys(IEnumerable<string> unseen, IReadOnlyDictionary<string, GraphTableRow> graph, ISet<string>? presentAtSource)
    {
        var gone = new HashSet<string>();
        foreach (var key in unseen)
        {
            if (!graph.TryGetValue(key, out var row) || row.Removed) gone.Add(key);
            else if (presentAtSource != null && !presentAtSource.Contains(key)) gone.Add(key);
        }
        return gone;
    }

    /// <summary>Tables (by graph key) and columns that exist at the source right now. Postgres only; null when the source cannot be asked.</summary>
    private async Task<(HashSet<string> Tables, Dictionary<string, HashSet<string>> Columns)?> SourceStateAsync(ConnectionDB c, List<GraphTableRow> rows, CancellationToken ct)
    {
        if (!string.Equals(c.PlatformName, "postgresql", StringComparison.OrdinalIgnoreCase)) return null;
        await using var pg = await OpenPostgresAsync(c, ct);
        var tables = new HashSet<string>();
        var columns = new Dictionary<string, HashSet<string>>();
        foreach (var t in rows.GroupBy(r => r.Key).Select(g => g.First()))
        {
            if (string.IsNullOrEmpty(t.Name)) continue;
            await using var cmd = new NpgsqlCommand("SELECT lower(column_name) FROM information_schema.columns WHERE table_schema = @s AND table_name = @t", pg);
            cmd.Parameters.AddWithValue("s", t.SchemaName ?? "public");
            cmd.Parameters.AddWithValue("t", t.Name);
            var names = new HashSet<string>();
            await using (var r = await cmd.ExecuteReaderAsync(ct)) while (await r.ReadAsync(ct)) names.Add(r.GetString(0));
            if (names.Count == 0) continue; // not at the source (or not readable): not confirmed present
            tables.Add(t.Key);
            columns[t.Key] = names;
        }
        return (tables, columns);
    }

    private static async Task<NpgsqlConnection> OpenPostgresAsync(ConnectionDB c, CancellationToken ct)
    {
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = c.Resource.Host, Port = (int)c.Resource.Port, Database = c.Resource.Database,
            Username = c.Auth.Credentials.Username, Password = c.Auth.Credentials.Password, SslMode = SslMode.Prefer,
        };
        var pg = new NpgsqlConnection(b.ConnectionString);
        await pg.OpenAsync(ct);
        return pg;
    }

    private static SchemaChangeDb NewChange(ConnectionDB c, string key, string name, long fromId, long toId, List<SchemaChange> changes, DateTime at) => new()
    {
        CompanyId = c.CompanyId, ConnectionId = c.Id, TableKey = key, TableName = name, DetectedAt = at, FromSnapshotId = fromId, ToSnapshotId = toId,
        ChangesJson = SchemaDiff.Serialize(changes), Breaking = changes.Count(x => x.Breaking), Safe = changes.Count(x => !x.Breaking),
    };

    /// <summary>The table's owner (its connection's owner) gets a CollabIQ message with the counts and a link; no names of affected items are sent.</summary>
    private async Task NotifyAsync(ConnectionDB c, SchemaChangeDb ch, CancellationToken ct)
    {
        try
        {
            if (c.OwnerId is not long owner) return;
            var dm = JsonSerializer.SerializeToElement(await _chat.DirectAsync(c.CompanyId, owner, new() { owner }, ct));
            var title = $"Schema change on {ch.TableName}";
            var body = $"{title}: {ch.Breaking} breaking, {ch.Safe} safe. Open the Changes tab to see what is affected and mark it reviewed.";
            await _chat.PostSystemAsync(c.CompanyId, dm.GetProperty("id").GetGuid(), body, new List<CollabLink> { new("schema_change", ch.TableKey, title) }, ct);
            ch.NotifiedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Could not notify the owner about schema change {Change}", ch.Id);
        }
    }

    // ------------------------------------------------------------------ views (Postgres)

    /// <summary>Views that read the given columns of a table (all columns when none are given), up to two levels deep. Postgres only.</summary>
    public async Task<List<(string Schema, string Name, string Column)>> ViewsOnAsync(ConnectionDB c, string schema, string table, IReadOnlyCollection<string> columns, CancellationToken ct)
    {
        var found = new List<(string, string, string)>();
        if (!string.Equals(c.PlatformName, "postgresql", StringComparison.OrdinalIgnoreCase)) return found;
        await using var pg = await OpenPostgresAsync(c, ct);
        var queue = new List<(string S, string T, IReadOnlyCollection<string> Cols)> { (schema, table, columns) };
        var visited = new HashSet<string> { schema + "." + table };
        for (var depth = 0; depth < 2 && queue.Count > 0; depth++)
        {
            var next = new List<(string, string, IReadOnlyCollection<string>)>();
            foreach (var (s, t, cols) in queue)
            {
                await using var cmd = new NpgsqlCommand(@"SELECT DISTINCT view_schema, view_name, column_name FROM information_schema.view_column_usage
                    WHERE table_schema = @s AND table_name = @t AND (cardinality(@cols) = 0 OR lower(column_name) = ANY(@cols))", pg);
                cmd.Parameters.AddWithValue("s", s);
                cmd.Parameters.AddWithValue("t", t);
                cmd.Parameters.AddWithValue("cols", cols.Select(x => x.ToLowerInvariant()).ToArray());
                await using var r = await cmd.ExecuteReaderAsync(ct);
                var views = new List<(string, string, string)>();
                while (await r.ReadAsync(ct)) views.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
                foreach (var v in views)
                {
                    found.Add(v);
                    if (visited.Add(v.Item1 + "." + v.Item2)) next.Add((v.Item1, v.Item2, Array.Empty<string>()));
                }
            }
            queue = next;
        }
        return found;
    }
}
