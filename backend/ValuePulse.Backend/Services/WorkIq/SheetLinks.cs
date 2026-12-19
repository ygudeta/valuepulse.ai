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
    /// <summary>the saved Explorer query the link reads (source kind "query")</summary>
    [JsonPropertyName("savedQueryId")] public string? SavedQueryId { get; set; }
    /// <summary>always the server-built statement (a saved query's text, or SELECT of a catalog table); never client text</summary>
    [JsonPropertyName("sql")] public string Sql { get; set; } = "";
    /// <summary>scheduled runs that failed one after the other (a success resets it; 3 stop the schedule)</summary>
    [JsonPropertyName("failedRuns")] public int FailedRuns { get; set; }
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
    /// <summary>
    /// The password the file's linked sheets are protected with (one per file, the same on each of its links). The sheet's own
    /// Unprotect asks for it, so nobody unprotects a linked sheet from the menu; only an editor's browser gets it (edit rights
    /// checked on each request) to write a refresh. Never part of <see cref="SheetLinkService.View"/>.
    /// </summary>
    [JsonPropertyName("lockKey")] public string? LockKey { get; set; }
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

/// <summary>
/// What a person sends to link a range: a saved-query id or a catalog table id, never SQL. The server loads or builds the
/// statement itself. A payload that carries SQL is refused (see <see cref="SheetLinkService.CreateAsync"/>).
/// </summary>
public sealed class SheetLinkCreate
{
    public string Sheet { get; set; } = "";
    /// <summary>query | table</summary>
    public string? SourceKind { get; set; }
    /// <summary>the catalog table to link (kind "table")</summary>
    public string? TableId { get; set; }
    /// <summary>the saved Explorer query to link (kind "query")</summary>
    public string? QueryId { get; set; }
    public string SourceName { get; set; } = "";
    public int? RowCap { get; set; }
    /// <summary>every property the contract doesn't know: a "sql" among them is refused</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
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

    private Task EnsureAsync() => EnsureAsync(_arango);

    private static async Task EnsureAsync(ArangoGraphService arango)
    {
        if (_ready) return;
        await arango.EnsureDocumentCollectionAsync(LinkCollection);
        await arango.EnsureDocumentCollectionAsync(RunCollection);
        await arango.EnsureDocumentCollectionAsync(DataCollection);
        _ready = true;
    }

