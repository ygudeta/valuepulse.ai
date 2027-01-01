using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed class WorkIqStorageSettingsDto
{
    /// <summary>"local" (the server's drive) or "connection" (an S3 / ADLS connection from the Connections page).</summary>
    public string Provider { get; set; } = "local";
    public long? ConnectionId { get; set; }
    /// <summary>Local only: copy new versions to this cloud connection every SyncMinutes.</summary>
    public long? SyncConnectionId { get; set; }
    public int SyncMinutes { get; set; } = 15;
    public DateTime? LastSyncAt { get; set; }
    public string? LastSyncError { get; set; }
    public int PendingSync { get; set; }
    public string Status { get; set; } = "default";
    public string? LastError { get; set; }
    public DateTime? LastTestedAt { get; set; }
    /// <summary>Storage connections (S3, ADLS) an admin can choose.</summary>
    public List<StorageConnectionDto> Connections { get; set; } = new();
}

public sealed class LabelDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#5B8DEF";
    public int Count { get; set; }
}

public sealed class StorageConnectionDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public string? Status { get; set; }
}

/// <summary>Where a file's current version is stored: the cloud and its full path (file information panel).</summary>
public sealed class WorkIqStorageLocationDto
{
    /// <summary>gcs | s3 | adls | local</summary>
    public string Kind { get; set; } = "local";
    /// <summary>"Google Cloud Storage", "Amazon S3", "Azure Data Lake Storage", "ValuePulse server"</summary>
    public string Label { get; set; } = "";
    /// <summary>The storage connection's name (Connections page), when it is one.</summary>
    public string? Connection { get; set; }
    /// <summary>gs://bucket/prefix/key, s3://…, abfss://container@account.dfs.core.windows.net/…, or the key on the server</summary>
    public string Path { get; set; } = "";
    /// <summary>The object in the cloud's own console (GCS, S3); none for ADLS or the server.</summary>
    public string? Url { get; set; }
    public int Version { get; set; }
    /// <summary>Local files with a scheduled cloud copy: where that copy is (once this version is synced).</summary>
    public WorkIqStorageLocationDto? CloudCopy { get; set; }
}

public sealed class WorkIqFileDto
{
    public Guid Id { get; set; }
    /// <summary>Set on a document tab: the document it belongs to (open that, on this tab).</summary>
    public Guid? TabOfId { get; set; }
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public long Size { get; set; }
    public bool Starred { get; set; }
    public bool Trashed { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime UpdatedDate { get; set; }
    public DateTime? LastOpenedAt { get; set; }
    public string Owner { get; set; } = "me";
    public bool IsOwner { get; set; } = true;
    /// <summary>The caller's role: owner | editor | commenter | viewer.</summary>
    public string Role { get; set; } = "owner";
    public string? PublicToken { get; set; }
    public string? PublicRole { get; set; }
    /// <summary>Shared with people or by link (the people icon beside the name).</summary>
    public bool Shared { get; set; }
    public long OwnerId { get; set; }
    /// <summary>Shared with you and not opened yet (shown bold, like unread mail).</summary>
    public bool IsNew { get; set; }
    /// <summary>Containing folder's name ("My files" at the root; "Shared with me" for a shared item whose folder you can't open).</summary>
    public string? Location { get; set; }
    public List<LabelDto> Labels { get; set; } = new();
    public DateTime? MyOpenedAt { get; set; }
    public DateTime? MyEditedAt { get; set; }
    public int Version { get; set; }
    /// <summary>Set on the answer to a restore that had to move the file: why it is in My files.</summary>
    public string? Notice { get; set; }
}

public sealed class WorkIqException : Exception
{
    public int Status { get; }
    public WorkIqException(int status, string message) : base(message) { Status = status; }
}

public partial class WorkIqService
{
    public const long MaxUploadBytes = 200L * 1024 * 1024;
    private static readonly string[] Providers = { "local", "azure", "s3" };
    private static readonly HashSet<string> Roles = new() { "viewer", "commenter", "editor" };

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly WorkIqIndexer _indexer;
    private readonly IServiceProvider? _services;

    public WorkIqService(AppDbContext db, IConfiguration config, IWebHostEnvironment env, WorkIqIndexer indexer, IServiceProvider? services = null)
    {
        _db = db; _config = config; _env = env; _indexer = indexer; _services = services;
    }

    /// <summary>The file, or a folder above it, is in the trash.</summary>
    private async Task<bool> InTrashAsync(WorkIqFileDb f, CancellationToken ct)
    {
        if (f.TrashedAt != null) return true;
        var seen = new HashSet<Guid> { f.Id };
        for (var p = f.ParentId; p != null && seen.Add(p.Value);)
        {
            var parent = await _db.WorkIqFiles.AsNoTracking().Where(x => x.Id == p.Value).Select(x => new { x.TrashedAt, x.ParentId }).FirstOrDefaultAsync(ct);
            if (parent == null) return false;
            if (parent.TrashedAt != null) return true;
            p = parent.ParentId;
        }
        return false;
    }

    // ---------------- storage settings (company admin) ----------------

    private static long? Long(Dictionary<string, string?> d, string k) => long.TryParse(d.GetValueOrDefault(k), out var v) ? v : null;

    public async Task<WorkIqStorageSettingsDto> GetSettingsAsync(long companyId, CancellationToken ct)
    {
        var row = await _db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        var dto = new WorkIqStorageSettingsDto
        {
            Provider = row?.Provider == "connection" ? "connection" : "local",
            ConnectionId = row == null ? null : Long(row.Settings, "connectionId"),
            SyncConnectionId = row == null ? null : Long(row.Settings, "syncConnectionId"),
            SyncMinutes = int.TryParse(row?.Settings.GetValueOrDefault("syncMinutes"), out var m) ? m : 15,
            LastSyncAt = DateTime.TryParse(row?.Settings.GetValueOrDefault("lastSyncAt"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null,
            LastSyncError = row?.Settings.GetValueOrDefault("lastSyncError"),
            Status = row?.Status ?? "default", LastError = row?.LastError, LastTestedAt = row?.LastTestedAt,
        };
        dto.Connections = await _db.Connections.AsNoTracking()
            .Where(c => c.CompanyId == companyId && (c.PlatformName == "s3" || c.PlatformName == "adls" || c.PlatformName == "gcs"))
            .OrderBy(c => c.Name).Select(c => new StorageConnectionDto { Id = c.Id, Name = c.Name, Platform = c.PlatformName, Status = c.Status }).ToListAsync(ct);
        if (dto.SyncConnectionId != null)
            dto.PendingSync = await _db.WorkIqFiles.CountAsync(f => f.CompanyId == companyId && f.StorageProvider == "local" && f.Version > f.SyncedVersion, ct);
        return dto;
    }

    /// <summary>
    /// Sets where new files go: the local drive (optionally copied to a cloud connection on a schedule) or a storage
    /// connection. A connection is tested (write, read back, delete) before it is saved.
    /// </summary>
    public async Task<WorkIqStorageSettingsDto> SaveSettingsAsync(long companyId, long userId, string provider, long? connectionId,
        long? syncConnectionId, int? syncMinutes, CancellationToken ct)
    {
        provider = (provider ?? "").Trim().ToLowerInvariant();
        if (provider is not ("local" or "connection")) throw new WorkIqException(400, "Choose the local drive or a storage connection.");
        if (provider == "local" && !_env.IsDevelopment() && _config["WorkIq:AllowLocalStorage"] != "true" && syncConnectionId == null)
            throw new WorkIqException(400, "Local storage needs a cloud copy outside development. Choose an S3 or ADLS connection to sync to.");
        var test = provider == "connection" ? connectionId : syncConnectionId;
        if (provider == "connection" && connectionId == null) throw new WorkIqException(400, "Choose a storage connection.");
        if (test != null)
        {
            var store = await ConnectionStoreAsync(companyId, test.Value, ct);
            try { await store.TestAsync(ct); }
            catch (Exception ex) { throw new WorkIqException(400, "Connection test failed: " + Short(ex)); }
            finally { (store as IDisposable)?.Dispose(); }
        }
        var row = await _db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        if (row == null) { row = new WorkIqStorageSettingsDb { CompanyId = companyId }; _db.WorkIqStorageSettings.Add(row); }
        var keep = row.Settings ?? new();
        row.Provider = provider;
        row.Settings = new Dictionary<string, string?>
        {
            ["connectionId"] = provider == "connection" ? connectionId?.ToString() : null,
            ["syncConnectionId"] = provider == "local" ? syncConnectionId?.ToString() : null,
            ["syncMinutes"] = Math.Clamp(syncMinutes ?? 15, 5, 1440).ToString(),
            ["lastSyncAt"] = keep.GetValueOrDefault("lastSyncAt"),
            ["lastSyncError"] = keep.GetValueOrDefault("lastSyncError"),
        };
        row.Status = "connected"; row.LastError = null; row.LastTestedAt = DateTime.UtcNow; row.UpdatedBy = userId; row.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await GetSettingsAsync(companyId, ct);
    }

    /// <summary>A storage connection of this company as a store.</summary>
    private async Task<IWorkIqBlobStore> ConnectionStoreAsync(long companyId, long connectionId, CancellationToken ct)
    {
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == connectionId && x.CompanyId == companyId, ct)
                ?? throw new WorkIqException(404, "Storage connection not found.");
        if (!WorkIqStorageKeys.IsStoragePlatform(c.PlatformName)) throw new WorkIqException(400, "That connection is not S3 or ADLS storage.");
        return WorkIqStorageKeys.FromConnection(c.PlatformName, c.Resource, c.Auth?.Method, c.Auth?.Credentials);
    }

    private IWorkIqBlobStore Local() =>
        new LocalWorkIqBlobStore(_config["WorkIq:LocalRoot"] ?? Path.Combine(_env.ContentRootPath, "App_Data", "workiq"));

    /// <summary>
    /// The store a file lives in ("local" or "conn:{id}"), or, for a new version (provider null), the company's current
    /// destination. Files written to one store stay readable there after the destination changes.
    /// </summary>
    private async Task<IWorkIqBlobStore> StoreAsync(long companyId, string? provider, CancellationToken ct)
    {
        if (provider == null)
        {
            var row = await _db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
            provider = row?.Provider == "connection" && Long(row.Settings, "connectionId") is { } cid ? $"conn:{cid}" : "local";
        }
        if (provider.StartsWith("conn:") && long.TryParse(provider[5..], out var id))
        {
            var store = await ConnectionStoreAsync(companyId, id, ct);
            return new NamedStore(store, provider);
        }
        return Local();
    }

    /// <summary>Stores a blob that isn't a file version (organization templates) in the company's current destination.</summary>
    public async Task<string> PutBlobAsync(long companyId, string key, Stream content, CancellationToken ct)
    {
        var store = await StoreAsync(companyId, null, ct);
        try { await store.PutAsync(key, content, null, ct); return store.Provider; }
        finally { (store as IDisposable)?.Dispose(); }
    }

    public async Task<Stream> GetBlobAsync(long companyId, string provider, string key, CancellationToken ct)
    {
        var store = await StoreAsync(companyId, provider, ct);
        try
        {
            // buffer so the store (and its client) can be released
            var ms = new MemoryStream();
            await using (var s = await store.GetAsync(key, ct)) await s.CopyToAsync(ms, ct);
            ms.Position = 0;
            return ms;
        }
        finally { (store as IDisposable)?.Dispose(); }
    }

    public async Task DeleteBlobAsync(long companyId, string provider, string key, CancellationToken ct)
    {
        var store = await StoreAsync(companyId, provider, ct);
        try { await store.DeleteAsync(key, ct); }
        finally { (store as IDisposable)?.Dispose(); }
    }

    /// <summary>Remembers which store a version went to (Provider = "conn:{id}").</summary>
    private sealed class NamedStore : IWorkIqBlobStore, IDisposable
    {
        private readonly IWorkIqBlobStore _inner;
        public NamedStore(IWorkIqBlobStore inner, string name) { _inner = inner; Provider = name; }
        public string Provider { get; }
        public Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct) => _inner.PutAsync(key, content, contentType, ct);
        // the creator's labels pass through (a wrapper that dropped them left the bucket's objects unlabelled)
        public Task PutAsync(string key, Stream content, string? contentType, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct) =>
            _inner.PutAsync(key, content, contentType, metadata, ct);
        public Task<Stream> GetAsync(string key, CancellationToken ct) => _inner.GetAsync(key, ct);
        public Task<Stream> OpenSeekableAsync(string key, CancellationToken ct) => _inner.OpenSeekableAsync(key, ct);
        public Task DeleteAsync(string key, CancellationToken ct) => _inner.DeleteAsync(key, ct);
        public Task CopyAsync(string fromKey, string toKey, CancellationToken ct) => _inner.CopyAsync(fromKey, toKey, ct);
        public void Dispose() => (_inner as IDisposable)?.Dispose();
    }

