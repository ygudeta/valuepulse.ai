using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed class WorkIqStorageSettingsDto
{
    public string Provider { get; set; } = "local";
    /// <summary>Non-secret values as stored; secret values are never returned, only whether they are set.</summary>
    public Dictionary<string, string?> Settings { get; set; } = new();
    public List<string> SecretsSet { get; set; } = new();
    public string Status { get; set; } = "untested";
    public string? LastError { get; set; }
    public DateTime? LastTestedAt { get; set; }
}

public sealed class WorkIqFileDto
{
    public Guid Id { get; set; }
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
    public int Version { get; set; }
}

public sealed class WorkIqException : Exception
{
    public int Status { get; }
    public WorkIqException(int status, string message) : base(message) { Status = status; }
}

public sealed class WorkIqService
{
    public const long MaxUploadBytes = 200L * 1024 * 1024;
    private static readonly string[] Providers = { "local", "azure", "s3" };
    private static readonly HashSet<string> Roles = new() { "viewer", "commenter", "editor" };

    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;

    public WorkIqService(AppDbContext db, IConfiguration config, IWebHostEnvironment env)
    {
        _db = db; _config = config; _env = env;
    }

    // ---------------- storage settings (company admin) ----------------

    public async Task<WorkIqStorageSettingsDto> GetSettingsAsync(long companyId, CancellationToken ct)
    {
        var row = await _db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        return ToDto(row);
    }

    private static WorkIqStorageSettingsDto ToDto(WorkIqStorageSettingsDb? row)
    {
        if (row == null) return new WorkIqStorageSettingsDto { Status = "default" };
        var fields = WorkIqStorageKeys.Fields.GetValueOrDefault(row.Provider) ?? Array.Empty<(string, bool)>();
        return new WorkIqStorageSettingsDto
        {
            Provider = row.Provider,
            Settings = fields.Where(f => !f.Secret).ToDictionary(f => f.Key, f => row.Settings.GetValueOrDefault(f.Key)),
            SecretsSet = fields.Where(f => f.Secret && !string.IsNullOrWhiteSpace(row.Settings.GetValueOrDefault(f.Key))).Select(f => f.Key).ToList(),
            Status = row.Status, LastError = row.LastError, LastTestedAt = row.LastTestedAt,
        };
    }