    /// <summary>A file's links with their stored rows, for the save guard (<see cref="SheetLinkSaveGuard"/>).</summary>
    public static async Task<List<(SheetLinkDoc Link, SheetLinkDataDoc? Data)>> WithDataAsync(ArangoGraphService arango, long companyId, Guid fileId)
    {
        await EnsureAsync(arango);
        var links = await arango.QueryAsync<SheetLinkDoc>("FOR d IN @@c FILTER d.companyId == @co AND d.fileId == @f RETURN d",
            new Dictionary<string, object> { { "@c", LinkCollection }, { "co", companyId }, { "f", fileId.ToString() } });
        var list = new List<(SheetLinkDoc, SheetLinkDataDoc?)>();
        foreach (var l in links)
            list.Add((l, (await arango.QueryAsync<SheetLinkDataDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
                new Dictionary<string, object> { { "@c", DataCollection }, { "k", l.Key } })).FirstOrDefault()));
        return list;
    }

    private static string NewLockKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    /// <summary>The file's lock key, made once and put on every link of the file that lacks it.</summary>
    private async Task<string> FileLockKeyAsync(long companyId, Guid fileId, string? newKey = null)
    {
        var links = await ListAsync(companyId, fileId);
        var key = links.Select(l => l.LockKey).FirstOrDefault(k => !string.IsNullOrEmpty(k)) ?? newKey ?? NewLockKey();
        foreach (var l in links.Where(l => l.LockKey != key)) { l.LockKey = key; await SaveAsync(l); }
        return key;
    }

    /// <summary>
    /// The password of the file's linked sheets, for an editor's browser to unprotect around a refresh. Edit rights are checked
    /// on every call: a reader or commenter gets 403, so the sheet's own Unprotect never works for them.
    /// </summary>
    public async Task<object> LockAsync(long companyId, long userId, Guid fileId, CancellationToken ct)
    {
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file.");
        if ((await ListAsync(companyId, fileId)).Count == 0) throw new SheetLinkException(404, "This file has no linked ranges.");
        return new { key = await FileLockKeyAsync(companyId, fileId) };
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

    private static readonly Regex GoneText = new(
        @"does not exist|doesn't exist|not found|no such table|invalid object name|permission denied|access denied|not authori[sz]ed|insufficient privilege|forbidden",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Mutating = new(
        @"\b(insert|update|delete|drop|alter|create|truncate|merge|grant|revoke|call|exec|execute|into|upsert)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Hidden = new(
        @"--[^\n]*|/\*.*?\*/|'(?:[^']|'')*'|""(?:[^""]|"""")*""|`[^`]*`|\[[^\]]*\]",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>What a link may run: the server-built or saved statement, resolved for one person.</summary>
    private sealed record Source(string TableId, string Sql, string Name, string? QueryId);

    /// <summary>
    /// Runs <paramref name="body"/> in its own service scope in which <paramref name="who"/> is the current user (the scope's
    /// HttpContext carries the principal), so the guards and the repository path see that person, never an ambient or service
    /// identity. The caller's own context is put back afterwards.
    /// </summary>
    public static Task<T> RunAsAsync<T>(IServiceScopeFactory scopes, ClaimsPrincipal who, Func<IServiceProvider, Task<T>> body)
    {
        // The accessor keeps its context in an AsyncLocal holder that a setter empties for everyone who shares it, so the work
        // runs on a flow that starts without the caller's holder: the caller's own request context is never touched.
        using (ExecutionContext.SuppressFlow())
            return Task.Run(async () =>
            {
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
                    new DefaultHttpContext { User = who, RequestServices = scope.ServiceProvider };
                return await body(scope.ServiceProvider);
            });
    }

    /// <summary>Null when the text is one plain SELECT (or WITH ... SELECT); otherwise why a link cannot run it.</summary>
    public static string? SingleSelectProblem(string? sql)
    {
        var s = Plain(sql ?? "");
        if (s.Length == 0) return "The query is empty.";
        var bare = Hidden.Replace(s, " "); // comments, strings and quoted names can't hide a second statement or a keyword
        if (bare.Contains(';')) return "Only one statement can be linked: this query has more than one.";
        if (!Regex.IsMatch(bare, @"^\s*\(*\s*(select|with)\b", RegexOptions.IgnoreCase)) return "Only a SELECT query can be linked.";
        var m = Mutating.Match(bare);
        if (m.Success) return $"Only a read-only SELECT can be linked: this query uses {m.Value.ToUpperInvariant()}.";
        return null;
    }

    /// <summary>Who will see the stored values: people (each once, the owner and the person linking left out) and teams (not their members).</summary>
    public static (int People, int Teams, List<string> Names) Audience(IEnumerable<WorkIqService.AccessEntryDto> access, long callerId)
    {
        var entries = access.Where(e => e.Role != "owner").ToList();
        var people = entries.Where(e => e.TeamKey == null && e.UserId != callerId && !string.IsNullOrEmpty(e.Name)).GroupBy(e => e.UserId).Select(g => g.First()).ToList();
        var teams = entries.Where(e => e.TeamKey != null).GroupBy(e => e.TeamKey).Select(g => g.First()).ToList();
        return (people.Count, teams.Count, people.Concat(teams).Select(e => e.Name).Take(8).ToList());
    }

    private static string CleanTableId(string? id)
    {
        var t = (id ?? "").Trim().Replace("Table/", "");
        if (t.Length == 0 || t.Length > 120 || !Regex.IsMatch(t, @"^[A-Za-z0-9_\-]+$")) throw new SheetLinkException(400, "Choose a saved query or a catalog table to link.");
        return t;
    }

    /// <summary>
    /// Turns a saved-query id or a catalog table id into the statement the link runs, with the same checks Explorer makes for
    /// <paramref name="who"/>: the saved query must be openable by them, the table and the statement must pass the table and query guards.
    /// </summary>
    private static async Task<Source> ResolveAsync(IServiceProvider sp, ClaimsPrincipal who, long companyId, string kind, string? tableId, string? queryId, CancellationToken ct)
    {
        string table, sql, name;
        if (kind == "table")
        {
            table = CleanTableId(tableId);
            var deny = await sp.GetRequiredService<ITableAccessGuard>().DenyReasonAsync(table, "repositoryQuery", who, ct);
            if (deny != null) throw new SheetLinkException(403, deny);
            var built = await sp.GetRequiredService<RepositoryService>().BuildSelectAllAsync(table)
                ?? throw new SheetLinkException(404, "This table is no longer in the catalog.");
            (sql, name) = built;
            queryId = null;
        }
        else
        {
            if (!long.TryParse(queryId, out var qid)) throw new SheetLinkException(400, "Choose a saved query or a catalog table to link.");
            var db = sp.GetRequiredService<AppDbContext>();
            var q = await db.Explorers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == qid && e.CompanyId == companyId, ct)
                ?? throw new SheetLinkException(404, "This saved query no longer exists.");
            if (!await sp.GetRequiredService<IResourceAccessEvaluator>().HasExplorerPermissionAsync(qid, "queriesList", who, ct))
                throw new SheetLinkException(403, "You can't open this saved query.");
            var tkey = await TableOfQueryAsync(db, q, ct) ?? throw new SheetLinkException(400, "This saved query isn't tied to a table, so it can't be linked.");
            var tdeny = await sp.GetRequiredService<ITableAccessGuard>().DenyReasonAsync(tkey, "repositoryQuery", who, ct);
            if (tdeny != null) throw new SheetLinkException(403, tdeny);
            table = tkey; sql = Plain(q.Input ?? ""); name = q.Name; queryId = qid.ToString();
        }
        var problem = SingleSelectProblem(sql);
        if (problem != null) throw new SheetLinkException(400, problem);
        var qdeny = await sp.GetRequiredService<IQueryAccessGuard>().DenyReasonAsync(table, sql, null, who, ct);
        if (qdeny != null) throw new SheetLinkException(403, qdeny);
        return new Source(table, sql, name, queryId);
    }

    /// <summary>The catalog table a saved query runs on (its table, or the product's table).</summary>
    private static async Task<string?> TableOfQueryAsync(AppDbContext db, ValuePulse.Backend.Models.DB.ExplorerDb q, CancellationToken ct)
    {
        if (q.SourceFrom == "repository") return string.IsNullOrWhiteSpace(q.SourceEntity) ? null : q.SourceEntity.Replace("Table/", "");
        if (q.SourceFrom != "product" || !long.TryParse(q.SourceEntity, out var pid)) return null;
        var p = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid, ct);
        if (p == null) return null;
        if (!string.IsNullOrEmpty(p.RepositoryId)) return p.RepositoryId;
        foreach (var aid in p.Assets ?? new List<long>())
        {
            var a = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == aid, ct);
            if (!string.IsNullOrEmpty(a?.RepositoryId)) return a!.RepositoryId;
        }
        return null;
    }

    /// <summary>Resolves the source and reads its rows, all inside the scope of <paramref name="who"/> (their access, nobody else's).</summary>
    private async Task<(Source Src, List<string> Columns, List<List<object?>> Rows, bool Capped, long? Total)> LoadAsync(
        ClaimsPrincipal who, long companyId, string kind, string? tableId, string? queryId, int cap, CancellationToken ct) =>
        await RunAsAsync(_scopes, who, async sp =>
        {
            var src = await ResolveAsync(sp, who, companyId, kind, tableId, queryId, ct);
            try
            {
                var r = await ReadAsync(sp.GetRequiredService<RepositoryService>(), src.TableId, src.Sql, cap, ct);
                return (src, r.Columns, r.Rows, r.Capped, r.Total);
            }
            catch (InvalidOperationException ex) { throw new SheetLinkException(400, ex.Message); }
            catch (KeyNotFoundException ex) { throw new SheetLinkException(404, ex.Message); }
            catch (System.Data.Common.DbException ex) { throw new SheetLinkException(400, ex.Message); }
        });

    private async Task<(string Name, string Origin)> WhoAsync(long companyId, long userId, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.CompanyId == companyId, ct);
        return (u?.Name ?? u?.Email ?? "Someone", u != null && AgentRules.IsAgent(u) ? "agent" : "person");
    }

    // ---- reading the source ----

    private static string Plain(string sql) => Regex.Replace(sql.Trim(), @";\s*$", "");

    /// <summary>Runs the statement as a stream (the same read-only path as Explorer) and collects up to cap+1 rows to know whether the cap cut something.</summary>
    private static async Task<(List<string> Columns, List<List<object?>> Rows, bool Capped, long? Total)> ReadAsync(RepositoryService repo, string tableId, string sql, int cap, CancellationToken ct)
    {
        // sql is only ever the server-built or saved statement (ResolveAsync), already checked to be one SELECT
        var ctx = new DefaultHttpContext();
        await using var body = new MemoryStream();
        ctx.Response.Body = body;
        await repo.StreamQueryAsync(tableId, Plain(sql), cap + 1, ctx.Response, ct);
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
        if (cols.Count == 0)
        {
            // a source with no rows streams no batch (and maybe no schema): the header still comes from the statement's own columns
            try
            {
                var z = await repo.ExecuteQueryAsync(tableId, new QueryRequestModel { Input = $"SELECT * FROM ({Plain(sql)}) AS vp_sheet_link WHERE 1 = 0", Limit = 1 });
                cols = z.Output?.Columns?.Select(c => c.Name).Where(n => !string.IsNullOrEmpty(n)).ToList() ?? new();
            }
            catch { /* the sheet then reports the empty result */ }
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
                var c = await repo.ExecuteQueryAsync(tableId, new QueryRequestModel { Input = $"SELECT COUNT(*) AS n FROM ({Plain(sql)}) AS vp_sheet_link", Limit = 1 });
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
        var (people, teams, names) = Audience(list, userId);
        return new { people, teams, names, maxRows = MaxRows };
    }

    /// <summary>
    /// Links a range to a saved query or a catalog table, by id. The server loads or builds the statement itself and checks
    /// it as the person linking; SQL sent by the client is refused, not ignored.
    /// </summary>
    public async Task<object> CreateAsync(long companyId, long userId, ClaimsPrincipal who, Guid fileId, SheetLinkCreate p, CancellationToken ct)
    {
        if (await RankAsync(companyId, userId, fileId, ct) < WorkIqService.Editor) throw new SheetLinkException(403, "You need edit access to this file.");
        if (p.Extra != null && p.Extra.Keys.Any(k => k.Equals("sql", StringComparison.OrdinalIgnoreCase)))
            throw new SheetLinkException(400, "Link a saved query or a catalog table by its id. SQL written by the client is not accepted.");
        var kind = p.SourceKind is "table" or "query" ? p.SourceKind : throw new SheetLinkException(400, "Choose a saved query or a catalog table to link.");
        if (string.IsNullOrWhiteSpace(p.Sheet)) throw new SheetLinkException(400, "Name the sheet that holds the range.");
        var cap = Math.Clamp(p.RowCap ?? MaxRows, 1, MaxRows);
        var (src, cols, rows, capped, total) = await LoadAsync(who, companyId, kind, p.TableId, p.QueryId, cap, ct);
        var (name, origin) = await WhoAsync(companyId, userId, ct);
        var now = DateTime.UtcNow;
        var link = new SheetLinkDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], CompanyId = companyId, FileId = fileId.ToString(), Sheet = p.Sheet,
            TableId = src.TableId, SourceKind = kind, SavedQueryId = src.QueryId,
            SourceName = string.IsNullOrWhiteSpace(p.SourceName) ? src.Name : p.SourceName.Trim(),
            Sql = src.Sql, OwnerId = userId, OwnerName = name, RowCap = cap, CreatedAt = now,
        };
        link.LockKey = await FileLockKeyAsync(companyId, fileId);
        Apply(link, rows.Count, total, capped, now, userId, name, origin);
        await SaveAsync(link);
        await _arango.UpsertVertexAsync(DataCollection, link.Key, new SheetLinkDataDoc { Key = link.Key, Version = link.Version, Columns = cols, Rows = rows });
        await AddRunAsync(link, userId, name, userId, name, "link", rows.Count, total, "ok", null);
        // lineage: the table's page lists this spreadsheet as a consumer
        await _assetLinks.RecordAsync(companyId, userId, "workiq_file", fileId.ToString(), new[] { ("table", src.TableId) }, "dataset", ct);
        return new { link = View(link), columns = cols, rows };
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
        var data = await RunAndStoreAsync(l, userId, name, userId, name, origin, who, ct);
        return new { link = View(l), columns = data.Columns, rows = data.Rows };
    }

    private const int MaxFailedRuns = 3;

    /// <summary>
    /// One run of a link as <paramref name="runAs"/> (the refresher, or the schedule's owner): the source is resolved again from
    /// its saved query or table, checked and read in that person's scope. A scheduled run that fails because the source or the
    /// access is gone stops the schedule; any other failure counts, and the third in a row stops it too.
    /// </summary>
    private async Task<SheetLinkDataDoc> RunAndStoreAsync(SheetLinkDoc l, long byId, string by, long runAsId, string runAs, string origin, ClaimsPrincipal runAsPrincipal, CancellationToken ct)
    {
        try
        {
            if (l.SourceKind == "query" && string.IsNullOrEmpty(l.SavedQueryId))
                throw new SheetLinkException(404, $"{l.SourceName} was linked before saved queries were tracked, so it can't be re-read safely. Unlink it and link the saved query again.");
            var (src, cols, rows, capped, total) = await LoadAsync(runAsPrincipal, l.CompanyId, l.SourceKind, l.TableId, l.SavedQueryId, l.RowCap, ct);
            l.TableId = src.TableId; l.Sql = src.Sql; // always the server-built text
            Apply(l, rows.Count, total, capped, DateTime.UtcNow, byId, by, origin);
            l.FailedRuns = 0;
            if (origin == "schedule") l.NextRunAt = NextRun(l.Schedule, DateTime.UtcNow);
            var data = new SheetLinkDataDoc { Key = l.Key, Version = l.Version, Columns = cols, Rows = rows };
            await _arango.UpsertVertexAsync(DataCollection, l.Key, data);
            await SaveAsync(l);
            await AddRunAsync(l, byId, by, runAsId, runAs, origin, rows.Count, total, "ok", null);
            return data;
        }
        catch (SheetLinkException ex) { throw await FailedAsync(l, byId, by, runAsId, runAs, origin, ex.Status, ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // any other failure (database down, storage error) is a failed run too: logged, and a schedule moves on to its next slot
            throw await FailedAsync(l, byId, by, runAsId, runAs, origin, 500, "The refresh could not finish: " + ex.Message);
        }
    }

    /// <summary>True when a scheduled run failed because the source or the owner's access to it is gone (retrying cannot help).</summary>
    public static bool SourceOrAccessGone(int status, string message) => status is 403 or 404 || (status == 400 && GoneText.IsMatch(message));

    /// <summary>Records a failed run (and for a schedule: counts it or stops it) and returns what to tell the caller.</summary>
    private async Task<SheetLinkException> FailedAsync(SheetLinkDoc l, long byId, string by, long runAsId, string runAs, string origin, int status, string message)
    {
        var told = message;
        try
        {
            if (origin == "schedule")
            {
                if (SourceOrAccessGone(status, message)) await StopAsync(l, status == 403 ? AccessLostReason(l) : $"{l.SourceName} is no longer available: {message}", GoneFix(l), message);
                else if (++l.FailedRuns >= MaxFailedRuns) await StopAsync(l, $"The scheduled refresh failed {MaxFailedRuns} times in a row. Last message: {message}", GoneFix(l), message);
                else
                {
                    await AddRunAsync(l, byId, by, runAsId, runAs, origin, l.Rows, l.TotalRows, "failed", message);
                    l.NextRunAt = NextRun(l.Schedule, DateTime.UtcNow);
                    await SaveAsync(l);
                }
            }
            else if (status == 403)
            {
                told = $"Not refreshed: you don't have access to {l.SourceName}. {message} The stored values are unchanged.";
                await AddRunAsync(l, byId, by, runAsId, runAs, origin, l.Rows, l.TotalRows, "refused", message);
            }
            else await AddRunAsync(l, byId, by, runAsId, runAs, origin, l.Rows, l.TotalRows, "failed", message);
        }
        catch (Exception) { /* the store itself is down: the caller still gets the failure below */ }
        return new SheetLinkException(status, told);
    }

    private static string AccessLostReason(SheetLinkDoc l) => $"The owner ({l.OwnerName ?? "the person who set the schedule"}) no longer has access to {l.SourceName}.";
    private static string GoneFix(SheetLinkDoc l) =>
        $"The data owner of {l.SourceName}, or a workspace admin, can restore {l.OwnerName ?? "the owner"}'s access or the source. Then {l.OwnerName ?? "the owner"} sets the schedule again.";

    /// <summary>Stops the schedule with a reason people can read in the sheet; the stored values stay as they were.</summary>
    private async Task StopAsync(SheetLinkDoc l, string reason, string fix, string? detail = null)
    {
        l.StoppedAt = DateTime.UtcNow;
        l.NextRunAt = null;
        l.StopReason = reason;
        l.StopFix = fix;
        await SaveAsync(l);
        var owner = l.OwnerName ?? "The owner";
        await AddRunAsync(l, l.OwnerId, owner, l.OwnerId, owner, "schedule", l.Rows, l.TotalRows, "stopped", detail ?? reason);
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
        l.StoppedAt = null; l.StopReason = null; l.StopFix = null; l.FailedRuns = 0;
        await SaveAsync(l);
        return View(l);
    }

    /// <summary>
    /// A scheduled run: with the schedule owner's access, never the caller's. If the owner can no longer read the source the
    /// schedule stops with the reason and who can fix it, and the stored values stay as they were.
    /// </summary>
    public async Task<object> RunScheduledAsync(string key, CancellationToken ct)
    {
        var l = await GetAsync(key) ?? throw new SheetLinkException(404, "This linked range no longer exists.");
        if (l.Schedule == "off") throw new SheetLinkException(400, "No schedule is set.");
        if (l.StoppedAt != null) throw new SheetLinkException(409, $"The schedule is stopped: {l.StopReason}");
        var ownerName = l.OwnerName ?? "The owner";
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == l.OwnerId && x.CompanyId == l.CompanyId && x.Status == "active", ct);
        string? lost = user == null ? "The person who set the schedule no longer has an active account." : null;
        ClaimsPrincipal? principal = null;
        if (user != null)
        {
            using var scope = _scopes.CreateScope();
            var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId && r.CompanyId == user.CompanyId, ct);
            var extras = await UserPermissionExtrasService.LiveScopesAsync(scope.ServiceProvider, user.Id);
            principal = ApplicationSessionPrincipalFactory.Create(user, role, extras);
            try
            {
                if (await RankAsync(l.CompanyId, l.OwnerId, Guid.Parse(l.FileId), ct) < WorkIqService.Editor)
                    lost = "The person who set the schedule can no longer edit this file.";
            }
            catch (WorkIqException) { lost = "The person who set the schedule can no longer open this file."; }
        }
        if (lost != null || principal == null)
        {
            await StopAsync(l, lost ?? "The person who set the schedule can no longer run it.",
                $"A workspace admin can restore {ownerName}'s access, or someone with edit access can link the data again.");
            return new { link = View(l), stopped = true };
        }
        try
        {
            // the query itself runs in the owner's scope (their principal is the current user for the guards and the repository path)
            var data = await RunAndStoreAsync(l, l.OwnerId, ownerName, l.OwnerId, ownerName, "schedule", principal, ct);
            return new { link = View(l), stopped = false, columns = data.Columns, rows = data.Rows };
        }
        catch (SheetLinkException) when (l.StoppedAt != null) { return new { link = View(l), stopped = true }; }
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
