using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// The tenant boundary for catalog data. Graph vertices (Database → Schema → Table → Column) carry no company; they
/// belong to a company through the database's <c>connectionId</c>. Everything that takes a database, schema or table
/// key from a caller must check it here before reading metadata or running SQL on that connection.
/// </summary>
public sealed class TenantScope
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _arango;
    private readonly IMemoryCache _cache;

    public TenantScope(AppDbContext db, ArangoGraphService arango, IMemoryCache cache)
    {
        _db = db;
        _arango = arango;
        _cache = cache;
    }

    /// <summary>Ids (as text) of the company's connections; cached 30 s.</summary>
    public async Task<HashSet<string>> ConnectionIdsAsync(long companyId, CancellationToken ct = default)
    {
        var key = $"tenant:connections:{companyId}";
        if (_cache.TryGetValue(key, out HashSet<string>? hit) && hit != null) return hit;
        var ids = (await _db.Connections.AsNoTracking().Where(c => c.CompanyId == companyId).Select(c => c.Id).ToListAsync(ct))
            .Select(i => i.ToString()).ToHashSet();
        _cache.Set(key, ids, TimeSpan.FromSeconds(30));
        return ids;
    }

    public void Forget(long companyId) => _cache.Remove($"tenant:connections:{companyId}");

    public async Task<bool> ConnectionBelongsAsync(long companyId, string? connectionId, CancellationToken ct = default) =>
        !string.IsNullOrWhiteSpace(connectionId) && (await ConnectionIdsAsync(companyId, ct)).Contains(connectionId.Trim());

    /// <summary>
    /// The connection a catalog vertex belongs to: a key (or id like "Table/…") of a Database, Schema, Table or Column.
    /// Null when the vertex doesn't exist or isn't attached to a database.
    /// </summary>
    public async Task<string?> ConnectionOfAsync(string? keyOrId)
    {
        var raw = (keyOrId ?? "").Trim();
        if (raw.Length == 0) return null;
        var ids = raw.Contains('/')
            ? new List<string> { raw }
            : new List<string> { $"Table/{raw}", $"Database/{raw}", $"Schema/{raw}", $"Column/{raw}" };
        var key = $"tenant:vertex:{raw}";
        if (_cache.TryGetValue(key, out string? cached)) return cached;
        string? conn = null;
        try
        {
            conn = (await _arango.QueryAsync<string?>(
                @"FOR id IN @ids
                    LET d = DOCUMENT(id)
                    FILTER d != null
                    LET db = IS_SAME_COLLECTION('Database', d) ? d
                           : FIRST(FOR v IN 1..3 INBOUND d HasColumn, HasTable, HasSchema FILTER IS_SAME_COLLECTION('Database', v) RETURN v)
                    FILTER db != null
                    LIMIT 1
                    RETURN TO_STRING(db.connectionId)",
                new Dictionary<string, object> { { "ids", ids } })).FirstOrDefault();
        }
        catch (ArangoDBNetStandard.ApiErrorException)
        {
            conn = null; // e.g. a collection that doesn't exist: treat as not found
        }
        _cache.Set(key, conn, TimeSpan.FromMinutes(5));
        return conn;
    }

    /// <summary>Whether a Database/Schema/Table/Column key belongs to one of the company's connections.</summary>
    public async Task<bool> CatalogBelongsAsync(long companyId, string? keyOrId, CancellationToken ct = default) =>
        await ConnectionBelongsAsync(companyId, await ConnectionOfAsync(keyOrId), ct);
}
