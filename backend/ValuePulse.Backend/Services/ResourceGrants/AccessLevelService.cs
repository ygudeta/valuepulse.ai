using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public sealed class AccessLevelDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "product";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
    /// <summary>"read" or "elevated" (data products).</summary>
    [JsonPropertyName("access")] public string Access { get; set; } = "read";
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("updated")] public DateTime Updated { get; set; }
}

public sealed class AccessLevelWritePayload
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
}

/// <summary>Company-defined access levels (reusable permission bundles) for a resource kind.</summary>
public sealed class AccessLevelService
{
    /// <summary>Names reserved by the built-in levels (data products and connections).</summary>
    private static readonly HashSet<string> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
        { "Viewer", "Analyst", "Editor", "Steward", "Custom", "Browser", "Maintainer", "Admin" };

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;

    public AccessLevelService(AppDbContext db, ICurrentUserContext current)
    {
        _db = db;
        _current = current;
    }

    public async Task<List<AccessLevelDto>> ListAsync(string kind, CancellationToken ct = default)
    {
        var rows = await _db.AccessLevels.AsNoTracking()
            .Where(l => l.CompanyId == _current.CompanyId && l.ResourceKind == kind)
            .OrderBy(l => l.Name)
            .ToListAsync(ct);
        var creators = rows.Select(r => r.CreatedById).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => creators.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.Select(r => Map(r, names.TryGetValue(r.CreatedById, out var n) ? n : null)).ToList();
    }

    public async Task<AccessLevelDto> CreateAsync(string kind, AccessLevelWritePayload payload, CancellationToken ct = default)
    {
        var (name, keys) = await ValidateAsync(kind, payload, null, ct);
        var row = new AccessLevelDb
        {
            Id = Guid.NewGuid(),
            CompanyId = _current.CompanyId,
            ResourceKind = kind,
            Name = name,
            Description = Clean(payload.Description, 240),
            PermissionKeys = keys,
            CreatedById = _current.UserId,
        };
        _db.AccessLevels.Add(row);
        await _db.SaveChangesAsync(ct);
        return Map(row, null);
    }

    public async Task<AccessLevelDto?> UpdateAsync(string kind, Guid id, AccessLevelWritePayload payload, CancellationToken ct = default)
    {
        var row = await _db.AccessLevels.FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == _current.CompanyId && l.ResourceKind == kind, ct);
        if (row == null) return null;
        var (name, keys) = await ValidateAsync(kind, payload, id, ct);
        row.Name = name;
        row.Description = Clean(payload.Description, 240);
        row.PermissionKeys = keys;
        row.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Map(row, null);
    }

    public async Task<bool> DeleteAsync(string kind, Guid id, CancellationToken ct = default)
    {
        var row = await _db.AccessLevels.FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == _current.CompanyId && l.ResourceKind == kind, ct);
        if (row == null) return false;
        _db.AccessLevels.Remove(row);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<(string Name, List<string> Keys)> ValidateAsync(string kind, AccessLevelWritePayload p, Guid? selfId, CancellationToken ct)
    {
        var name = Clean(p.Name, 60) ?? "";
        if (name.Length == 0) throw new InvalidOperationException("Give the access level a name.");
        if (BuiltIn.Contains(name)) throw new InvalidOperationException($"\"{name}\" is a built-in access level. Choose another name.");
        var keys = (p.Permissions ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
        if (keys.Count == 0) throw new InvalidOperationException("Choose at least one permission.");
        ResourceGrantGovernanceRules.ValidatePayloadKeys(kind, keys); // rejects unknown keys
        if (await _db.AccessLevels.AnyAsync(l => l.CompanyId == _current.CompanyId && l.ResourceKind == kind
                && l.Name.ToLower() == name.ToLower() && (selfId == null || l.Id != selfId), ct))
            throw new InvalidOperationException($"There is already an access level called \"{name}\".");
        return (name, keys);
    }

    private static AccessLevelDto Map(AccessLevelDb r, string? createdBy) => new()
    {
        Id = r.Id.ToString(),
        Kind = r.ResourceKind,
        Name = r.Name,
        Description = r.Description,
        Permissions = r.PermissionKeys,
        Access = TimeBoundAccessPolicy.IsElevated(r.ResourceKind, r.PermissionKeys) ? "elevated" : "read",
        CreatedBy = createdBy,
        Updated = r.UpdatedUtc,
    };

    private static string? Clean(string? s, int max)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim();
        return t.Length == 0 ? null : t.Length > max ? t[..max] : t;
    }
}