    /// <summary>
    /// Local drive + cloud copy: copies every version not yet in the cloud connection (same keys), oldest first.
    /// Runs on a schedule (every few minutes; each company at its own interval) and from "Sync now".
    /// </summary>
    public async Task<(int Files, int Versions, string? Error)> SyncToCloudAsync(long companyId, bool force, CancellationToken ct)
    {
        var row = await _db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        if (row == null || row.Provider != "local" || Long(row.Settings, "syncConnectionId") is not { } target) return (0, 0, null);
        var minutes = int.TryParse(row.Settings.GetValueOrDefault("syncMinutes"), out var m) ? m : 15;
        if (!force && DateTime.TryParse(row.Settings.GetValueOrDefault("lastSyncAt"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
            && DateTime.UtcNow - last < TimeSpan.FromMinutes(minutes)) return (0, 0, null);
        int files = 0, versions = 0; string? error = null;
        var local = Local();
        IWorkIqBlobStore? cloud = null;
        try
        {
            cloud = await ConnectionStoreAsync(companyId, target, ct);
            var pending = await _db.WorkIqFiles.Where(f => f.CompanyId == companyId && f.StorageProvider == "local" && f.Version > f.SyncedVersion)
                .OrderBy(f => f.UpdatedDate).Take(500).ToListAsync(ct);
            foreach (var f in pending)
            {
                for (var v = f.SyncedVersion + 1; v <= f.Version; v++)
                {
                    var row2 = await _db.WorkIqFileVersions.Where(x => x.FileId == f.Id && x.Version == v).Select(x => new { x.CreatedBy, x.StorageKey }).FirstOrDefaultAsync(ct);
                    var key = row2?.StorageKey ?? WorkIqStorageKeys.For(companyId, f.Id, v);
                    Stream src;
                    try { src = await local.GetAsync(key, ct); } catch (FileNotFoundException) { continue; }
                    await using (src) await cloud.PutAsync(key, src, f.ContentType, await CreatorLabelsAsync(f, v, row2?.CreatedBy, ct), ct);
                    versions++;
                }
                f.SyncedVersion = f.Version; files++;
                await _db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex) { error = Short(ex); }
        finally { (cloud as IDisposable)?.Dispose(); }
        row.Settings = new Dictionary<string, string?>(row.Settings) { ["lastSyncAt"] = DateTime.UtcNow.ToString("o"), ["lastSyncError"] = error };
        await _db.SaveChangesAsync(ct);
        return (files, versions, error);
    }

    /// <summary>Hangfire, every 5 minutes: each company with a cloud copy, at its own interval.</summary>
    public async Task SyncAllAsync()
    {
        var companies = await _db.WorkIqStorageSettings.AsNoTracking().Where(x => x.Provider == "local").Select(x => x.CompanyId).ToListAsync();
        foreach (var c in companies) await SyncToCloudAsync(c, false, CancellationToken.None);
    }

    private static string Short(Exception ex)
    {
        var m = (ex.InnerException?.Message ?? ex.Message).Replace("\n", " ");
        return m.Length > 300 ? m[..300] : m;
    }

    // ---------------- files ----------------

    public static string KindOf(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".docx" or ".doc" or ".odt" or ".rtf" or ".md" or ".txt" => "document",
            ".xlsx" or ".xls" or ".csv" or ".tsv" or ".ods" => "spreadsheet",
            ".pptx" or ".ppt" or ".potx" or ".ppsx" or ".odp" => "presentation",
            ".pdf" => "pdf",
            WorkIqDrawingFile.Extension => WorkIqDrawingFile.Kind,
            _ => "other",
        };
    }

    public static string ContentTypeOf(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".pdf" => "application/pdf",
        ".csv" => "text/csv",
        WorkIqDrawingFile.Extension => "application/vnd.excalidraw+json",
        ".txt" or ".md" => "text/plain",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mkv" => "video/x-matroska",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".m4a" => "audio/mp4",
        ".ogg" or ".oga" => "audio/ogg",
        _ => "application/octet-stream",
    };

    // access: a person's role on a file is "owner" for its owner, else the best share on it or on a folder above it
    public const int Viewer = 1, Commenter = 2, Editor = 3, Owner = 4;
    public static int Rank(string? role) => role switch { "owner" => Owner, "editor" => Editor, "commenter" => Commenter, "viewer" => Viewer, _ => 0 };
    public static string RoleName(int rank) => rank switch { Owner => "owner", Editor => "editor", Commenter => "commenter", Viewer => "viewer", _ => "" };
    private static readonly HashSet<string> ShareRoles = new() { "owner", "editor", "commenter", "viewer" };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(long, long), (List<string> Keys, DateTime At)> TeamCache = new();

    /// <summary>The Access Management teams a person is in, with their parent teams (sub-teams inherit) and the
    /// company's Everyone team: a file shared with any of them is shared with the person. Cached 30 s.</summary>
    public async Task<List<string>> TeamKeysAsync(long companyId, long userId)
    {
        if (TeamCache.TryGetValue((companyId, userId), out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromSeconds(30)) return hit.Keys;
        var svc = _services?.GetService<ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService>();
        if (svc == null) return new List<string>();
        try
        {
            var teams = await svc.ListAsync(companyId);
            var byKey = teams.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => g.First());
            var keys = new HashSet<string>();
            foreach (var t in teams.Where(t => t.Everyone || t.Members.Any(m => m.UserId == userId)))
                foreach (var l in ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService.Lineage(t, byKey)) keys.Add(l.Key);
            var list = keys.ToList();
            TeamCache[(companyId, userId)] = (list, DateTime.UtcNow);
            return list;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log?.LogWarning(ex, "WorkIQ team lookup failed for user {UserId} in company {CompanyId}; using the cached team keys", userId, companyId);
            return hit.Keys ?? new List<string>();   // never widen access on failure
        }
    }

    public static void InvalidateTeams() => TeamCache.Clear();

    private ILogger? Log => _services?.GetService(typeof(ILogger<WorkIqService>)) as ILogger;

    /// <summary>Share rows that give this person access: their own, and their teams'.</summary>
    private IQueryable<WorkIqShareDb> SharesFor(long userId, List<string> teams) =>
        _db.WorkIqShares.Where(x => (x.TeamKey == null && x.UserId == userId) || (x.TeamKey != null && teams.Contains(x.TeamKey)));

    private async Task<int> RankOnAsync(long companyId, long userId, WorkIqFileDb f, CancellationToken ct)
    {
        if (f.OwnerUserId == userId) return Owner;
        var teams = await TeamKeysAsync(companyId, userId);
        var best = 0;
        var node = f;
        for (var depth = 0; node != null && depth < 32; depth++)
        {
            if (node.OwnerUserId == userId && node.Id != f.Id) best = Math.Max(best, Owner);
            foreach (var r in await SharesFor(userId, teams).AsNoTracking().Where(x => x.FileId == node.Id).Select(x => x.Role).ToListAsync(ct))
                best = Math.Max(best, Rank(r)); // "" (star only) ranks 0
            node = node.ParentId == null ? null : await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == node.ParentId && x.CompanyId == companyId, ct);
        }
        return best;
    }

    /// <summary>The file and the caller's rank on it; 404 when the caller has no access (its existence isn't revealed).</summary>
    /// <summary>Throws unless the person holds at least <paramref name="need"/> on the file.</summary>
    public async Task RequireAsync(long companyId, long userId, Guid id, int need, CancellationToken ct) => await AccessAsync(companyId, userId, id, need, ct);

    private async Task<(WorkIqFileDb File, int Rank)> AccessAsync(long companyId, long userId, Guid id, int need, CancellationToken ct)
    {
        var f = await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct)
                ?? throw new WorkIqException(404, "File not found.");
        var rank = await RankOnAsync(companyId, userId, f, ct);
        if (rank == 0) throw new WorkIqException(404, "File not found.");
        // in the trash (or under a trashed folder) it's only its owner's, to restore or delete
        if (f.OwnerUserId != userId && await InTrashAsync(f, ct)) throw new WorkIqException(404, "File not found.");
        if (rank < need) throw new WorkIqException(403, need >= Owner ? "Only an owner can do that." : need >= Editor ? "You need edit access." : "You don't have access.");
        return (f, rank);
    }

