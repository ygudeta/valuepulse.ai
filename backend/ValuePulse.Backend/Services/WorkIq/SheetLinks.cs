using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// A range of a WorkIQ spreadsheet that holds the rows of a warehouse query (a saved Explorer query or a catalog table) and
/// can be refreshed. The link, its runs and the last stored rows live in three Arango document collections (no database
/// migration). A manual refresh checks the refresher's access to the source; a scheduled one checks the schedule owner's.
/// </summary>
public sealed class SheetLinkDoc
{
    [JsonPropertyName("_key")] public string Key { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("fileId")] public string FileId { get; set; } = "";
    [JsonPropertyName("sheet")] public string Sheet { get; set; } = "";
    /// <summary>the catalog table the query runs on</summary>
    [JsonPropertyName("tableId")] public string TableId { get; set; } = "";
    /// <summary>query | table</summary>
    [JsonPropertyName("sourceKind")] public string SourceKind { get; set; } = "query";
    [JsonPropertyName("sourceName")] public string SourceName { get; set; } = "";
    [JsonPropertyName("sql")] public string Sql { get; set; } = "";
    [JsonPropertyName("ownerId")] public long OwnerId { get; set; }
    [JsonPropertyName("ownerName")] public string? OwnerName { get; set; }
    [JsonPropertyName("rowCap")] public int RowCap { get; set; }
    [JsonPropertyName("rows")] public int Rows { get; set; }
    /// <summary>rows the source has (null: more than the cap, the exact number could not be counted)</summary>
    [JsonPropertyName("totalRows")] public long? TotalRows { get; set; }
    [JsonPropertyName("capped")] public bool Capped { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    /// <summary>the version of the stored rows the sheet shows (a scheduled run is ahead of it until someone opens the sheet)</summary>
    [JsonPropertyName("appliedVersion")] public int AppliedVersion { get; set; }
    [JsonPropertyName("lastRefreshAt")] public DateTime? LastRefreshAt { get; set; }
    [JsonPropertyName("lastRefreshById")] public long? LastRefreshById { get; set; }
    [JsonPropertyName("lastRefreshBy")] public string? LastRefreshBy { get; set; }
    /// <summary>person | agent | schedule</summary>
    [JsonPropertyName("lastOrigin")] public string? LastOrigin { get; set; }
    /// <summary>off | hourly | daily</summary>
    [JsonPropertyName("schedule")] public string Schedule { get; set; } = "off";
    [JsonPropertyName("nextRunAt")] public DateTime? NextRunAt { get; set; }
    [JsonPropertyName("stoppedAt")] public DateTime? StoppedAt { get; set; }
    [JsonPropertyName("stopReason")] public string? StopReason { get; set; }
    [JsonPropertyName("stopFix")] public string? StopFix { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }
}

public sealed class SheetLinkRunDoc
{
    [JsonPropertyName("_key")] public string Key { get; set; } = "";
    [JsonPropertyName("linkKey")] public string LinkKey { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("byId")] public long ById { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    /// <summary>whose permissions the query ran with</summary>
    [JsonPropertyName("runAsId")] public long RunAsId { get; set; }
    [JsonPropertyName("runAs")] public string? RunAs { get; set; }
    /// <summary>link | person | agent | schedule</summary>
    [JsonPropertyName("origin")] public string Origin { get; set; } = "person";
    [JsonPropertyName("rows")] public int Rows { get; set; }
    [JsonPropertyName("totalRows")] public long? TotalRows { get; set; }
    /// <summary>ok | refused | failed | stopped</summary>
    [JsonPropertyName("result")] public string Result { get; set; } = "ok";
    [JsonPropertyName("message")] public string? Message { get; set; }
}

public sealed class SheetLinkDataDoc
{
    [JsonPropertyName("_key")] public string Key { get; set; } = "";
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("columns")] public List<string> Columns { get; set; } = new();
    [JsonPropertyName("rows")] public List<List<object?>> Rows { get; set; } = new();
}

public sealed class SheetLinkCreate
{
    public string Sheet { get; set; } = "";
    public string TableId { get; set; } = "";
    public string? SourceKind { get; set; }
    public string SourceName { get; set; } = "";
    public string Sql { get; set; } = "";
    public int? RowCap { get; set; }
}

public sealed class SheetLinkException : Exception
{
    public int Status { get; }
    public SheetLinkException(int status, string message) : base(message) { Status = status; }
}

public sealed class SheetLinkService
{
    public const string LinkCollection = "SheetLink", RunCollection = "SheetLinkRun", DataCollection = "SheetLinkData";
    public const int DefaultMaxRows = 100_000;
    private static bool _ready;

    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly RepositoryService _repo;
    private readonly ITableAccessGuard _tables;
    private readonly IQueryAccessGuard _queries;
    private readonly WorkIqService _files;
    private readonly AssetLinksService _assetLinks;
    private readonly IConfiguration _cfg;
    private readonly IServiceScopeFactory _scopes;