    /// <summary>
    /// Saves the destination after testing it with a write/read/delete probe; a destination that fails the test is not
    /// saved. Secret fields left empty keep their stored value.
    /// </summary>
    public async Task<WorkIqStorageSettingsDto> SaveSettingsAsync(long companyId, long userId, string provider,
        Dictionary<string, string?> incoming, CancellationToken ct)
    {
        provider = (provider ?? "").Trim().ToLowerInvariant();
        if (!Providers.Contains(provider)) throw new WorkIqException(400, "Choose local, azure or s3.");
        if (provider == "local" && !_env.IsDevelopment() && _config["WorkIq:AllowLocalStorage"] != "true")
            throw new WorkIqException(400, "Local storage is for development only. Choose Azure Blob Storage or Amazon S3.");
        var row = await _db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        var fields = WorkIqStorageKeys.Fields[provider];
        var merged = new Dictionary<string, string?>();
        foreach (var (key, secret) in fields)
        {
            var v = incoming.GetValueOrDefault(key)?.Trim();
            if (secret && string.IsNullOrEmpty(v) && row?.Provider == provider) v = row.Settings.GetValueOrDefault(key);
            if (!string.IsNullOrEmpty(v)) merged[key] = v;
        }
        var store = Build(provider, merged);
        try { await store.TestAsync(ct); }
        catch (Exception ex) { throw new WorkIqException(400, "Connection test failed: " + Short(ex)); }
        finally { (store as IDisposable)?.Dispose(); }

        if (row == null) { row = new WorkIqStorageSettingsDb { CompanyId = companyId }; _db.WorkIqStorageSettings.Add(row); }
        row.Provider = provider; row.Settings = merged; row.Status = "connected"; row.LastError = null;
        row.LastTestedAt = DateTime.UtcNow; row.UpdatedBy = userId; row.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    /// <summary>Tests the saved destination, or unsaved values when given (secrets left blank use the saved ones).</summary>
    public async Task<(bool Ok, string? Error)> TestAsync(long companyId, string? provider, Dictionary<string, string?>? incoming, CancellationToken ct)
    {
        var row = await _db.WorkIqStorageSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        provider = (provider ?? row?.Provider ?? "local").ToLowerInvariant();
        if (!Providers.Contains(provider)) return (false, "Choose local, azure or s3.");
        var values = new Dictionary<string, string?>(row?.Provider == provider ? row.Settings : new());
        if (incoming != null)
            foreach (var (k, secret) in WorkIqStorageKeys.Fields[provider])
                if (!(secret && string.IsNullOrWhiteSpace(incoming.GetValueOrDefault(k))) && incoming.ContainsKey(k)) values[k] = incoming[k];
        IWorkIqBlobStore? store = null;
        try { store = Build(provider, values); await store.TestAsync(ct); }
        catch (Exception ex) { return (false, Short(ex)); }
        finally { (store as IDisposable)?.Dispose(); }
        if (row != null && incoming == null) { row.Status = "connected"; row.LastTestedAt = DateTime.UtcNow; row.LastError = null; await _db.SaveChangesAsync(ct); }
        return (true, null);
    }

    private IWorkIqBlobStore Build(string provider, IReadOnlyDictionary<string, string?> settings) => provider switch
    {
        "azure" => new AzureWorkIqBlobStore(settings),
        "s3" => new S3WorkIqBlobStore(settings),
        _ => new LocalWorkIqBlobStore(_config["WorkIq:LocalRoot"] ?? Path.Combine(_env.ContentRootPath, "App_Data", "workiq")),
    };

    private async Task<IWorkIqBlobStore> StoreAsync(long companyId, string? provider, CancellationToken ct)
    {
        var row = await _db.WorkIqStorageSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        var p = provider ?? row?.Provider ?? "local";
        // a file keeps the store it was written to; its settings come from the company row when that store is current
        return Build(p, row?.Provider == p ? row.Settings : new Dictionary<string, string?>());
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
        ".txt" or ".md" => "text/plain",
        _ => "application/octet-stream",
    };

    // access: a person's role on a file is "owner" for its owner, else the best share on it or on a folder above it
    public const int Viewer = 1, Commenter = 2, Editor = 3, Owner = 4;
    public static int Rank(string? role) => role switch { "owner" => Owner, "editor" => Editor, "commenter" => Commenter, "viewer" => Viewer, _ => 0 };
    public static string RoleName(int rank) => rank switch { Owner => "owner", Editor => "editor", Commenter => "commenter", Viewer => "viewer", _ => "" };
    private static readonly HashSet<string> ShareRoles = new() { "owner", "editor", "commenter", "viewer" };

    private async Task<int> RankOnAsync(long companyId, long userId, WorkIqFileDb f, CancellationToken ct)
    {
        if (f.OwnerUserId == userId) return Owner;
        var best = 0;
        var node = f;
        for (var depth = 0; node != null && depth < 32; depth++)
        {
            if (node.OwnerUserId == userId && node.Id != f.Id) best = Math.Max(best, Owner);
            var share = await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.FileId == node.Id && x.UserId == userId, ct);
            if (share != null) best = Math.Max(best, Rank(share.Role)); // "" (star only) ranks 0
            node = node.ParentId == null ? null : await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == node.ParentId && x.CompanyId == companyId, ct);
        }
        return best;
    }

    /// <summary>The file and the caller's rank on it; 404 when the caller has no access (its existence isn't revealed).</summary>
    private async Task<(WorkIqFileDb File, int Rank)> AccessAsync(long companyId, long userId, Guid id, int need, CancellationToken ct)
    {
        var f = await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct)
                ?? throw new WorkIqException(404, "File not found.");
        var rank = await RankOnAsync(companyId, userId, f, ct);
        if (rank == 0) throw new WorkIqException(404, "File not found.");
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
    };

    private async Task<List<WorkIqFileDto>> DtosAsync(long companyId, long userId, List<WorkIqFileDb> files, CancellationToken ct, int? inheritedRank = null)
    {
        var names = await NamesAsync(files.Select(f => f.OwnerUserId), ct);
        var ids = files.Select(f => f.Id).ToList();
        var shares = await _db.WorkIqShares.AsNoTracking().Where(x => x.UserId == userId && ids.Contains(x.FileId)).ToDictionaryAsync(x => x.FileId, ct);
        var sharedWithPeople = (await _db.WorkIqShares.AsNoTracking().Where(x => ids.Contains(x.FileId) && x.Role != "").Select(x => x.FileId).Distinct().ToListAsync(ct)).ToHashSet();
        return files.Select(f =>
        {
            var direct = shares.GetValueOrDefault(f.Id);
            var rank = f.OwnerUserId == userId ? Owner : Math.Max(inheritedRank ?? 0, Rank(direct?.Role));
            var dto = ToDto(f, userId, rank, f.OwnerUserId == userId ? f.Starred : direct?.Starred ?? false, names);
            dto.Shared |= sharedWithPeople.Contains(f.Id);
            return dto;
        }).ToList();
    }

    /// <summary>view: files (a folder's children) | recent | starred | shared | trash; q searches names across what you can open.</summary>
    public async Task<List<WorkIqFileDto>> ListAsync(long companyId, long userId, string view, Guid? parentId, string? q, CancellationToken ct)
    {
        var all = _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId);
        var sharedIds = _db.WorkIqShares.Where(s => s.CompanyId == companyId && s.UserId == userId && s.Role != "").Select(s => s.FileId);
        var reachable = all.Where(x => x.OwnerUserId == userId || sharedIds.Contains(x.Id));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var hits = await reachable.Where(x => x.TrashedAt == null && EF.Functions.ILike(x.Name, "%" + q.Trim() + "%"))
                .OrderBy(x => x.Kind != "folder").ThenBy(x => x.Name).Take(100).ToListAsync(ct);
            return await DtosAsync(companyId, userId, hits, ct);
        }
        switch (view ?? "files")
        {
            case "recent":
                return await DtosAsync(companyId, userId, await reachable.Where(x => x.TrashedAt == null && x.Kind != "folder")
                    .OrderByDescending(x => x.LastOpenedAt ?? x.UpdatedDate).Take(50).ToListAsync(ct), ct);
            case "starred":
                var starredShares = _db.WorkIqShares.Where(s => s.UserId == userId && s.Starred).Select(s => s.FileId);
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
                    return await DtosAsync(companyId, userId, await all.Where(x => x.OwnerUserId == userId && x.ParentId == null && x.TrashedAt == null)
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

    public async Task<WorkIqFileDto> GetAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Viewer, ct);
        var names = await NamesAsync(new[] { f.OwnerUserId }, ct);
        var share = await _db.WorkIqShares.AsNoTracking().FirstOrDefaultAsync(x => x.FileId == f.Id && x.UserId == userId, ct);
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
    public async Task<WorkIqFileDto> CreateFileAsync(long companyId, long userId, Guid? parentId, string name, Stream content, CancellationToken ct)
    {
        await CheckFolderAsync(companyId, userId, parentId, ct);
        name = CleanName(name);
        var f = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = companyId, OwnerUserId = userId, ParentId = parentId, Name = name, Kind = KindOf(name), ContentType = ContentTypeOf(name), UpdatedBy = userId };
        await WriteAsync(f, content, ct);
        _db.WorkIqFiles.Add(f); await _db.SaveChangesAsync(ct);
        return ToDto(f, userId);
    }

    private async Task WriteAsync(WorkIqFileDb f, Stream content, CancellationToken ct)
    {
        var buffered = new MemoryStream();
        await CopyLimitedAsync(content, buffered, ct);
        buffered.Position = 0;
        var store = await StoreAsync(f.CompanyId, null, ct);
        try
        {
            var version = f.Version + 1;
            var key = WorkIqStorageKeys.For(f.CompanyId, f.Id, version);
            await store.PutAsync(key, buffered, f.ContentType, ct);
            f.Version = version; f.StorageKey = key; f.StorageProvider = store.Provider; f.Size = buffered.Length; f.UpdatedDate = DateTime.UtcNow;
        }
        finally { (store as IDisposable)?.Dispose(); }
    }

    private static async Task CopyLimitedAsync(Stream from, Stream to, CancellationToken ct)
    {
        var buf = new byte[81920]; long total = 0; int n;
        while ((n = await from.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > MaxUploadBytes) throw new WorkIqException(413, $"Files are limited to {MaxUploadBytes / 1024 / 1024} MB.");
            await to.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    public async Task<(Stream Content, string Name, string ContentType)> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        f.LastOpenedAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct);
        return await OpenAsync(f, ct);
    }

    private async Task<(Stream, string, string)> OpenAsync(WorkIqFileDb f, CancellationToken ct)
    {
        if (f.Kind == "folder" || f.StorageKey == null) throw new WorkIqException(400, "Not a file.");
        var store = await StoreAsync(f.CompanyId, f.StorageProvider, ct);
        return (await store.GetAsync(f.StorageKey, ct), f.Name, f.ContentType ?? ContentTypeOf(f.Name));
    }

    /// <summary>
    /// Saves new content as a new version (earlier versions stay in the store). Commenters can save too: the editors
    /// keep comments inside the file, and they have no comment-only mode yet.
    /// </summary>
    public async Task<WorkIqFileDto> SaveContentAsync(long companyId, long userId, Guid id, Stream content, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Commenter, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Not a file.");
        await WriteAsync(f, content, ct); f.UpdatedBy = userId;
        await _db.SaveChangesAsync(ct);
        return ToDto(f, userId, rank);
    }

    public async Task<WorkIqFileDto> UpdateAsync(long companyId, long userId, Guid id, string? name, bool? starred, bool? trashed,
        bool moveSet, Guid? parentId, CancellationToken ct)
    {
        var (f, rank) = await AccessAsync(companyId, userId, id, Viewer, ct);
        if (name != null)
        {
            if (rank < Editor) throw new WorkIqException(403, "You need edit access.");
            var n = CleanName(name);
            // keep the extension: it decides which editor opens the file
            if (f.Kind != "folder" && Path.GetExtension(n) == "" && Path.GetExtension(f.Name) != "") n += Path.GetExtension(f.Name);
            f.Name = n;
        }
        if (starred != null)
        {
            if (f.OwnerUserId == userId) f.Starred = starred.Value;
            else
            {
                // a person's own star: kept on their share row; when access comes through a folder the row holds
                // only the star (role "" grants nothing, so unsharing the folder still removes access)
                var share = await _db.WorkIqShares.FirstOrDefaultAsync(x => x.FileId == f.Id && x.UserId == userId, ct);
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
        return await GetAsync(companyId, userId, f.Id, ct);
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
            return await CreateFileAsync(companyId, userId, target, name, content, ct);
        }
    }

    /// <summary>Deletes forever (from Trash): the record, its shares and every stored version; a folder takes its contents.</summary>
    public async Task DeleteForeverAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        await AccessAsync(companyId, userId, id, Owner, ct);
        // read fresh rows (not tracked copies): a save from another request may have added versions since
        var root = await _db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var all = new List<WorkIqFileDb> { root };
        for (var i = 0; i < all.Count; i++)
            if (all[i].Kind == "folder")
                all.AddRange(await _db.WorkIqFiles.AsNoTracking().Where(x => x.CompanyId == companyId && x.ParentId == all[i].Id).ToListAsync(ct));
        foreach (var f in all.Where(x => x.StorageKey != null))
        {
            var store = await StoreAsync(companyId, f.StorageProvider, ct);
            try { for (var v = 1; v <= f.Version; v++) await store.DeleteAsync(WorkIqStorageKeys.For(companyId, f.Id, v), ct); }
            finally { (store as IDisposable)?.Dispose(); }
        }
        var ids = all.Select(x => x.Id).ToList();
        await _db.WorkIqShares.Where(x => ids.Contains(x.FileId)).ExecuteDeleteAsync(ct);
        await _db.WorkIqFiles.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct);
        foreach (var tracked in _db.ChangeTracker.Entries<WorkIqFileDb>().Where(e => ids.Contains(e.Entity.Id)).ToList()) tracked.State = EntityState.Detached;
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
        public string Via { get; set; } = "direct";
    }

    /// <summary>People in the company to share with (active users, excluding the caller).</summary>
    public async Task<List<PersonDto>> PeopleAsync(long companyId, long userId, string? q, CancellationToken ct)
    {
        var users = _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && u.Id != userId && u.Status == "active");
        if (!string.IsNullOrWhiteSpace(q))
            users = users.Where(u => EF.Functions.ILike(u.Name, "%" + q.Trim() + "%") || EF.Functions.ILike(u.Email, "%" + q.Trim() + "%"));
        return await users.OrderBy(u => u.Name).Take(20).Select(u => new PersonDto { Id = u.Id, Name = u.Name, Email = u.Email, Image = u.Image }).ToListAsync(ct);
    }

    /// <summary>Who has access: the owner, people it was shared with, and people with access through a folder above it.</summary>
    public async Task<List<AccessEntryDto>> AccessListAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Viewer, ct);
        var entries = new Dictionary<long, AccessEntryDto>();
        var node = f;
        for (var depth = 0; node != null && depth < 32; depth++)
        {
            var via = node.Id == f.Id ? "direct" : node.Name;
            if (!entries.ContainsKey(node.OwnerUserId) && node.Id == f.Id) entries[node.OwnerUserId] = new AccessEntryDto { UserId = node.OwnerUserId, Role = "owner", Via = "owner" };
            foreach (var s in await _db.WorkIqShares.AsNoTracking().Where(x => x.FileId == node.Id && x.Role != "").ToListAsync(ct))
            {
                if (!entries.TryGetValue(s.UserId, out var e) || Rank(s.Role) > Rank(e.Role))
                    entries[s.UserId] = new AccessEntryDto { UserId = s.UserId, Role = s.Role, Via = via };
            }
            node = node.ParentId == null ? null : await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == node.ParentId, ct);
        }
        var users = await _db.Users.AsNoTracking().Where(u => entries.Keys.Contains(u.Id)).ToListAsync(ct);
        foreach (var u in users) { var e = entries[u.Id]; e.Name = u.Name; e.Email = u.Email; e.Image = u.Image; }
        return entries.Values.OrderBy(e => e.Via != "owner").ThenByDescending(e => Rank(e.Role)).ThenBy(e => e.Name).ToList();
    }

    /// <summary>Adds, changes (role) or removes (role null) one person's access. Owners manage sharing.</summary>
    public async Task<List<AccessEntryDto>> SetShareAsync(long companyId, long userId, Guid id, long personId, string? role, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        if (personId == f.OwnerUserId) throw new WorkIqException(400, "That person owns it.");
        var person = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == personId && u.CompanyId == companyId, ct)
                     ?? throw new WorkIqException(404, "Person not found.");
        var share = await _db.WorkIqShares.FirstOrDefaultAsync(x => x.FileId == f.Id && x.UserId == person.Id, ct);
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
        return await AccessListAsync(companyId, userId, id, ct);
    }

    // ---------------- public links ----------------

    /// <summary>Turns a public link on (anyone with it, no sign-in) with a role, or off with role null.</summary>
    public async Task<WorkIqFileDto> SetPublicLinkAsync(long companyId, long userId, Guid id, string? role, CancellationToken ct)
    {
        var (f, _) = await AccessAsync(companyId, userId, id, Owner, ct);
        if (f.Kind == "folder") throw new WorkIqException(400, "Folders can't have public links yet.");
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
        return await _db.WorkIqFiles.FirstOrDefaultAsync(x => x.PublicToken == token && x.TrashedAt == null, ct)
               ?? throw new WorkIqException(404, "This link was turned off or the file was removed.");
    }

    public async Task<WorkIqFileDto> GetPublicAsync(string token, CancellationToken ct)
    {
        var f = await PublicAsync(token, ct);
        var dto = ToDto(f, -1, Rank(f.PublicRole)); dto.Owner = ""; dto.ParentId = null; return dto;
    }

    public async Task<(Stream, string, string)> ReadPublicAsync(string token, CancellationToken ct) => await OpenAsync(await PublicAsync(token, ct), ct);

    public async Task<WorkIqFileDto> SavePublicAsync(string token, Stream content, CancellationToken ct)
    {
        var f = await PublicAsync(token, ct);
        if (f.PublicRole == "viewer") throw new WorkIqException(403, "This link can only view.");
        await WriteAsync(f, content, ct); f.UpdatedBy = null;
        await _db.SaveChangesAsync(ct);
        var dto = ToDto(f, -1, Rank(f.PublicRole)); dto.Owner = ""; dto.ParentId = null; return dto;
    }
}
