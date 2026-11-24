using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed class DeviceDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? Platform { get; set; }
    public string? LocalPath { get; set; }
    public Guid? RootFolderId { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedDate { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public int FilesSynced { get; set; }
    public long BytesSynced { get; set; }
}

public sealed record SyncEntry(Guid Id, string Path, string Kind, int Version, long Size, DateTime Updated);

/// <summary>
/// WorkIQ for desktop: computers pair with a one-time code, then sync a local folder two ways with their own WorkIQ folder
/// (shown under Computers). The device token is stored only as a hash and can be revoked from the web.
/// </summary>
public sealed class WorkIqSyncService
{
    private const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    public WorkIqSyncService(AppDbContext db, WorkIqService files) { _db = db; _files = files; }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static DeviceDto ToDto(WorkIqDeviceDb d) => new()
    {
        Id = d.Id, Name = d.Name, Platform = d.Platform, LocalPath = d.LocalPath, RootFolderId = d.RootFolderId, CreatedDate = d.CreatedDate,
        LastSeenAt = d.LastSeenAt, LastSyncAt = d.LastSyncAt, FilesSynced = d.FilesSynced, BytesSynced = d.BytesSynced,
        Status = d.RevokedAt != null ? "revoked" : d.TokenHash == null ? "pairing" : d.LastSeenAt > DateTime.UtcNow.AddMinutes(-3) ? "online" : "offline",
    };

    // ---- the person ----

    public async Task<List<DeviceDto>> DevicesAsync(long companyId, long userId, CancellationToken ct) =>
        (await _db.WorkIqDevices.AsNoTracking().Where(d => d.CompanyId == companyId && d.UserId == userId && d.RevokedAt == null && d.TokenHash != null)
            .OrderBy(d => d.Name).ToListAsync(ct)).Select(ToDto).ToList();

    /// <summary>A one-time pairing code (10 minutes) for "Add a computer".</summary>
    public async Task<(string Code, DateTime Expires)> PairAsync(long companyId, long userId, CancellationToken ct)
    {
        var code = new string(Enumerable.Range(0, 8).Select(_ => CodeChars[RandomNumberGenerator.GetInt32(CodeChars.Length)]).ToArray());
        var d = new WorkIqDeviceDb { Id = Guid.NewGuid(), CompanyId = companyId, UserId = userId, Name = "New computer", PairCode = code, PairExpiresAt = DateTime.UtcNow.AddMinutes(10) };
        _db.WorkIqDevices.Add(d);
        await _db.SaveChangesAsync(ct);
        return (code, d.PairExpiresAt.Value);
    }

    /// <summary>Stops a computer syncing: its token stops working. Its folder and files stay in WorkIQ.</summary>
    public async Task RevokeAsync(long companyId, long userId, Guid id, CancellationToken ct)
    {
        var d = await _db.WorkIqDevices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.UserId == userId, ct) ?? throw new WorkIqException(404, "Computer not found.");
        d.RevokedAt = DateTime.UtcNow; d.TokenHash = null;
        await _db.SaveChangesAsync(ct);
    }

    // ---- the computer ----

    /// <summary>Claims a pairing code: names the computer, creates its WorkIQ folder and returns its token (shown once).</summary>
    public async Task<(string Token, DeviceDto Device)> ClaimAsync(string code, string? name, string? platform, string? localPath, CancellationToken ct)
    {
        code = (code ?? "").Trim().ToUpperInvariant().Replace("-", "");
        var d = await _db.WorkIqDevices.FirstOrDefaultAsync(x => x.PairCode == code && x.TokenHash == null && x.RevokedAt == null, ct);
        if (d == null || d.PairExpiresAt < DateTime.UtcNow) throw new WorkIqException(400, "That code is wrong or has expired. Get a new one under WorkIQ › Computers.");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        d.TokenHash = Hash(token); d.PairCode = null; d.PairExpiresAt = null; d.PairedAt = DateTime.UtcNow; d.LastSeenAt = DateTime.UtcNow;
        d.Name = string.IsNullOrWhiteSpace(name) ? "My computer" : name.Trim()[..Math.Min(120, name.Trim().Length)];
        d.Platform = platform?.Trim(); d.LocalPath = localPath?.Trim();
        var root = await _files.CreateFolderAsync(d.CompanyId, d.UserId, null, d.Name, ct);
        d.RootFolderId = root.Id;
        await _db.SaveChangesAsync(ct);
        return (token, ToDto(d));
    }

    public async Task<WorkIqDeviceDb> AuthAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new WorkIqException(401, "Missing device token.");
        var h = Hash(token.Trim());
        var d = await _db.WorkIqDevices.FirstOrDefaultAsync(x => x.TokenHash == h && x.RevokedAt == null, ct) ?? throw new WorkIqException(401, "This computer is no longer linked. Pair it again.");
        // the person's role must still allow syncing (checked live: the device token outlives role changes)
        var scopes = await _db.Users.AsNoTracking().Where(u => u.Id == d.UserId && u.Status == "active").Select(u => u.Role!.Scopes).FirstOrDefaultAsync(ct);
        if (scopes == null || !scopes.TryGetValue("workiq", out var wq) || !wq.Contains("workiqAccess") || !wq.Contains("workiqComputerSync"))
            throw new WorkIqException(401, "Your role no longer allows syncing computers with WorkIQ. Ask an admin.");
        d.LastSeenAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return d;
    }

    /// <summary>Everything under the computer's folder, with paths relative to it.</summary>
    public async Task<List<SyncEntry>> ManifestAsync(WorkIqDeviceDb d, CancellationToken ct)
    {
        var list = new List<SyncEntry>();
        var queue = new Queue<(Guid Id, string Path)>();
        queue.Enqueue((d.RootFolderId!.Value, ""));
        while (queue.Count > 0)
        {
            var (id, path) = queue.Dequeue();
            var kids = await _db.WorkIqFiles.AsNoTracking().Where(f => f.ParentId == id && f.TrashedAt == null).ToListAsync(ct);
            foreach (var k in kids)
            {
                var p = path.Length == 0 ? k.Name : $"{path}/{k.Name}";
                list.Add(new SyncEntry(k.Id, p, k.Kind == "folder" ? "folder" : "file", k.Version, k.Size, k.UpdatedDate));
                if (k.Kind == "folder") queue.Enqueue((k.Id, p));
            }
        }
        return list;
    }

    private static string[] Parts(string path)
    {
        var parts = (path ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(x => x is "." or "..")) throw new WorkIqException(400, "Invalid path.");
        return parts;
    }

    private async Task<Guid> FolderAsync(WorkIqDeviceDb d, IEnumerable<string> dirs, CancellationToken ct)
    {
        var parent = d.RootFolderId!.Value;
        foreach (var name in dirs)
        {
            var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.ParentId == parent && x.Name == name && x.Kind == "folder" && x.TrashedAt == null, ct);
            parent = f?.Id ?? (await _files.CreateFolderAsync(d.CompanyId, d.UserId, parent, name, ct)).Id;
        }
        return parent;
    }

    /// <summary>
    /// Uploads a file at a path (folders made as needed). With baseVersion, a newer version in WorkIQ is a conflict (409):
    /// the client then keeps both copies.
    /// </summary>
    public async Task<SyncEntry> UploadAsync(WorkIqDeviceDb d, string path, int? baseVersion, Stream content, CancellationToken ct)
    {
        var parts = Parts(path);
        var folder = await FolderAsync(d, parts[..^1], ct);
        var name = parts[^1];
        var existing = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.ParentId == folder && x.Name == name && x.Kind != "folder" && x.TrashedAt == null, ct);
        WorkIqFileDto saved;
        if (existing != null)
        {
            if (baseVersion != null && existing.Version != baseVersion) throw new WorkIqException(409, $"Changed in WorkIQ (version {existing.Version}).");
            saved = await _files.SaveContentAsync(d.CompanyId, d.UserId, existing.Id, content, ct);
        }
        else saved = await _files.CreateFileAsync(d.CompanyId, d.UserId, folder, name, content, ct);
        return new SyncEntry(saved.Id, string.Join('/', parts), "file", saved.Version, saved.Size, saved.UpdatedDate);
    }

    public async Task<SyncEntry> MakeFolderAsync(WorkIqDeviceDb d, string path, CancellationToken ct)
    {
        var parts = Parts(path);
        var id = await FolderAsync(d, parts, ct);
        return new SyncEntry(id, string.Join('/', parts), "folder", 0, 0, DateTime.UtcNow);
    }

    private async Task<WorkIqFileDb> UnderRootAsync(WorkIqDeviceDb d, Guid id, CancellationToken ct)
    {
        var f = await _db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == d.CompanyId, ct) ?? throw new WorkIqException(404, "Not found.");
        for (var p = f.ParentId; ; )
        {
            if (p == d.RootFolderId) return f;
            if (p == null) throw new WorkIqException(404, "Not found.");
            p = (await _db.WorkIqFiles.AsNoTracking().FirstAsync(x => x.Id == p, ct)).ParentId;
        }
    }

    public async Task<(Stream, string, string)> DownloadAsync(WorkIqDeviceDb d, Guid id, CancellationToken ct)
    {
        await UnderRootAsync(d, id, ct);
        return await _files.ReadAsync(d.CompanyId, d.UserId, id, ct);
    }

    /// <summary>Deleted on the computer: moved to WorkIQ's trash (restorable there).</summary>
    public async Task DeleteAsync(WorkIqDeviceDb d, Guid id, CancellationToken ct)
    {
        await UnderRootAsync(d, id, ct);
        await _files.UpdateAsync(d.CompanyId, d.UserId, id, null, null, true, false, null, ct);
    }

    public async Task HeartbeatAsync(WorkIqDeviceDb d, int files, long bytes, CancellationToken ct)
    {
        d.LastSyncAt = DateTime.UtcNow; d.FilesSynced = files; d.BytesSynced = bytes;
        await _db.SaveChangesAsync(ct);
    }
}