    public SheetLinkService(ArangoGraphService arango, AppDbContext db, RepositoryService repo, ITableAccessGuard tables, IQueryAccessGuard queries,
        WorkIqService files, AssetLinksService assetLinks, IConfiguration cfg, IServiceScopeFactory scopes)
    { _arango = arango; _db = db; _repo = repo; _tables = tables; _queries = queries; _files = files; _assetLinks = assetLinks; _cfg = cfg; _scopes = scopes; }

    /// <summary>The most rows a linked range may hold (the settings key SheetLinks:MaxRows lowers or raises it).</summary>
    public int MaxRows => Math.Clamp(_cfg.GetValue<int?>("SheetLinks:MaxRows") ?? DefaultMaxRows, 1, 1_000_000);

    private async Task EnsureAsync()
    {
        if (_ready) return;
        await _arango.EnsureDocumentCollectionAsync(LinkCollection);
        await _arango.EnsureDocumentCollectionAsync(RunCollection);
        await _arango.EnsureDocumentCollectionAsync(DataCollection);
        _ready = true;
    }

    private async Task<SheetLinkDoc?> GetAsync(string key)
    {
        await EnsureAsync();
        return (await _arango.QueryAsync<SheetLinkDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
            new Dictionary<string, object> { { "@c", LinkCollection }, { "k", key } })).FirstOrDefault();
    }

    private Task SaveAsync(SheetLinkDoc l) => _arango.UpsertVertexAsync(LinkCollection, l.Key, l);