    private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        return await _db.Users.AsNoTracking().Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
    }

    private static WorkIqFileDto ToDto(WorkIqFileDb f, long userId, int rank = Owner, bool? starred = null, Dictionary<long, string>? names = null) => new()
    {
        Id = f.Id, ParentId = f.ParentId, Name = f.Name, Kind = f.Kind, Size = f.Size, Starred = starred ?? (f.OwnerUserId == userId && f.Starred),
        Trashed = f.TrashedAt != null, CreatedDate = f.CreatedDate, UpdatedDate = f.UpdatedDate, LastOpenedAt = f.LastOpenedAt,
        IsOwner = f.OwnerUserId == userId, OwnerId = f.OwnerUserId, Shared = f.PublicToken != null,
        Owner = f.OwnerUserId == userId ? "me" : names?.GetValueOrDefault(f.OwnerUserId) ?? "",
        Role = RoleName(rank),
        PublicToken = rank >= Owner ? f.PublicToken : null, PublicRole = f.PublicRole, Version = f.Version,
        TabOfId = f.TabOfId,
    };

    private async Task<List<WorkIqFileDto>> DtosAsync(long companyId, long userId, List<WorkIqFileDb> files, CancellationToken ct, int? inheritedRank = null)
    {
        var names = await NamesAsync(files.Select(f => f.OwnerUserId), ct);
        var ids = files.Select(f => f.Id).ToList();
        var shares = await _db.WorkIqShares.AsNoTracking().Where(x => x.TeamKey == null && x.UserId == userId && ids.Contains(x.FileId)).ToDictionaryAsync(x => x.FileId, ct);
        var teams = await TeamKeysAsync(companyId, userId);
        var teamRank = (await _db.WorkIqShares.AsNoTracking().Where(x => x.TeamKey != null && teams.Contains(x.TeamKey) && ids.Contains(x.FileId))
                .Select(x => new { x.FileId, x.Role }).ToListAsync(ct))
            .GroupBy(x => x.FileId).ToDictionary(g => g.Key, g => g.Max(x => Rank(x.Role)));
        var sharedWithPeople = (await _db.WorkIqShares.AsNoTracking().Where(x => ids.Contains(x.FileId) && x.Role != "").Select(x => x.FileId).Distinct().ToListAsync(ct)).ToHashSet();
        var mine = await _db.WorkIqUserFiles.AsNoTracking().Where(x => x.UserId == userId && ids.Contains(x.FileId)).ToDictionaryAsync(x => x.FileId, ct);
        var parentIds = files.Where(f => f.ParentId != null).Select(f => f.ParentId!.Value).Distinct().ToList();
        var parents = await _db.WorkIqFiles.AsNoTracking().Where(x => parentIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var labels = await (from fl in _db.WorkIqFileLabels.AsNoTracking()
                            join l in _db.WorkIqLabels.AsNoTracking() on fl.LabelId equals l.Id
                            where l.UserId == userId && ids.Contains(fl.FileId)
                            select new { fl.FileId, l.Id, l.Name, l.Color }).ToListAsync(ct);
        return files.Select(f =>
        {
            var direct = shares.GetValueOrDefault(f.Id);
            var rank = f.OwnerUserId == userId ? Owner : Math.Max(Math.Max(inheritedRank ?? 0, Rank(direct?.Role)), teamRank.GetValueOrDefault(f.Id));
            var dto = ToDto(f, userId, rank, f.OwnerUserId == userId ? f.Starred : direct?.Starred ?? false, names);
            dto.Shared |= sharedWithPeople.Contains(f.Id);
            var my = mine.GetValueOrDefault(f.Id);
            dto.MyOpenedAt = my?.OpenedAt; dto.MyEditedAt = my?.EditedAt;
            dto.IsNew = f.OwnerUserId != userId && my?.OpenedAt == null && f.Kind != "folder";
            dto.Location = f.ParentId == null ? (f.OwnerUserId == userId ? "My files" : "Shared with me")
                : parents.TryGetValue(f.ParentId.Value, out var par) ? par.Name : "Shared with me";
            dto.Labels = labels.Where(x => x.FileId == f.Id).Select(x => new LabelDto { Id = x.Id, Name = x.Name, Color = x.Color }).ToList();
            return dto;
        }).ToList();
    }

    /// <summary>view: files (a folder's children) | recent | starred | shared | trash; q searches names across what you can open.</summary>
    public async Task<List<WorkIqFileDto>> ListAsync(long companyId, long userId, string view, Guid? parentId, string? q, CancellationToken ct)
    {
        // a document's tabs belong to it and are never listed on their own
        var all = _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.TabOfId == null);
        var myTeams = await TeamKeysAsync(companyId, userId);
        var sharedIds = SharesFor(userId, myTeams).Where(s => s.CompanyId == companyId && s.Role != "").Select(s => s.FileId);
        var reachable = all.Where(x => x.OwnerUserId == userId || sharedIds.Contains(x.Id));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = LikePattern.Contains(q);
            var hits = await reachable.Where(x => x.TrashedAt == null && EF.Functions.ILike(x.Name, like, LikePattern.EscapeChar))
                .OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).Take(100).ToListAsync(ct);
            return await DtosAsync(companyId, userId, hits, ct);
        }
        switch (view ?? "files")
        {
            case "recent":
            {
                var mineIds = _db.WorkIqUserFiles.Where(u => u.UserId == userId);
                var recent = await (from f in reachable.Where(x => x.TrashedAt == null && x.Kind != "folder")
                                    join u in mineIds on f.Id equals u.FileId into us
                                    from u in us.DefaultIfEmpty()
                                    orderby (u != null && u.EditedAt > u.OpenedAt ? u.EditedAt : u != null ? u.OpenedAt : null) ?? f.UpdatedDate descending
                                    select f).Take(100).ToListAsync(ct);
                return await DtosAsync(companyId, userId, recent, ct);
            }
            case var v when v.StartsWith("label:") && long.TryParse(v[6..], out var labelId):
            {
                var inLabel = _db.WorkIqFileLabels.Where(x => x.LabelId == labelId && _db.WorkIqLabels.Any(l => l.Id == labelId && l.UserId == userId)).Select(x => x.FileId);
                var files = await all.Where(x => x.TrashedAt == null && inLabel.Contains(x.Id)).OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).ToListAsync(ct);
                var ok = new List<WorkIqFileDb>();
                foreach (var f in files) if (await RankOnAsync(companyId, userId, f, ct) > 0) ok.Add(f);
                return await DtosAsync(companyId, userId, ok, ct);
            }
            case "starred":
                var starredShares = _db.WorkIqShares.Where(s => s.TeamKey == null && s.UserId == userId && s.Starred).Select(s => s.FileId);
                var starred = await all.Where(x => x.TrashedAt == null && ((x.OwnerUserId == userId && x.Starred) || starredShares.Contains(x.Id)))
                    .OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).ToListAsync(ct);
                var visible = new List<WorkIqFileDb>();
                foreach (var f in starred) if (await RankOnAsync(companyId, userId, f, ct) > 0) visible.Add(f); // star kept, access may be gone
                return await DtosAsync(companyId, userId, visible, ct);
            case "shared":
                return await DtosAsync(companyId, userId, await all.Where(x => x.TrashedAt == null && x.OwnerUserId != userId && sharedIds.Contains(x.Id))
                    .OrderByDescending(x => x.UpdatedDate).ToListAsync(ct), ct);
            case "trash":
                return await DtosAsync(companyId, userId, await all.Where(x => x.OwnerUserId == userId && x.TrashedAt != null)
                    .OrderByDescending(x => x.TrashedAt).ToListAsync(ct), ct);
            default:
                if (parentId == null)
                    return await DtosAsync(companyId, userId, await all.Where(x => x.OwnerUserId == userId && x.ParentId == null && x.TrashedAt == null
                            && !_db.WorkIqDevices.Any(dv => dv.RootFolderId == x.Id && dv.RevokedAt == null))
                        .OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).ToListAsync(ct), ct);
                var (folder, rank) = await AccessAsync(companyId, userId, parentId.Value, Viewer, ct);
                if (folder.Kind != "folder") throw new WorkIqException(400, "Not a folder.");
                return await DtosAsync(companyId, userId, await all.Where(x => x.ParentId == folder.Id && x.TrashedAt == null)
                    .OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).ToListAsync(ct), ct, inheritedRank: rank);
        }
    }

    /// <summary>Breadcrumbs: from the top folder the caller can reach down to this one.</summary>
    public async Task<List<WorkIqFileDto>> PathAsync(long companyId, long userId, Guid? id, CancellationToken ct)
    {
        var path = new List<WorkIqFileDto>();
        while (id != null && path.Count < 32)
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
            if (f == null) break;
            var rank = await RankOnAsync(companyId, userId, f, ct);
            if (rank == 0) break; // above what was shared with the caller
            path.Insert(0, ToDto(f, userId, rank));
            id = f.ParentId;
        }
        return path;
    }

    /// <summary>
    /// The current version's location: the storage it was written to (a connection, or the server) resolved to the
    /// bucket / container path and a link to it in that cloud's console. Anyone who can open the file can see it.
    /// </summary>
    public async Task<WorkIqStorageLocationDto> StorageLocationAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        // where it's stored (bucket, prefix, console link) is for the file's owners, not everyone it's shared with
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        var key = string.IsNullOrWhiteSpace(f.StorageKey) ? WorkIqStorageKeys.For(companyId, f.Id, f.Version) : f.StorageKey;
        var here = await LocateAsync(companyId, f.StorageProvider ?? "local", key, ct);
        here.Version = f.Version;
        if (here.Kind == "local")
        {
            // local drive with a scheduled copy: the copy keeps the same key in the sync connection
            var row = await _db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
            if (row != null && Long(row.Settings, "syncConnectionId") is { } sync && f.SyncedVersion >= f.Version)
            {
                here.CloudCopy = await LocateAsync(companyId, $"conn:{sync}", key, ct);
                here.CloudCopy.Version = f.Version;
            }
        }
        return here;
    }

    private async Task<WorkIqStorageLocationDto> LocateAsync(long companyId, string provider, string key, CancellationToken ct)
    {
        if (!(provider.StartsWith("conn:") && long.TryParse(provider[5..], out var id)))
            return new WorkIqStorageLocationDto { Kind = "local", Label = "ValuePulse server", Path = key };
        var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (c == null) return new WorkIqStorageLocationDto { Kind = "unknown", Label = "Storage connection (removed)", Path = key };
        var r = c.Resource;
        var obj = WorkIqStorageKeys.NormalizePrefix(r?.Prefix) + key;
        var loc = new WorkIqStorageLocationDto { Kind = c.PlatformName ?? "", Connection = c.Name };
        switch (c.PlatformName)
        {
            case "gcs":
                loc.Label = "Google Cloud Storage";
                loc.Path = $"gs://{r?.Bucket}/{obj}";
                loc.Url = string.IsNullOrWhiteSpace(r?.Endpoint)
                    ? $"https://console.cloud.google.com/storage/browser/_details/{r?.Bucket}/{obj}" + (string.IsNullOrWhiteSpace(r?.Project) ? "" : $"?project={r!.Project}")
                    : null;
                break;
            case "s3":
                loc.Label = "Amazon S3";
                loc.Path = string.IsNullOrWhiteSpace(r?.Endpoint) ? $"s3://{r?.Bucket}/{obj}" : $"{r!.Endpoint!.TrimEnd('/')}/{r.Bucket}/{obj}";
                loc.Url = string.IsNullOrWhiteSpace(r?.Endpoint)
                    ? $"https://s3.console.aws.amazon.com/s3/object/{r?.Bucket}?region={r?.Region}&prefix={Uri.EscapeDataString(obj)}"
                    : null;
                break;
            case "adls":
                loc.Label = "Azure Data Lake Storage";
                loc.Path = $"abfss://{r?.Container}@{r?.Account}.dfs.core.windows.net/{obj}";
                // no link: the blob is private (its URL answers "access denied"), and the portal link needs the subscription
                break;
            default:
                loc.Label = c.PlatformName ?? "Storage";
                loc.Path = obj;
                break;
        }
        return loc;
    }

    public async Task<WorkIqFileDto> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Viewer, ct);
        var names = await NamesAsync(new[] { f.OwnerUserId }, ct);
        var share = await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.FileId == f.Id && x.TeamKey == null && x.UserId == userId, ct);
        var dto = ToDto(f, userId, rank, f.OwnerUserId == userId ? f.Starred : share?.Starred ?? false, names);
        dto.Shared |= await _db.WorkIqShares.AnyAsync(x => x.FileId == f.Id && x.Role != "", ct);
        return dto;
    }

    /// <summary>Folder to create in: null = my files; a folder needs edit access (the new item is owned by its creator).</summary>
    private async Task CheckFolderAsync(long companyId, long userId, Guid? parentId, CancellationToken ct)
    {
        if (parentId == null) return;
        var (p, _) = await AccessAsync(companyId, userId, parentId.Value, Editor, ct);
        if (p.Kind != "folder" || p.TrashedAt != null) throw new WorkIqException(400, "Not a folder.");
    }

    private static string CleanName(string? name)
    {
        var n = (name ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\' })) n = n.Replace(c, '-');
        if (n.Length == 0) throw new WorkIqException(400, "Name is required.");
        return n.Length > 255 ? n[..255] : n;
    }

    public async Task<WorkIqFileDto> CreateFolderAsync(long companyId, long userId, Guid? parentId, string name, CancellationToken ct)
    {
        await CheckFolderAsync(companyId, userId, parentId, ct);
        var f = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = companyId, OwnerUserId = userId, ParentId = parentId, Name = CleanName(name), Kind = "folder", UpdatedBy = userId };
        _db.WorkIqFiles.Add(f); await _db.SaveChangesAsync(ct);
        return ToDto(f, userId);
    }

    /// <summary>Uploads a file, or creates a new one from bytes (a blank template for New).</summary>
    /// <summary>
    /// The folder at this path in the person's My files ("CollabIQ" / "Recordings"), creating what's missing. Apps that
    /// save files (PulseIQ, CollabIQ) keep them in one main folder each, organized in subfolders.
    /// </summary>
    public async Task<Guid> FolderPathAsync(long companyId, long userId, IReadOnlyList<string> path, CancellationToken ct)
    {
        Guid? parent = null;
        foreach (var raw in path)
        {
            var name = CleanName(raw);
            var id = await _db.WorkIqFiles.Where(f => f.CompanyId == companyId && f.OwnerUserId == userId && f.ParentId == parent && f.Kind == "folder" && f.Name == name && f.TrashedAt == null)
                .OrderBy(f => f.CreatedDate).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
            parent = id ?? (await CreateFolderAsync(companyId, userId, parent, name, ct)).Id;
        }
        return parent ?? throw new WorkIqException(400, "A folder path is needed.");
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, bool> Organized = new();

    /// <summary>
    /// Documents, decks and workbooks PulseIQ made (their Creator property is "PulseIQ") that sit at the top of My
    /// files move into PulseIQ / Documents, Presentations or Spreadsheets. Once per person per server start; returns
    /// how many moved.
    /// </summary>
    public async Task<int> OrganizePulseIqAsync(long companyId, long userId, CancellationToken ct, bool force = false)
    {
        if (!force && !Organized.TryAdd(userId, true)) return 0;
        var roots = await _db.WorkIqFiles.Where(f => f.CompanyId == companyId && f.OwnerUserId == userId && f.ParentId == null && f.TrashedAt == null && f.StorageKey != null
                && (f.Kind == "document" || f.Kind == "presentation" || f.Kind == "spreadsheet")).ToListAsync(ct);
        var moved = 0;
        foreach (var f in roots)
        {
            string? creator = null;
            try
            {
                await using var content = await OpenForIndexAsync(f, ct);
                var ms = new MemoryStream();
                await content.CopyToAsync(ms, ct);
                ms.Position = 0;
                var ext = Path.GetExtension(f.Name).ToLowerInvariant();
                if (ext == ".docx") { using var d = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(ms, false); creator = d.PackageProperties.Creator; }
                else if (ext == ".pptx") { using var d = DocumentFormat.OpenXml.Packaging.PresentationDocument.Open(ms, false); creator = d.PackageProperties.Creator; }
                else if (ext == ".xlsx") { using var d = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(ms, false); creator = d.PackageProperties.Creator; }
            }
            catch { continue; }
            if (creator != "PulseIQ") continue;
            var sub = f.Kind == "document" ? "Documents" : f.Kind == "spreadsheet" ? "Spreadsheets" : "Presentations";
            f.ParentId = await FolderPathAsync(companyId, userId, new[] { "PulseIQ", sub }, ct);
            moved++;
        }
        if (moved > 0) await _db.SaveChangesAsync(ct);
        return moved;
    }

    /// <param name="maxBytes">a larger limit for callers that need one (meeting recordings); default MaxUploadBytes</param>
    public async Task<WorkIqFileDto> CreateFileAsync(long companyId, long userId, Guid? parentId, string name, Stream content, CancellationToken ct,
        long? maxBytes = null, string? contentType = null)
    {
        await CheckFolderAsync(companyId, userId, parentId, ct);
        name = CleanName(name);
        var f = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = companyId, OwnerUserId = userId, ParentId = parentId, Name = name, Kind = KindOf(name), ContentType = contentType ?? ContentTypeOf(name), UpdatedBy = userId };
        _db.WorkIqFiles.Add(f);
        await WriteAsync(f, content, ct, userId, maxBytes: maxBytes);
        await TouchAsync(f.Id, userId, true, true, ct);
        await _db.SaveChangesAsync(ct);
        await AuditIfDrawingAsync(f, userId, "drawing.create", ct);
        _indexer.Queue(f.Id);
        return ToDto(f, userId);
    }

    /// <summary>
    /// Who made this version, as object metadata in the bucket (keys are ids, so the bucket alone wouldn't say): the
    /// company, file, version, the person who wrote it, the file's owner and its name. The database stays the record;
    /// these labels make the bucket readable and auditable on its own.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> CreatorLabelsAsync(WorkIqFileDb f, int version, long? by, CancellationToken ct)
    {
        var ids = new[] { by ?? 0, f.OwnerUserId }.Where(x => x > 0).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        string Email(long? id) => people.FirstOrDefault(p => p.Id == id)?.Email ?? "";
        return new Dictionary<string, string>
        {
            ["valuepulse-company"] = f.CompanyId.ToString(),
            ["valuepulse-file"] = f.Id.ToString(),
            ["valuepulse-version"] = version.ToString(),
            ["valuepulse-file-name"] = f.Name,
            ["valuepulse-owner-id"] = f.OwnerUserId.ToString(),
            ["valuepulse-owner-email"] = Email(f.OwnerUserId),
            ["valuepulse-created-by-id"] = by?.ToString() ?? "public-link",
            ["valuepulse-created-by-email"] = by == null ? "" : Email(by),
        };
    }

    /// <param name="ownKey">
    /// Store the bytes under a key no other save can write to. Without it, two saves from the same version share a key
    /// and the one the database refuses can replace the bytes of the one it accepted.
    /// </param>
    private async Task WriteAsync(WorkIqFileDb f, Stream content, CancellationToken ct, long? by = null, string note = "saved", long? maxBytes = null,
        bool ownKey = false)
    {
        var buffered = new MemoryStream();
        await CopyLimitedAsync(content, buffered, ct, maxBytes ?? MaxUploadBytes);
        buffered = await KeepLinkedRangesAsync(f, buffered);
        buffered.Position = 0;
        var store = await StoreAsync(f.CompanyId, null, ct);
        try
        {
            var version = f.Version + 1;
            var key = WorkIqStorageKeys.For(f.CompanyId, f.Id, version) + (ownKey ? $"-{Guid.NewGuid():N}" : "");
            await store.PutAsync(key, buffered, f.ContentType, await CreatorLabelsAsync(f, version, by, ct), ct);
            f.Version = version; f.StorageKey = key; f.StorageProvider = store.Provider; f.Size = buffered.Length; f.UpdatedDate = DateTime.UtcNow;
            _db.WorkIqFileVersions.Add(new WorkIqFileVersionDb
            {
                FileId = f.Id, Version = version, Size = buffered.Length, StorageKey = key, StorageProvider = store.Provider,
                CreatedBy = by, Note = version == 1 ? "created" : note,
            });
        }
        finally { (store as IDisposable)?.Dispose(); }
    }

    /// <summary>
    /// A spreadsheet with linked ranges keeps their stored values whatever the browser sent: a cell typed over, cleared or
    /// given a formula inside a linked range is written back from the link's stored rows (<see cref="SheetLinkSaveGuard"/>).
    /// Files without links, and every other kind of file, are saved as sent.
    /// </summary>
    private async Task<MemoryStream> KeepLinkedRangesAsync(WorkIqFileDb f, MemoryStream buffered)
    {
        if (!f.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || f.Kind == "folder") return buffered;
        if (_services?.GetService(typeof(ValuePulse.Backend.Repository.Graph.ArangoGraphService)) is not ValuePulse.Backend.Repository.Graph.ArangoGraphService arango)
            return buffered;
        List<(SheetLinkDoc Link, SheetLinkDataDoc? Data)> links;
        try { links = await SheetLinkService.WithDataAsync(arango, f.CompanyId, f.Id); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // the link store is down: links can't be read (or refreshed) either; the save goes through as sent
            (_services?.GetService(typeof(ILogger<WorkIqService>)) as ILogger)?.LogWarning("Linked ranges of {File} not checked on save: {Message}", f.Id, ex.Message);
            return buffered;
        }
        if (links.Count == 0) return buffered;
        var restored = SheetLinkSaveGuard.Restore(buffered.ToArray(), links, out var cells);
        if (cells == 0) return buffered;
        (_services?.GetService(typeof(ILogger<WorkIqService>)) as ILogger)?.LogInformation("Linked ranges of {File}: {Cells} cells restored from the stored values on save", f.Id, cells);
        return new MemoryStream(restored);
    }

    private static async Task CopyLimitedAsync(Stream from, Stream to, CancellationToken ct, long max = MaxUploadBytes)
    {
        var buf = new byte[81920]; long total = 0; int n;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > max) throw new WorkIqException(413, $"Files are limited to {max / 1024 / 1024} MB.");
            await to.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    private async Task TouchAsync(Guid fileId, long userId, bool opened, bool edited, CancellationToken ct)
    {
        var row = await _db.WorkIqUserFiles.FirstOrDefaultAsync(x => x.FileId == fileId && x.UserId == userId, ct);
        if (row == null) { row = new WorkIqUserFileDb { FileId = fileId, UserId = userId }; _db.WorkIqUserFiles.Add(row); }
        if (opened) row.OpenedAt = DateTime.UtcNow;
        if (edited) row.EditedAt = DateTime.UtcNow;
    }

    /// <param name="markOpened">False for a list thumbnail: showing a folder must not count as opening each video.</param>
    public virtual async Task<(Stream Content, string Name, string ContentType)> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct, bool markOpened = true)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        if (markOpened)
        {
            f.LastOpenedAt = DateTime.UtcNow;
            await TouchAsync(f.Id, userId, true, false, ct);
            await _db.SaveChangesAsync(ct);
        }
        return await OpenAsync(f, ct);
    }

    public Task<List<Guid>> FileIdsAsync(long companyId, CancellationToken ct) =>
        _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.Kind != "folder" && x.TrashedAt == null).Select(x => x.Id).ToListAsync(ct);

    /// <summary>For the search indexer (no person: the caller already holds the record).</summary>
    internal async Task<Stream> OpenForIndexAsync(WorkIqFileDb f, CancellationToken ct) => (await OpenAsync(f, ct)).Item1;

    /// <summary>Which of these files the person can open (search results are filtered by this). Trashed files never show.</summary>
    public async Task<HashSet<Guid>> VisibleAsync(long companyId, long userId, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var ok = new HashSet<Guid>();
        foreach (var id in ids.Distinct())
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
            if (f == null || f.TrashedAt != null) continue;
            // a file in a trashed folder is hidden too
            var p = f.ParentId; var hidden = false;
            for (var d = 0; p != null && d < 32; d++)
            {
                var parent = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p, ct);
                if (parent == null || parent.TrashedAt != null) { hidden = parent != null; break; }
                p = parent.ParentId;
            }
            if (!hidden && await RankOnAsync(companyId, userId, f, ct) > 0) ok.Add(id);
        }
        return ok;
    }

    private async Task<(Stream, string, string)> OpenAsync(WorkIqFileDb f, CancellationToken ct)
    {
        if (f.Kind == "folder" || f.StorageKey == null) throw new WorkIqException(400, "Not a file.");
        var store = await StoreAsync(f.CompanyId, f.StorageProvider, ct);
        return (await store.OpenSeekableAsync(f.StorageKey, ct), f.Name, f.ContentType ?? ContentTypeOf(f.Name));
    }

    /// <summary>
    /// Saves new content as a new version (earlier versions stay in the store). Commenters can save too, because the
    /// editors keep comments inside the file, but only comments: the file's content must stay the same.
    /// </summary>
    /// <param name="expectedVersion">
    /// The version the new content was made from: 409 and no change when the file has moved on, also when another save
    /// commits while this one is under way (one row per file and version is allowed). Null saves over whatever is there.
    /// </param>
    public async Task<WorkIqFileDto> SaveContentAsync(long companyId, long userId, Guid id, Stream content, CancellationToken ct,
        int? expectedVersion = null)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Commenter, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Not a file.");
        var drawing = f.Kind == WorkIqDrawingFile.Kind;   // drawings check the version inside their write lock
        if (!drawing && expectedVersion != null && f.Version != expectedVersion) throw new WorkIqException(409, "The file changed.");
        if (rank < Editor)
        {
            var name = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            content = await CommentsOnlyAsync(f, content, ct, name ?? "");
            if (drawing) expectedVersion ??= f.Version;   // compared against this version, so it may only replace this one
        }
        // comments typed in the editors' own comment boxes: @mentions there email people too (after the save)
        byte[]? before = null, after = null;
        if (Path.GetExtension(f.Name).ToLowerInvariant() is ".docx" or ".xlsx" or ".pptx" or ".pdf")
        {
            var buf = new MemoryStream();
            await CopyLimitedAsync(content, buf, ct);
            after = buf.ToArray();
            content = new MemoryStream(after);
            try
            {
                var (old, _, _) = await OpenAsync(f, ct);
                await using (old) { var m = new MemoryStream(); await old.CopyToAsync(m, ct); before = m.ToArray(); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { before = null; }
        }
        if (drawing)
        {
            await SaveVersionAsync(f, content, expectedVersion, async body =>
            {
                // a key of its own: a writer on another server working from the same version can't overwrite these bytes
                await WriteAsync(f, body, ct, userId, ownKey: true); f.UpdatedBy = userId;
                await TouchAsync(f.Id, userId, false, true, ct);
                await _db.SaveChangesAsync(ct);
            }, ct);
            await AuditIfDrawingAsync(f, userId, "drawing.edit", ct);
        }
        else
        {
            await WriteAsync(f, content, ct, userId, ownKey: expectedVersion != null); f.UpdatedBy = userId;
            var key = f.StorageKey!;
            await TouchAsync(f.Id, userId, false, true, ct);
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException) when (expectedVersion != null)
            {
                _db.ChangeTracker.Clear(); // nothing of the refused save may go out with a later one (the audit entry)
                var now = await _db.WorkIqFiles.AsNoTracking().Where(x => x.Id == id).Select(x => x.Version).FirstAsync(ct);
                if (now == expectedVersion) throw;
                await DropUnusedAsync(companyId, f.StorageProvider, key, ct);
                throw new WorkIqException(409, "The file changed.");
            }
            if (after != null) WorkIqMentionScan.Queue(_services, companyId, userId, f.Id, f.Name, before, after, Log);
        }
        _indexer.Queue(f.Id);
        return ToDto(f, userId, rank, names: await NamesAsync(new[] { f.OwnerUserId }, ct));   // keeps "Owner: …" in the editor after a save
    }

    /// <summary>Removes the bytes of a refused save. Best effort, and never a key that a saved version points to.</summary>
    private async Task DropUnusedAsync(long companyId, string? provider, string key, CancellationToken ct)
    {
        if (await _db.WorkIqFileVersions.AnyAsync(v => v.StorageKey == key, ct)) return;
        try
        {
            var store = await StoreAsync(companyId, provider, ct);
            try { await store.DeleteAsync(key, ct); }
            finally { (store as IDisposable)?.Dispose(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { } // an unused object is harmless; the 409 matters
    }

    /// <summary>The stored bytes of a file the person can comment on (the Comments panel reads in-file comments).</summary>
    public async Task<(WorkIqFileDb File, byte[] Bytes)> BytesForCommentsAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Commenter, ct);
        if (f.Kind == "folder" || f.StorageKey == null) return (f, Array.Empty<byte>());
        var (stream, _, _) = await OpenAsync(f, ct);
        await using (stream) { using var ms = new MemoryStream(); await stream.CopyToAsync(ms, ct); return (f, ms.ToArray()); }
    }

    /// <summary>Adds one comment (commenters and up) by writing it into the stored file: nothing else changes, and the
    /// result goes through the same commenter guard as any save. Saved as a new version by the commenter.</summary>
    public async Task<WorkIqFileDto> AddCommentAsync(long companyId, long userId, Guid id, string text, WorkIqCommentAnchor at, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Commenter, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Not a file.");
        var name = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstAsync(ct);
        byte[] current;
        var (stream, _, _) = await OpenAsync(f, ct);
        await using (stream) { using var ms = new MemoryStream(); await stream.CopyToAsync(ms, ct); current = ms.ToArray(); }
        var next = WorkIqCommentWriter.Add(f.Name, current, name, text, at);
        return await SaveContentAsync(companyId, userId, id, new MemoryStream(next), ct);
    }

    public async Task<WorkIqFileDto> UpdateAsync(long companyId, long userId, Guid id, string? name, bool? starred, bool? trashed,
        bool moveSet, Guid? parentId, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Viewer, ct);
        string? notice = null;
        if (name != null)
        {
            if (rank < Editor) throw new WorkIqException(403, "You need edit access.");
            var n = CleanName(name);
            // keep the extension: it decides which editor opens the file
            if (f.Kind != "folder" && Path.GetExtension(n) == "" && Path.GetExtension(f.Name) != "") n += Path.GetExtension(f.Name);
            f.Name = n;
            // the extension also decides the type and the download's content type; drawings keep theirs
            // (a plain file renamed to the drawing extension is not turned into a drawing: it has no drawing content)
            if (f.Kind != "folder" && f.Kind != WorkIqDrawingFile.Kind && KindOf(n) != WorkIqDrawingFile.Kind) { f.Kind = KindOf(n); f.ContentType = ContentTypeOf(n); }
        }
        if (starred != null)
        {
            if (f.OwnerUserId == userId) f.Starred = starred.Value;
            else
            {
                // a person's own star: kept on their share row; when access comes through a folder the row holds
                // only the star (role "" grants nothing, so unsharing the folder still removes access)
                var share = await _db.WorkIqShares.FirstOrDefaultAsync(x => x.FileId == f.Id && x.TeamKey == null && x.UserId == userId, ct);
                if (share == null)
                {
                    share = new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = companyId, FileId = f.Id, UserId = userId, Role = "", CreatedBy = userId };
                    _db.WorkIqShares.Add(share);
                }
                share.Starred = starred.Value;
            }
        }
        if (trashed != null)
        {
            if (rank < Owner) throw new WorkIqException(403, "Only an owner can move it to trash.");
            f.TrashedAt = trashed.Value ? DateTime.UtcNow : null;
            // a file restored while its folder is still in the trash would be listed nowhere: put it in My files and say so
            if (!trashed.Value && !moveSet && f.Kind != "folder" && f.ParentId != null && await InTrashAsync(f, ct))
            {
                f.ParentId = null;
                notice = "Restored to My files because its folder is still in the trash. Restoring the folder will not bring it back there.";
            }
        }
        if (moveSet)
        {
            if (rank < Owner) throw new WorkIqException(403, "Only an owner can move it.");
            await CheckFolderAsync(companyId, userId, parentId, ct);
            for (var p = parentId; p != null;)
            {
                if (p == f.Id) throw new WorkIqException(400, "A folder can't move into itself.");
                p = (await _db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == p.Value, ct)).ParentId;
            }
            f.ParentId = parentId;
        }
        if (name != null || trashed != null || moveSet) { f.UpdatedDate = DateTime.UtcNow; f.UpdatedBy = userId; }
        await _db.SaveChangesAsync(ct);
        if (name != null) await AuditIfDrawingAsync(f, userId, "drawing.rename", ct);
        if (trashed != null) await AuditIfDrawingAsync(f, userId, trashed.Value ? "drawing.trash" : "drawing.restore", ct);
        // search follows the name and trash state (a trashed folder's files drop out through the trash check at search time)
        if (f.Kind != "folder" && (name != null || trashed != null)) _indexer.Queue(f.Id);
        var updated = await GetAsync(companyId, userId, f.Id, ct);
        updated.Notice = notice;
        return updated;
    }

    /// <summary>A copy owned by the caller: beside the original when they can add files there, else in their files.</summary>
    public async Task<WorkIqFileDto> DuplicateAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Folders can't be duplicated yet.");
        Guid? target = null;
        if (f.ParentId != null)
            try { await CheckFolderAsync(companyId, userId, f.ParentId, ct); target = f.ParentId; } catch (WorkIqException) { }
        var (content, _, _) = await OpenAsync(f, ct);
        await using (content)
        {
            var name = $"{Path.GetFileNameWithoutExtension(f.Name)} (copy){Path.GetExtension(f.Name)}";
            var copy = await CreateFileAsync(companyId, userId, target, name, content, ct);
            await CopyTabsAsync(f, copy.Id, userId, ct);
            return copy;
        }
    }

    /// <summary>Deletes forever (from Trash): the record, its shares and every stored version; a folder takes its contents.</summary>
    public async Task DeleteForeverAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        await AccessAsync(companyId, userId, id, Owner, ct);
        // read fresh rows (not tracked copies): a save from another request may have added versions since
        var root = await _db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        if (root.TrashedAt == null) throw new WorkIqException(409, "Move it to the trash first.");
        var all = new List<WorkIqFileDb> { root };
        for (var i = 0; i < all.Count; i++)
            if (all[i].Kind == "folder" || all[i].Kind == "document")
                // a folder's contents; a document's tabs (their own files)
                all.AddRange(await _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.ParentId == all[i].Id &&
                                                                              (all[i].Kind == "folder" || x.TabOfId == all[i].Id)).ToListAsync(ct));
        if (all.Any(x => x.OwnerUserId != userId))
            throw new WorkIqException(409, "This folder holds files other people own. They can delete their own files, or move them out first.");
        foreach (var f in all.Where(x => x.StorageKey != null))
        {
            // the key each version row holds; the plain key only for versions saved before history had rows
            var rows = await _db.WorkIqFileVersions.AsNoTracking().Where(v => v.FileId == f.Id).Select(v => new { v.Version, v.StorageKey }).ToListAsync(ct);
            var keys = Enumerable.Range(1, f.Version)
                .Select(v => rows.FirstOrDefault(r => r.Version == v)?.StorageKey ?? WorkIqStorageKeys.For(companyId, f.Id, v));
            var store = await StoreAsync(companyId, f.StorageProvider, ct);
            try { foreach (var key in keys) await store.DeleteAsync(key, ct); }
            finally { (store as IDisposable)?.Dispose(); }
        }
        var ids = all.Select(x => x.Id).ToList();
        foreach (var gone in ids) _indexer.QueueRemove(gone);
        await _db.WorkIqShares.Where(x => ids.Contains(x.FileId)).ExecuteDeleteAsync(ct);
        await _db.WorkIqFiles.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct);
        foreach (var tracked in _db.ChangeTracker.Entries<WorkIqFileDb>().Where(e => ids.Contains(e.Entity.Id)).ToList()) tracked.State = EntityState.Detached;
        foreach (var f in all) await AuditIfDrawingAsync(f, userId, "drawing.delete", ct);
    }

    // ---------------- home, counts, labels ----------------

    public sealed class HomeDto
    {
        public List<WorkIqFileDto> Folders { get; set; } = new();
        public List<HomeFileDto> Files { get; set; } = new();
    }
    public sealed class HomeFileDto { public WorkIqFileDto File { get; set; } = null!; public string Reason { get; set; } = ""; public DateTime? At { get; set; } }

    /// <summary>
    /// Home (like "Welcome to Drive"): suggested folders (the ones you work in and the ones shared with you) and suggested
    /// files, each with a reason: shared with you (new), you edited, you opened, recently changed.
    /// </summary>
    public async Task<HomeDto> HomeAsync(long companyId, long userId, CancellationToken ct)
    {
        var all = _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.TrashedAt == null && x.TabOfId == null);
        var myTeams = await TeamKeysAsync(companyId, userId);
        var sharedIds = SharesFor(userId, myTeams).Where(s => s.CompanyId == companyId && s.Role != "").Select(s => s.FileId);
        var reachable = all.Where(x => x.OwnerUserId == userId || sharedIds.Contains(x.Id));
        var files = await reachable.Where(x => x.Kind != "folder").ToListAsync(ct);
        var mine = await _db.WorkIqUserFiles.AsNoTracking().Where(x => x.UserId == userId).ToDictionaryAsync(x => x.FileId, ct);
        var shareRows = (await SharesFor(userId, myTeams).AsNoTracking().Where(s => s.Role != "").ToListAsync(ct))
            .GroupBy(s => s.FileId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.CreatedDate).First());
        var scored = files.Select(f =>
        {
            var my = mine.GetValueOrDefault(f.Id);
            var shared = shareRows.GetValueOrDefault(f.Id);
            if (f.OwnerUserId != userId && my?.OpenedAt == null && shared != null) return (f, "shared", shared.CreatedDate);
            if (my?.EditedAt != null && (my.OpenedAt == null || my.EditedAt >= my.OpenedAt)) return (f, "edited", my.EditedAt.Value);
            if (my?.OpenedAt != null) return (f, "opened", my.OpenedAt.Value);
            return (f, "changed", f.UpdatedDate);
        }).OrderByDescending(x => x.Item2 == "shared").ThenByDescending(x => x.Item3).Take(20).ToList();
        var dtos = await DtosAsync(companyId, userId, scored.Select(x => x.f).ToList(), ct);
        var home = new HomeDto();
        for (var i = 0; i < scored.Count; i++) home.Files.Add(new HomeFileDto { File = dtos[i], Reason = scored[i].Item2, At = scored[i].Item3 });
        // folders: shared with me first, then the folders of my recent files, then my newest folders
        var recentParents = scored.Where(x => x.f.ParentId != null).Select(x => x.f.ParentId!.Value).Distinct().ToList();
        var folders = await reachable.Where(x => x.Kind == "folder").ToListAsync(ct);
        var parentsOfRecent = await all.Where(x => recentParents.Contains(x.Id)).ToListAsync(ct);
        var pick = folders.Where(x => x.OwnerUserId != userId)
            .Concat(parentsOfRecent)
            .Concat(folders.OrderByDescending(x => x.UpdatedDate))
            .GroupBy(x => x.Id).Select(g => g.First()).Take(6).ToList();
        var visible = new List<WorkIqFileDb>();
        foreach (var f in pick) if (await RankOnAsync(companyId, userId, f, ct) > 0) visible.Add(f);
        home.Folders = await DtosAsync(companyId, userId, visible, ct);
        return home;
    }

    public sealed class CountsDto
    {
        public int SharedNew { get; set; }
        public Dictionary<string, int> NewByKind { get; set; } = new();
        public int Starred { get; set; }
        public int Trash { get; set; }
        public long StorageUsed { get; set; }
        public long CompanyStorageUsed { get; set; }
        public List<LabelDto> Labels { get; set; } = new();
    }

    /// <summary>Numbers for the rail (Gmail style) and the storage meter.</summary>
    public async Task<CountsDto> CountsAsync(long companyId, long userId, CancellationToken ct)
    {
        // a document's tabs belong to it and are never listed on their own
        var all = _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.TabOfId == null);
        var myTeams = await TeamKeysAsync(companyId, userId);
        var sharedIds = SharesFor(userId, myTeams).Where(s => s.CompanyId == companyId && s.Role != "").Select(s => s.FileId);
        var opened = _db.WorkIqUserFiles.Where(u => u.UserId == userId && u.OpenedAt != null).Select(u => u.FileId);
        var newOnes = await all.Where(x => x.TrashedAt == null && x.Kind != "folder" && x.OwnerUserId != userId && sharedIds.Contains(x.Id) && !opened.Contains(x.Id))
            .GroupBy(x => x.Kind).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var labels = await _db.WorkIqLabels.AsNoTracking().Where(l => l.CompanyId == companyId && l.UserId == userId).OrderBy(l => l.Name)
            .Select(l => new LabelDto { Id = l.Id, Name = l.Name, Color = l.Color, Count = _db.WorkIqFileLabels.Count(fl => fl.LabelId == l.Id) }).ToListAsync(ct);
        return new CountsDto
        {
            SharedNew = newOnes.Sum(x => x.N),
            NewByKind = newOnes.ToDictionary(x => x.Key, x => x.N),
            Starred = await all.CountAsync(x => x.OwnerUserId == userId && x.Starred && x.TrashedAt == null, ct),
            Trash = await all.CountAsync(x => x.OwnerUserId == userId && x.TrashedAt != null, ct),
            StorageUsed = await _db.WorkIqFileVersions.Where(v => v.File!.CompanyId == companyId && v.File.OwnerUserId == userId).SumAsync(v => (long?)v.Size, ct)
                          ?? await all.Where(x => x.OwnerUserId == userId).SumAsync(x => (long?)x.Size, ct) ?? 0,
            CompanyStorageUsed = await all.SumAsync(x => (long?)x.Size, ct) ?? 0,
            Labels = labels,
        };
    }

    public async Task<LabelDto> SaveLabelAsync(long companyId, long userId, long? id, string name, string? color, CancellationToken ct)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new WorkIqException(400, "Name the label.");
        var l = id == null ? null : await _db.WorkIqLabels.FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (id != null && l == null) throw new WorkIqException(404, "Label not found.");
        if (l == null) { l = new WorkIqLabelDb { CompanyId = companyId, UserId = userId }; _db.WorkIqLabels.Add(l); }
        l.Name = name.Length > 80 ? name[..80] : name;
        if (!string.IsNullOrWhiteSpace(color) && System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$")) l.Color = color;
        await _db.SaveChangesAsync(ct);
        return new LabelDto { Id = l.Id, Name = l.Name, Color = l.Color };
    }

    public async Task DeleteLabelAsync(long userId, long id, CancellationToken ct) =>
        await _db.WorkIqLabels.Where(x => x.Id == id && x.UserId == userId).ExecuteDeleteAsync(ct);

    /// <summary>Puts a file under one of your labels, or takes it off (labels are personal; anyone who can open the file can label it).</summary>
    public async Task<WorkIqFileDto> SetLabelAsync(long companyId, long userId, Guid id, long labelId, bool on, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        if (!await _db.WorkIqLabels.AnyAsync(x => x.Id == labelId && x.UserId == userId, ct)) throw new WorkIqException(404, "Label not found.");
        var row = await _db.WorkIqFileLabels.FirstOrDefaultAsync(x => x.LabelId == labelId && x.FileId == f.Id, ct);
        if (on && row == null) _db.WorkIqFileLabels.Add(new WorkIqFileLabelDb { LabelId = labelId, FileId = f.Id });
        if (!on && row != null) _db.WorkIqFileLabels.Remove(row);
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(companyId, userId, new List<WorkIqFileDb> { f }, ct))[0];
    }

    // ---------------- version history ----------------

    public sealed class VersionDto
    {
        public int Version { get; set; }
        public long Size { get; set; }
        public DateTime CreatedDate { get; set; }
        public string By { get; set; } = "";
        public string? Note { get; set; }
        public bool Current { get; set; }
    }

    /// <summary>Every saved version, newest first (files saved before history was kept show their known versions only).</summary>
    public async Task<List<VersionDto>> VersionsAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Editor, ct);
        var rows = await _db.WorkIqFileVersions.AsNoTracking().Where(v => v.FileId == f.Id).OrderByDescending(v => v.Version).ToListAsync(ct);
        var names = await NamesAsync(rows.Where(r => r.CreatedBy != null).Select(r => r.CreatedBy!.Value), ct);
        var list = rows.Select(r => new VersionDto
        {
            Version = r.Version, Size = r.Size, CreatedDate = r.CreatedDate, Note = r.Note, Current = r.Version == f.Version,
            By = r.CreatedBy == null ? "Link editor" : r.CreatedBy == userId ? "me" : names.GetValueOrDefault(r.CreatedBy.Value, ""),
        }).ToList();
        if (list.All(v => v.Version != f.Version))
            list.Insert(0, new VersionDto { Version = f.Version, Size = f.Size, CreatedDate = f.UpdatedDate, Current = true, Note = "saved" });
        // versions saved before history was kept: still in storage under their versioned key, details unknown
        for (var v = f.Version - 1; v >= 1; v--)
            if (list.All(x => x.Version != v))
                list.Add(new VersionDto { Version = v, CreatedDate = f.CreatedDate, Note = "saved before history" });
        return list.OrderByDescending(x => x.Version).ToList();
    }

    private async Task<(Stream, WorkIqFileDb)> VersionStreamAsync(long companyId, long userId, Guid id, int version, int need, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, need, ct);
        if (version < 1 || version > f.Version) throw new WorkIqException(404, "Version not found.");
        var row = await _db.WorkIqFileVersions.AsNoTracking().FirstOrDefaultAsync(v => v.FileId == f.Id && v.Version == version, ct);
        var store = await StoreAsync(companyId, row?.StorageProvider ?? f.StorageProvider, ct);
        try { return (await store.GetAsync(row?.StorageKey ?? WorkIqStorageKeys.For(companyId, f.Id, version), ct), f); }
        catch (Exception) { throw new WorkIqException(404, "That version is no longer in storage."); }
    }

    public async Task<(Stream Content, string Name, string ContentType)> ReadVersionAsync(long companyId, long userId, Guid id, int version, CancellationToken ct)
    {
        var (s, f) = await VersionStreamAsync(companyId, userId, id, version, Editor, ct);
        var ext = Path.GetExtension(f.Name);
        return (s, $"{Path.GetFileNameWithoutExtension(f.Name)} (version {version}){ext}", f.ContentType ?? ContentTypeOf(f.Name));
    }

    /// <summary>Restores an earlier version as a new version (nothing is lost; history keeps every version).</summary>
    public async Task<WorkIqFileDto> RestoreVersionAsync(long companyId, long userId, Guid id, int version, CancellationToken ct)
    {
        var (s, _) = await VersionStreamAsync(companyId, userId, id, version, Editor, ct);
        var (f, rank) = await AccessAsync(companyId, userId, id, Editor, ct);
        await using (s) await SaveVersionAsync(f, s, null, async body =>
        {
            await WriteAsync(f, body, ct, userId, $"restored v{version}");
            f.UpdatedBy = userId;
            await _db.SaveChangesAsync(ct);
        }, ct);
        await AuditIfDrawingAsync(f, userId, "drawing.edit", ct);
        _indexer.Queue(f.Id);
        return ToDto(f, userId, rank);
    }

    /// <summary>Polish this document (Word): restyled in place, saved as a new version.</summary>
    public async Task<WorkIqFileDto> PolishAsync(long companyId, long userId, Guid id, string? palette, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Editor, ct);
        if (!f.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) throw new WorkIqException(400, "Polishing on the server is for Word files; sheets and decks are polished in the editor.");
        byte[] input;
        await using (var s = (await OpenAsync(f, ct)).Item1) { using var ms = new MemoryStream(); await s.CopyToAsync(ms, ct); input = ms.ToArray(); }
        byte[] output;
        try { output = WorkIqPolisher.PolishDocx(input, palette ?? "", Path.GetFileNameWithoutExtension(f.Name)); }
        catch (Exception ex) { throw new WorkIqException(400, "This document could not be polished: " + Short(ex)); }
        await WriteAsync(f, new MemoryStream(output), ct, userId, "polished");
        f.UpdatedBy = userId;
        await _db.SaveChangesAsync(ct);
        _indexer.Queue(f.Id);
        return ToDto(f, userId, rank);
    }

    // ---------------- sharing with people ----------------

    public sealed class PersonDto { public long Id { get; set; } public string Name { get; set; } = ""; public string Email { get; set; } = ""; public string? Image { get; set; } }
    public sealed class AccessEntryDto
    {
        public long UserId { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public string? Image { get; set; }
        public string Role { get; set; } = "";
        /// <summary>Where the access comes from: "owner", "direct", or the folder it was shared through.</summary>
        /// <summary>A team share: the team's key (UserId is 0), and how many people are in it.</summary>
        public string? TeamKey { get; set; }
        public int Members { get; set; }
        public string Via { get; set; } = "direct";
    }

    /// <summary>People in the company to share with (active users, excluding the caller).</summary>
    public async Task<List<PersonDto>> PeopleAsync(long companyId, long userId, string? q, CancellationToken ct)
    {
        // the ValuePulse support account is never offered (sharing, "@" mentions); of the integrations only AI agents are
        var agents = await _db.AgentProfiles.AsNoTracking().Where(a => a.CompanyId == companyId && a.Enabled).Select(a => a.UserId).ToListAsync(ct);
        var users = _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && (u.Kind != "service" || agents.Contains(u.Id)) && u.Kind != "support" && u.Id != userId && u.Status == "active");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = LikePattern.Contains(q);
            users = users.Where(u => EF.Functions.ILike(u.Name, like, LikePattern.EscapeChar) || EF.Functions.ILike(u.Email, like, LikePattern.EscapeChar));
        }
        return await users.OrderBy(u => u.Name).Take(20).Select(u => new PersonDto { Id = u.Id, Name = u.Name, Email = u.Email, Image = u.Image }).ToListAsync(ct);
    }

    /// <summary>Who has access: the owner, people it was shared with, and people with access through a folder above it.</summary>
    public async Task<List<AccessEntryDto>> AccessListAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        var entries = new Dictionary<long, AccessEntryDto>();
        var teamEntries = new Dictionary<string, AccessEntryDto>();
        var node = f;
        for (var depth = 0; node != null && depth < 32; depth++)
        {
            var via = node.Id == f.Id ? "direct" : node.Name;
            if (!entries.ContainsKey(node.OwnerUserId) && node.Id == f.Id) entries[node.OwnerUserId] = new AccessEntryDto { UserId = node.OwnerUserId, Role = "owner", Via = "owner" };
            foreach (var s in await _db.WorkIqShares.AsNoTracking().Where(x => x.FileId == node.Id && x.Role != "").ToListAsync(ct))
            {
                if (s.TeamKey != null)
                {
                    if (!teamEntries.TryGetValue(s.TeamKey, out var t) || Rank(s.Role) > Rank(t.Role))
                        teamEntries[s.TeamKey] = new AccessEntryDto { TeamKey = s.TeamKey, Role = s.Role, Via = via };
                    continue;
                }
                if (!entries.TryGetValue(s.UserId, out var e) || Rank(s.Role) > Rank(e.Role))
                    entries[s.UserId] = new AccessEntryDto { UserId = s.UserId, Role = s.Role, Via = via };
            }
            node = node.ParentId == null ? null : await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == node.ParentId, ct);
        }
        var users = await _db.Users.AsNoTracking().Where(u => entries.Keys.Contains(u.Id)).ToListAsync(ct);
        foreach (var u in users) { var e = entries[u.Id]; e.Name = u.Name; e.Email = u.Email; e.Image = u.Image; }
        if (teamEntries.Count > 0)
        {
            var teams = await TeamsAsync(companyId, ct);
            foreach (var (key, e) in teamEntries)
            {
                var t = teams.FirstOrDefault(x => x.Key == key);
                e.Name = t?.Name ?? "Removed team"; e.Members = t?.Members ?? 0; e.Email = "";
            }
        }
        return entries.Values.OrderBy(e => e.Via != "owner").ThenByDescending(e => Rank(e.Role)).ThenBy(e => e.Name)
            .Concat(teamEntries.Values.OrderBy(e => e.Name)).ToList();
    }

    public sealed class TeamDto { public string Key { get; set; } = ""; public string Name { get; set; } = ""; public int Members { get; set; } public bool Everyone { get; set; } }

    /// <summary>The company's teams (Access Management) to share with, with head counts (sub-teams included; Everyone = all active people).</summary>
    public async Task<List<TeamDto>> TeamsAsync(long companyId, CancellationToken ct)
    {
        var svc = _services?.GetService<ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService>();
        if (svc == null) return new List<TeamDto>();
        var teams = await svc.ListAsync(companyId);
        var people = await _db.Users.AsNoTracking().CountAsync(u => u.CompanyId == companyId && u.Kind != "service", ct);
        return teams.Select(t => new TeamDto
        {
            Key = t.Key, Name = t.Name, Everyone = t.Everyone,
            Members = t.Everyone ? people
                : t.Members.Select(m => m.UserId).Concat(ValuePulse.Backend.API.Services.ResourceGrants.AccessTeamService.Descendants(t.Key, teams).SelectMany(d => d.Members.Select(m => m.UserId))).Distinct().Count(),
        }).OrderByDescending(t => t.Everyone).ThenBy(t => t.Name).ToList();
    }

    /// <summary>
    /// The role of the share stored on this file itself for one person or one team (not inherited from a folder),
    /// or null when there is none. Used to see whether an approved change is already in place.
    /// </summary>
    public async Task<string?> DirectShareRoleAsync(long companyId, Guid fileId, long? personId, string? teamKey, CancellationToken ct)
    {
        var share = teamKey != null
            ? await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.FileId == fileId && x.TeamKey == teamKey, ct)
            : await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.FileId == fileId && x.TeamKey == null && x.UserId == personId, ct);
        return string.IsNullOrEmpty(share?.Role) ? null : share.Role;
    }

    /// <summary>Shares with a team (viewer/commenter/editor) or stops sharing (role null). Owners manage sharing.</summary>
    public async Task<List<AccessEntryDto>> SetTeamShareAsync(long companyId, long userId, Guid id, string teamKey, string? role, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        if (!string.IsNullOrWhiteSpace(role) && role is not ("viewer" or "commenter" or "editor"))
            throw new WorkIqException(400, "A team can be an editor, commenter or viewer.");
        var share = await _db.WorkIqShares.FirstOrDefaultAsync(x => x.FileId == f.Id && x.TeamKey == teamKey, ct);
        if (string.IsNullOrWhiteSpace(role)) { if (share != null) _db.WorkIqShares.Remove(share); }
        else
        {
            if ((await TeamsAsync(companyId, ct)).All(t => t.Key != teamKey)) throw new WorkIqException(404, "Team not found.");
            if (share == null)
            {
                share = new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = companyId, FileId = f.Id, UserId = 0, TeamKey = teamKey, CreatedBy = userId };
                _db.WorkIqShares.Add(share);
            }
            share.Role = role;
        }
        await _db.SaveChangesAsync(ct);
        if (f.Kind == WorkIqDrawingFile.Kind)
            await AuditDrawingAsync(companyId, userId, f.Id, f.Name, "drawing.share", f.Version, ct, sharedWith: $"team {teamKey}", role: role);
        return await AccessListAsync(companyId, userId, id, ct);
    }

    /// <summary>Adds, changes (role) or removes (role null) one person's access. Owners manage sharing.</summary>
    public async Task<List<AccessEntryDto>> SetShareAsync(long companyId, long userId, Guid id, long personId, string? role, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        if (personId == f.OwnerUserId) throw new WorkIqException(400, "That person owns it.");
        var person = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == personId && u.CompanyId == companyId, ct)
                     ?? throw new WorkIqException(404, "Person not found.");
        var share = await _db.WorkIqShares.FirstOrDefaultAsync(x => x.FileId == f.Id && x.TeamKey == null && x.UserId == person.Id, ct);
        if (string.IsNullOrWhiteSpace(role))
        {
            if (share is { Starred: true }) share.Role = "";
            else if (share != null) _db.WorkIqShares.Remove(share);
        }
        else
        {
            if (!ShareRoles.Contains(role)) throw new WorkIqException(400, "Role must be owner, editor, commenter or viewer.");
            if (share == null)
            {
                share = new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = companyId, FileId = f.Id, UserId = person.Id, CreatedBy = userId };
                _db.WorkIqShares.Add(share);
            }
            share.Role = role;
        }
        await _db.SaveChangesAsync(ct);
        if (f.Kind == WorkIqDrawingFile.Kind)
            await AuditDrawingAsync(companyId, userId, f.Id, f.Name, "drawing.share", f.Version, ct, sharedWith: person.Name, role: role);
        return await AccessListAsync(companyId, userId, id, ct);
    }

    // ---------------- public links ----------------

    /// <summary>Turns a public link on (anyone with it, no sign-in) with a role, or off with role null.</summary>
    public async Task<WorkIqFileDto> SetPublicLinkAsync(long companyId, long userId, Guid id, string? role, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Folders can't have public links yet.");
        if (f.Kind == WorkIqDrawingFile.Kind && !string.IsNullOrWhiteSpace(role)) throw new WorkIqException(400, "Drawings can't have public links yet.");
        if (string.IsNullOrWhiteSpace(role)) { f.PublicToken = null; f.PublicRole = null; f.PublicSince = null; }
        else
        {
            if (!Roles.Contains(role)) throw new WorkIqException(400, "Role must be viewer, commenter or editor.");
            f.PublicToken ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            f.PublicRole = role; f.PublicSince ??= DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(companyId, userId, f.Id, ct);
    }

    private async Task<WorkIqFileDb> PublicAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 20) throw new WorkIqException(404, "Link not found.");
        var f = await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.PublicToken == token && x.TrashedAt == null, ct)
                ?? throw new WorkIqException(404, "This link was turned off or the file was removed.");
        // a link lives only while its owner is active and may still publish links, and the file isn't in a trashed folder
        var owner = await _db.Users.AsNoTracking().Where(u => u.Id == f.OwnerUserId).Select(u => new { u.Status }).FirstOrDefaultAsync(ct);
        if (owner == null || !string.Equals(owner.Status, "active", StringComparison.OrdinalIgnoreCase) || await InTrashAsync(f, ct))
            throw new WorkIqException(404, "This link was turned off or the file was removed.");
        if (_services != null)
        {
            var access = await _services.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.EffectiveAccessService>().ForUserAsync(f.OwnerUserId);
            if (access == null || !access.Has("workiq", "workiqPublicLink")) throw new WorkIqException(404, "This link was turned off or the file was removed.");
        }
        return f;
    }

    public async Task<WorkIqFileDto> GetPublicAsync(string token, CancellationToken ct)
    {
        var f = await PublicAsync(token, ct);
        var dto = ToDto(f, -1, Rank(f.PublicRole)); dto.Owner = ""; dto.ParentId = null; dto.OwnerId = 0; dto.LastOpenedAt = null; return dto;
    }

    public async Task<(Stream, string, string)> ReadPublicAsync(string token, CancellationToken ct) => await OpenAsync(await PublicAsync(token, ct), ct);

    /// <summary>
    /// A commenter's save: refused unless the file's content (text, cells, slides, PDF pages) is the same as the current
    /// version, so only comments and annotations change. Returns the buffered new content.
    /// </summary>
    private async Task<Stream> CommentsOnlyAsync(WorkIqFileDb f, Stream content, CancellationToken ct, string? commenterName = null)
    {
        const string Refused = "You can comment on this file, but not change its content. Ask the owner for edit access.";
        var next = new MemoryStream();
        await CopyLimitedAsync(content, next, ct);
        var ext = Path.GetExtension(f.Name).ToLowerInvariant();
        if (ext is not (".docx" or ".xlsx" or ".pptx" or ".pdf")) throw new WorkIqException(403, Refused);
        var store = await StoreAsync(f.CompanyId, f.StorageProvider, ct);
        var current = new MemoryStream();
        try { await using (var s = await store.GetAsync(f.StorageKey, ct)) await s.CopyToAsync(current, ct); }
        finally { (store as IDisposable)?.Dispose(); }
        // structural, fail-closed: everything but comments must be identical (see WorkIqCommentGuard)
        var why = WorkIqCommentGuard.Check(f.Name, current.ToArray(), next.ToArray(), commenterName);
        if (why != null) throw new WorkIqException(403, why);
        next.Position = 0;
        return next;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Queue<DateTime>> PublicSaves = new();

    public async Task<WorkIqFileDto> SavePublicAsync(string token, Stream content, CancellationToken ct)
    {
        var f = await PublicAsync(token, ct);
        if (f.PublicRole == "viewer") throw new WorkIqException(403, "This link can only view.");
        // anonymous writes: at most 30 saves a minute per link, 50 MB each
        var now = DateTime.UtcNow;
        var times = PublicSaves.GetOrAdd(token, _ => new Queue<DateTime>());
        lock (times)
        {
            while (times.Count > 0 && now - times.Peek() > TimeSpan.FromMinutes(1)) times.Dequeue();
            if (times.Count >= 30) throw new WorkIqException(429, "Too many saves through this link. Wait a minute and try again.");
            times.Enqueue(now);
        }
        var limited = new MemoryStream();
        await CopyLimitedAsync(content, limited, ct, 50L * 1024 * 1024);
        limited.Position = 0;
        content = limited;
        int? from = null;
        if (f.PublicRole == "commenter") { content = await CommentsOnlyAsync(f, content, ct); from = f.Version; }
        await SaveVersionAsync(f, content, from, async body =>
        {
            await WriteAsync(f, body, ct); f.UpdatedBy = null;
            await _db.SaveChangesAsync(ct);
        }, ct);
        _indexer.Queue(f.Id);
        var dto = ToDto(f, -1, Rank(f.PublicRole)); dto.Owner = ""; dto.ParentId = null; dto.OwnerId = 0; dto.LastOpenedAt = null; return dto;
    }
}