    public async Task<List<SheetLinkDoc>> ListAsync(long companyId, Guid fileId)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<SheetLinkDoc>("FOR d IN @@c FILTER d.companyId == @co AND d.fileId == @f SORT d.createdAt RETURN d",
            new Dictionary<string, object> { { "@c", LinkCollection }, { "co", companyId }, { "f", fileId.ToString() } });
    }

    private async Task<SheetLinkDoc> RequireAsync(long companyId, Guid fileId, string key)
    {
        var l = await GetAsync(key);
        if (l == null || l.CompanyId != companyId || l.FileId != fileId.ToString()) throw new SheetLinkException(404, "This linked range no longer exists.");
        return l;
    }

    // ---- who may do what ----

    private async Task<int> RankAsync(long companyId, long userId, Guid fileId, CancellationToken ct) =>
        WorkIqService.Rank((await _files.GetAsync(companyId, userId, fileId, ct)).Role);

    private async Task<string?> DenyAsync(string tableId, string sql, ClaimsPrincipal who, CancellationToken ct) =>
        await _tables.DenyReasonAsync(tableId, "repositoryQuery", who, ct) ?? await _queries.DenyReasonAsync(tableId, sql, null, who, ct);

    private async Task<(string Name, string Origin)> WhoAsync(long companyId, long userId, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.CompanyId == companyId, ct);
        return (u?.Name ?? u?.Email ?? "Someone", u != null && AgentRules.IsAgent(u) ? "agent" : "person");
    }

    // ---- reading the source ----

    private static string Plain(string sql) => Regex.Replace(sql.Trim(), @";\s*$", "");

    /// <summary>Runs the statement as a stream (the same read-only path as Explorer) and collects up to cap+1 rows to know whether the cap cut something.</summary>
    private async Task<(List<string> Columns, List<List<object?>> Rows, bool Capped, long? Total)> ReadAsync(string tableId, string sql, int cap, CancellationToken ct)
    {
        var ctx = new DefaultHttpContext();
        await using var body = new MemoryStream();
        ctx.Response.Body = body;
        await _repo.StreamQueryAsync(tableId, Plain(sql), cap + 1, ctx.Response, ct);
        body.Position = 0;
        var cols = new List<string>();
        var rows = new List<List<object?>>();
        using (var reader = new ArrowStreamReader(body))
        {
            RecordBatch? batch;
            while ((batch = await reader.ReadNextRecordBatchAsync(ct)) != null)
            {
                using (batch)
                {
                    if (cols.Count == 0) cols = batch.Schema.FieldsList.Select(f => f.Name).ToList();
                    for (var i = 0; i < batch.Length; i++)
                        rows.Add(Enumerable.Range(0, batch.ColumnCount).Select(c => Cell(batch.Column(c), i)).ToList());
                }
            }
            if (cols.Count == 0) cols = reader.Schema?.FieldsList.Select(f => f.Name).ToList() ?? new();
        }
        var capped = rows.Count > cap;
        if (capped) rows = rows.Take(cap).ToList();
        long? total = rows.Count;
        if (capped)
        {
            // never silent: the real size is counted so the banner can say "N of M"
            total = null;
            try
            {
                var c = await _repo.ExecuteQueryAsync(tableId, new QueryRequestModel { Input = $"SELECT COUNT(*) AS n FROM ({Plain(sql)}) AS vp_sheet_link", Limit = 1 });
                var cell = c.Output?.Rows?.FirstOrDefault()?.FirstOrDefault();
                if (cell != null && long.TryParse(Convert.ToString(cell, System.Globalization.CultureInfo.InvariantCulture), out var n)) total = n;
            }
            catch { /* the banner then says "more than N" */ }
        }
        return (cols, rows, capped, total);
    }

    private static object? Cell(IArrowArray a, int i)
    {
        if (a.IsNull(i)) return null;
        return a switch
        {
            BooleanArray b => b.GetValue(i),
            Int32Array x => x.GetValue(i),
            Int64Array x => x.GetValue(i),
            DoubleArray x => x.GetValue(i),
            FloatArray x => x.GetValue(i),
            Date32Array x => x.GetDateTime(i)?.ToString("yyyy-MM-dd"),
            TimestampArray x => x.GetTimestamp(i)?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"),
            StringArray x => x.GetString(i),
            _ => a.GetType().GetMethod("GetValue", new[] { typeof(int) })?.Invoke(a, new object[] { i })?.ToString(),
        };
    }

    // ---- link, refresh, schedule ----

    /// <summary>What the person is told before linking: who the file is shared with and will see the stored values.</summary>
    public async Task<object> ShareNoticeAsync(long companyId, long userId, Guid fileId, CancellationToken ct)
    {
        var list = await _files.AccessListAsync(companyId, userId, fileId, ct);
        var others = list.Where(e => e.Role != "owner").ToList();
        return new
        {
            people = others.Count(e => e.TeamKey == null),
            teams = others.Count(e => e.TeamKey != null),
            names = others.Take(8).Select(e => e.Name).ToList(),
            maxRows = MaxRows,
        };
    }

    public async Task<object> CreateAsync(long companyId, long userId, ClaimsPrincipal who, Guid fileId, SheetLinkCreate p, CancellationToken ct)
    {
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file.");
        if (string.IsNullOrWhiteSpace(p.TableId) || string.IsNullOrWhiteSpace(p.Sql)) throw new SheetLinkException(400, "Choose a saved query or a table to link.");
        var tableId = p.TableId.Replace("Table/", "");
        var deny = await DenyAsync(tableId, p.Sql, who, ct);
        if (deny != null) throw new SheetLinkException(403, deny);
        var cap = Math.Clamp(p.RowCap ?? MaxRows, 1, MaxRows);
        var (cols, rows, capped, total) = await ReadFriendlyAsync(tableId, p.Sql, cap, ct);
        var (name, origin) = await WhoAsync(companyId, userId, ct);
        var now = DateTime.UtcNow;
        var link = new SheetLinkDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], CompanyId = companyId, FileId = fileId.ToString(), Sheet = p.Sheet,
            TableId = tableId, SourceKind = p.SourceKind == "table" ? "table" : "query", SourceName = string.IsNullOrWhiteSpace(p.SourceName) ? tableId : p.SourceName.Trim(),
            Sql = p.Sql, OwnerId = userId, OwnerName = name, RowCap = cap, CreatedAt = now,
        };
        Apply(link, rows.Count, total, capped, now, userId, name, origin);
        await SaveAsync(link);
        await _arango.UpsertVertexAsync(DataCollection, link.Key, new SheetLinkDataDoc { Key = link.Key, Version = link.Version, Columns = cols, Rows = rows });
        await AddRunAsync(link, userId, name, userId, name, "link", rows.Count, total, "ok", null);
        // lineage: the table's page lists this spreadsheet as a consumer
        await _assetLinks.RecordAsync(companyId, userId, "workiq_file", fileId.ToString(), new[] { ("table", tableId) }, "dataset", ct);
        return new { link = View(link), columns = cols, rows };
    }

    private async Task<(List<string> Columns, List<List<object?>> Rows, bool Capped, long? Total)> ReadFriendlyAsync(string tableId, string sql, int cap, CancellationToken ct)
    {
        try { return await ReadAsync(tableId, sql, cap, ct); }
        catch (InvalidOperationException ex) { throw new SheetLinkException(400, ex.Message); }
        catch (KeyNotFoundException ex) { throw new SheetLinkException(404, ex.Message); }
        catch (System.Data.Common.DbException ex) { throw new SheetLinkException(400, ex.Message); }
    }

    private static void Apply(SheetLinkDoc l, int rows, long? total, bool capped, DateTime now, long byId, string by, string origin)
    {
        l.Rows = rows; l.TotalRows = total; l.Capped = capped; l.Version++;
        l.LastRefreshAt = now; l.LastRefreshById = byId; l.LastRefreshBy = by; l.LastOrigin = origin;
    }

    private Task AddRunAsync(SheetLinkDoc l, long byId, string by, long runAsId, string runAs, string origin, int rows, long? total, string result, string? message)
    {
        var key = Guid.NewGuid().ToString("N")[..16];
        return _arango.UpsertVertexAsync(RunCollection, key, new SheetLinkRunDoc
        {
            Key = key, LinkKey = l.Key, At = DateTime.UtcNow, ById = byId, By = by, RunAsId = runAsId, RunAs = runAs,
            Origin = origin, Rows = rows, TotalRows = total, Result = result, Message = message,
        });
    }

    /// <summary>A person (or an agent) presses Refresh: the query runs with the refresher's own access. Refused: nothing stored changes.</summary>
    public async Task<object> RefreshAsync(long companyId, long userId, ClaimsPrincipal who, Guid fileId, string key, CancellationToken ct)
    {
        var l = await RequireAsync(companyId, fileId, key);
        var (name, origin) = await WhoAsync(companyId, userId, ct);
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file to refresh its linked data.");
        var deny = await DenyAsync(l.TableId, l.Sql, who, ct);
        if (deny != null)
        {
            var msg = $"Not refreshed: you don't have access to {l.SourceName}. {deny} The stored values are unchanged.";
            await AddRunAsync(l, userId, name, userId, name, origin, l.Rows, l.TotalRows, "refused", deny);
            throw new SheetLinkException(403, msg);
        }
        var data = await RunAndStoreAsync(l, userId, name, userId, name, origin, ct);
        return new { link = View(l), columns = data.Columns, rows = data.Rows };
    }

    private async Task<SheetLinkDataDoc> RunAndStoreAsync(SheetLinkDoc l, long byId, string by, long runAsId, string runAs, string origin, CancellationToken ct)
    {
        try
        {
            var (cols, rows, capped, total) = await ReadFriendlyAsync(l.TableId, l.Sql, l.RowCap, ct);
            Apply(l, rows.Count, total, capped, DateTime.UtcNow, byId, by, origin);
            if (origin == "schedule") l.NextRunAt = NextRun(l.Schedule, DateTime.UtcNow);
            var data = new SheetLinkDataDoc { Key = l.Key, Version = l.Version, Columns = cols, Rows = rows };
            await _arango.UpsertVertexAsync(DataCollection, l.Key, data);
            await SaveAsync(l);
            await AddRunAsync(l, byId, by, runAsId, runAs, origin, rows.Count, total, "ok", null);
            return data;
        }
        catch (SheetLinkException ex)
        {
            await AddRunAsync(l, byId, by, runAsId, runAs, origin, l.Rows, l.TotalRows, "failed", ex.Message);
            if (origin == "schedule") { l.NextRunAt = NextRun(l.Schedule, DateTime.UtcNow); await SaveAsync(l); }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // any other failure (database down, storage error) is a failed run too: logged, and a schedule moves on to its next slot
            var msg = "The refresh could not finish: " + ex.Message;
            try
            {
                await AddRunAsync(l, byId, by, runAsId, runAs, origin, l.Rows, l.TotalRows, "failed", msg);
                if (origin == "schedule") { l.NextRunAt = NextRun(l.Schedule, DateTime.UtcNow); await SaveAsync(l); }
            }
            catch (Exception) { /* the store itself is down: the caller still gets the failure below */ }
            throw new SheetLinkException(500, msg);
        }
    }

    /// <summary>The rows stored by the latest run (a scheduled refresh stores them for the next person who opens the sheet).</summary>
    public async Task<object> DataAsync(long companyId, Guid fileId, string key)
    {
        var l = await RequireAsync(companyId, fileId, key);
        var d = (await _arango.QueryAsync<SheetLinkDataDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
            new Dictionary<string, object> { { "@c", DataCollection }, { "k", key } })).FirstOrDefault();
        return new { link = View(l), columns = d?.Columns ?? new(), rows = d?.Rows ?? new(), version = d?.Version ?? 0 };
    }

    public async Task<object> MarkAppliedAsync(long companyId, long userId, Guid fileId, string key, int version, CancellationToken ct)
    {
        var l = await RequireAsync(companyId, fileId, key);
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file.");
        if (version > l.AppliedVersion && version <= l.Version) { l.AppliedVersion = version; await SaveAsync(l); }
        return View(l);
    }

    public static DateTime? NextRun(string schedule, DateTime from) => schedule switch
    {
        "hourly" => from.AddHours(1),
        "daily" => from.AddDays(1),
        _ => null,
    };

    /// <summary>Owner only: Off, Hourly or Daily. Setting a schedule again also clears a stop.</summary>
    public async Task<object> ScheduleAsync(long companyId, long userId, Guid fileId, string key, string kind, CancellationToken ct)
    {
        var l = await RequireAsync(companyId, fileId, key);
        if (l.OwnerId != userId) throw new SheetLinkException(403, "Only the person who linked this range sets its schedule.");
        if (kind is not ("off" or "hourly" or "daily")) throw new SheetLinkException(400, "Choose Off, Hourly or Daily.");
        l.Schedule = kind;
        l.NextRunAt = NextRun(kind, DateTime.UtcNow);
        l.StoppedAt = null; l.StopReason = null; l.StopFix = null;
        await SaveAsync(l);
        return View(l);
    }

    /// <summary>
    /// A scheduled run: with the schedule owner's access, never the caller's. If the owner can no longer read the source the
    /// schedule stops with the reason and who can fix it, and the stored values stay as they were.
    /// </summary>
    public async Task<object> RunScheduledAsync(string key, CancellationToken ct, long? onlyOwnerId = null)
    {
        var l = await GetAsync(key) ?? throw new SheetLinkException(404, "This linked range no longer exists.");
        if (onlyOwnerId != null && l.OwnerId != onlyOwnerId) throw new SheetLinkException(403, "Only the person who linked this range runs its schedule.");
        if (l.Schedule == "off") throw new SheetLinkException(400, "No schedule is set.");
        if (l.StoppedAt != null) throw new SheetLinkException(409, $"The schedule is stopped: {l.StopReason}");
        using var scope = _scopes.CreateScope();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == l.OwnerId && x.CompanyId == l.CompanyId && x.Status == "active", ct);
        string? deny = null;
        if (user == null) deny = "The person who set the schedule no longer has an active account.";
        else
        {
            var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId && r.CompanyId == user.CompanyId, ct);
            var extras = await UserPermissionExtrasService.LiveScopesAsync(scope.ServiceProvider, user.Id);
            var principal = ApplicationSessionPrincipalFactory.Create(user, role, extras);
            // the guards read the ambient user: make the owner the user of this scope
            scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
            try
            {
                var tables = scope.ServiceProvider.GetRequiredService<ITableAccessGuard>();
                var queries = scope.ServiceProvider.GetRequiredService<IQueryAccessGuard>();
                deny = await tables.DenyReasonAsync(l.TableId, "repositoryQuery", principal, ct) ?? await queries.DenyReasonAsync(l.TableId, l.Sql, null, principal, ct);
                if (deny == null && await RankAsync(l.CompanyId, l.OwnerId, Guid.Parse(l.FileId), ct) < WorkIqService.Editor)
                    deny = "The person who set the schedule can no longer edit this file.";
            }
            catch (WorkIqException) { deny = "The person who set the schedule can no longer open this file."; }
            finally { scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null; }
        }
        var ownerName = l.OwnerName ?? "The owner";
        if (deny != null)
        {
            l.StoppedAt = DateTime.UtcNow;
            l.NextRunAt = null;
            l.StopReason = user == null || deny.StartsWith("The person") ? deny : $"The owner ({ownerName}) no longer has access to {l.SourceName}.";
            l.StopFix = $"The data owner of {l.SourceName}, or a workspace admin, can restore {ownerName}'s access. Then {ownerName} sets the schedule again.";
            await SaveAsync(l);
            await AddRunAsync(l, l.OwnerId, ownerName, l.OwnerId, ownerName, "schedule", l.Rows, l.TotalRows, "stopped", l.StopReason);
            return new { link = View(l), stopped = true };
        }
        var data = await RunAndStoreAsync(l, l.OwnerId, ownerName, l.OwnerId, ownerName, "schedule", ct);
        return new { link = View(l), stopped = false, columns = data.Columns, rows = data.Rows };
    }

    /// <summary>Links whose schedule is due (all companies; each run checks its own owner).</summary>
    public async Task<List<string>> DueKeysAsync()
    {
        await EnsureAsync();
        return await _arango.QueryAsync<string>("FOR d IN @@c FILTER d.schedule != 'off' AND d.stoppedAt == null AND d.nextRunAt != null AND d.nextRunAt <= @now RETURN d._key",
            new Dictionary<string, object> { { "@c", LinkCollection }, { "now", DateTime.UtcNow.ToString("o") } });
    }

    public async Task UnlinkAsync(long companyId, long userId, Guid fileId, string key, CancellationToken ct)
    {
        var l = await RequireAsync(companyId, fileId, key);
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file.");
        await _arango.DeleteDocumentAsync(LinkCollection, key);
        await _arango.DeleteDocumentAsync(DataCollection, key);
    }

    public async Task<object> LineageAsync(long companyId, Guid fileId, string key)
    {
        var l = await RequireAsync(companyId, fileId, key);
        var runs = await _arango.QueryAsync<SheetLinkRunDoc>("FOR r IN @@c FILTER r.linkKey == @k SORT r.at DESC LIMIT 50 RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", key } });
        return new
        {
            link = View(l),
            source = new { id = l.TableId, name = l.SourceName, kind = l.SourceKind, sql = l.Sql },
            runs = runs.Select(r => new { at = r.At, by = r.By, runAs = r.RunAs, runAsId = r.RunAsId, origin = r.Origin, rows = r.Rows, totalRows = r.TotalRows, result = r.Result, message = r.Message }),
        };
    }

    public object View(SheetLinkDoc l) => new
    {
        key = l.Key, sheet = l.Sheet, sourceKind = l.SourceKind, sourceName = l.SourceName, tableId = l.TableId, ownerId = l.OwnerId, owner = l.OwnerName,
        rowCap = l.RowCap, rows = l.Rows, totalRows = l.TotalRows, capped = l.Capped, version = l.Version, appliedVersion = l.AppliedVersion,
        lastRefreshAt = l.LastRefreshAt, lastRefreshBy = l.LastRefreshBy, lastOrigin = l.LastOrigin,
        schedule = l.Schedule, nextRunAt = l.NextRunAt, stoppedAt = l.StoppedAt, stopReason = l.StopReason, stopFix = l.StopFix,
    };
}

/// <summary>Wakes every minute and runs the schedules that are due.</summary>
public sealed class SheetLinkWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SheetLinkWorker> _log;
    public SheetLinkWorker(IServiceScopeFactory scopes, ILogger<SheetLinkWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
                List<string> due;
                using (var scope = _scopes.CreateScope()) due = await scope.ServiceProvider.GetRequiredService<SheetLinkService>().DueKeysAsync();
                foreach (var key in due)
                {
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<SheetLinkService>().RunScheduledAsync(key, stoppingToken);
                    }
                    catch (SheetLinkException ex) { _log.LogInformation("Sheet link {Key}: scheduled run did not finish: {Message}", key, ex.Message); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("Sheet link {Key}: scheduled run failed: {Message}", key, ex.Message); }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning("Sheet links: scheduled pass failed: {Message}", ex.Message); }
        }
    }
}
