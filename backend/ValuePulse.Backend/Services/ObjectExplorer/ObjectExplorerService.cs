using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ObjectExplorer;

public sealed class SavedSetRequest
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("entity")] public string Entity { get; set; } = "";
    /// <summary>live | snapshot</summary>
    [JsonPropertyName("mode")] public string Mode { get; set; } = "live";
    [JsonPropertyName("query")] public ExploreQuery Query { get; set; } = new();
}

public sealed class SavedSetShareRequest
{
    [JsonPropertyName("userIds")] public List<long> UserIds { get; set; } = new();
}

public sealed class BulkRunRequest
{
    [JsonPropertyName("actionId")] public string ActionId { get; set; } = "";
    [JsonPropertyName("keys")] public List<string>? Keys { get; set; }
    /// <summary>Run on every object the query matches (refused above the cap).</summary>
    [JsonPropertyName("allMatching")] public bool AllMatching { get; set; }
    [JsonPropertyName("query")] public ExploreQuery? Query { get; set; }
    [JsonPropertyName("values")] public Dictionary<string, string?> Values { get; set; } = new();
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed record SavedSetInfo(long Id, string Name, string Entity, string EntityName, string Mode, DateTime SavedAt, string Owner, bool Mine, int? Objects, List<SavedSetShare>? SharedWith);
public sealed record SavedSetShare(long UserId, string Name);
public sealed record SavedSetOpen(long Id, string Name, string Entity, string Mode, DateTime SavedAt, ExploreQuery Query, int? Objects, int Dropped, string? Notice);
public sealed record BulkRunItem(string Key, string? Run, string? Status, string? Error);
public sealed record BulkRunResult(int Requested, int Created, int Failed, List<BulkRunItem> Items);

/// <summary>
/// Saved sets of objects and running an existing ontology action on many of them. A set stores filters (live) or object
/// keys (snapshot), never row values, and is shared only with people who can already read the product. A bulk run is one
/// ordinary action request per object, so approval, audit and history are the existing path.
/// </summary>
public sealed class ObjectExplorerService
{
    public const int BulkRunMax = 1000;
    public const int SnapshotMax = 5000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IObjectExplorerQueries _explorer;
    private readonly OntologyActionService _actions;
    private readonly IServiceScopeFactory _scopes;
    private readonly ValuePulse.Backend.Repository.Graph.ArangoGraphService _arango;

    public ObjectExplorerService(AppDbContext db, ICurrentUserContext user, IObjectExplorerQueries explorer, OntologyActionService actions, IServiceScopeFactory scopes,
        ValuePulse.Backend.Repository.Graph.ArangoGraphService arango)
    {
        _db = db; _user = user; _explorer = explorer; _actions = actions; _scopes = scopes; _arango = arango;
    }

    // ------------------------------------------------------------------ saved sets

    public async Task<List<SavedSetInfo>> ListSetsAsync(long productId, CancellationToken ct)
    {
        var me = _user.UserId;
        var shared = _db.ExplorerSavedSetShares.AsNoTracking().Where(s => s.UserId == me).Select(s => s.SavedSetId);
        var sets = await _db.ExplorerSavedSets.AsNoTracking()
            .Where(s => s.CompanyId == _user.CompanyId && s.ProductId == productId && (s.CreatedById == me || shared.Contains(s.Id)))
            .OrderByDescending(s => s.CreatedAt).Take(200).ToListAsync(ct);
        var owners = sets.Select(s => s.CreatedById).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => owners.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var types = (await _explorer.ExploreTypesAsync(productId.ToString())).ToDictionary(t => t.Id, t => t.Name);
        var mineIds = sets.Where(s => s.CreatedById == me).Select(s => s.Id).ToList();
        var shares = await _db.ExplorerSavedSetShares.AsNoTracking().Where(s => mineIds.Contains(s.SavedSetId)).ToListAsync(ct);
        var shareNames = await _db.Users.AsNoTracking().Where(u => shares.Select(x => x.UserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var result = new List<SavedSetInfo>();
        foreach (var s in sets)
        {
            // a set on an object type the viewer can't see is left out of the list
            if (!types.TryGetValue(s.EntityId, out var entityName)) continue;
            result.Add(new SavedSetInfo(s.Id, s.Name, s.EntityId, entityName, s.Mode, s.CreatedAt, names.GetValueOrDefault(s.CreatedById) ?? "", s.CreatedById == me,
                s.Mode == "snapshot" ? Keys(s)?.Count : null,
                s.CreatedById == me ? shares.Where(x => x.SavedSetId == s.Id).Select(x => new SavedSetShare(x.UserId, shareNames.GetValueOrDefault(x.UserId) ?? "")).ToList() : null));
        }
        return result;
    }

    public async Task<SavedSetInfo> SaveSetAsync(long productId, SavedSetRequest req, CancellationToken ct)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw new ExploreException(400, "Give the set a name.");
        if (name.Length > 200) throw new ExploreException(400, "The name is too long.");
        var mode = (req.Mode ?? "live").Trim().ToLowerInvariant();
        if (mode is not ("live" or "snapshot")) throw new ExploreException(400, "Choose a live filter or a snapshot.");
        var pid = productId.ToString();
        var entityId = await _explorer.EntityIdAsync(pid, req.Entity);
        var q = req.Query ?? new ExploreQuery();
        q.Skip = 0; q.Lenient = false; q.Keys = null;
        // refused here (400) when the query uses something this person can't see; also the number saved
        var (total, keys) = await _explorer.SelectKeysAsync(pid, req.Entity, q, mode == "snapshot" ? SnapshotMax + 1 : 0);
        if (mode == "snapshot" && total > SnapshotMax)
            throw new ExploreException(400, $"A snapshot holds up to {SnapshotMax:N0} objects and this matches {total:N0}. Narrow the set or save a live filter.");
        var row = new ExplorerSavedSetDb
        {
            CompanyId = _user.CompanyId, ProductId = productId, EntityId = entityId, Name = name, Mode = mode,
            QueryJson = JsonSerializer.Serialize(new ExploreQuery { Search = q.Search, Filters = q.Filters, Links = q.Links, Sort = q.Sort, Desc = q.Desc }, Json),
            KeysJson = mode == "snapshot" ? JsonSerializer.Serialize(keys, Json) : null,
            CreatedById = _user.UserId,
        };
        _db.ExplorerSavedSets.Add(row);
        await _db.SaveChangesAsync(ct);
        var owner = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        var typeName = (await _explorer.ExploreTypesAsync(pid)).FirstOrDefault(t => t.Id == entityId)?.Name ?? "";
        return new SavedSetInfo(row.Id, row.Name, row.EntityId, typeName, row.Mode, row.CreatedAt, owner ?? "", true, mode == "snapshot" ? keys.Count : null, new());
    }

    public async Task<SavedSetOpen> OpenSetAsync(long productId, long setId, CancellationToken ct)
    {
        var s = await FindAsync(productId, setId, false, ct);
        var q = JsonSerializer.Deserialize<ExploreQuery>(s.QueryJson, Json) ?? new ExploreQuery();
        var keys = Keys(s);
        // the viewer's own visibility decides what the set shows: a condition on a field they can't see is dropped, and the
        // query handed back never names it (the notice only counts)
        var meta = await _explorer.ExploreMetaAsync(productId.ToString(), s.EntityId);
        var props = meta.Properties.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = q.Filters.Count + q.Links.Count + (string.IsNullOrWhiteSpace(q.Sort) ? 0 : 1);
        q.Filters = q.Filters.Where(f => props.Contains(f.Property)).ToList();
        q.Links = q.Links.Where(l => meta.Links.FirstOrDefault(x => x.Id == l.Link) is { } info
            && (l.Where == null || info.Properties.Any(p => string.Equals(p.Name, l.Where.Property, StringComparison.OrdinalIgnoreCase)))).ToList();
        if (!string.IsNullOrWhiteSpace(q.Sort) && !props.Contains(q.Sort)) q.Sort = null;
        var dropped = before - (q.Filters.Count + q.Links.Count + (string.IsNullOrWhiteSpace(q.Sort) ? 0 : 1));
        q.Lenient = true;
        if (s.Mode == "snapshot") q.Keys = keys ?? new();
        var notice = dropped == 0 ? null : dropped == 1 ? "1 filter in this set uses a field you can't see and was left out." : $"{dropped} filters in this set use a field you can't see and were left out.";
        return new SavedSetOpen(s.Id, s.Name, s.EntityId, s.Mode, s.CreatedAt, q, s.Mode == "snapshot" ? keys?.Count : null, dropped, notice);
    }

    public async Task DeleteSetAsync(long productId, long setId, CancellationToken ct)
    {
        var s = await FindAsync(productId, setId, true, ct);
        _db.ExplorerSavedSets.Remove(s);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<List<SavedSetShare>> ShareSetAsync(long productId, long setId, SavedSetShareRequest req, CancellationToken ct)
    {
        var s = await FindAsync(productId, setId, true, ct);
        var ids = (req.UserIds ?? new()).Distinct().Where(i => i != _user.UserId).ToList();
        if (ids.Count == 0) throw new ExploreException(400, "Choose who to share the set with.");
        var people = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.CompanyId == _user.CompanyId).Select(u => new { u.Id, u.Name, u.RoleId }).ToListAsync(ct);
        if (people.Count != ids.Count) throw new ExploreException(400, "Someone on the list isn't in your organization.");
        foreach (var p in people)
            if (!await CanReadAsync(productId, p.Id, p.RoleId, ct))
                throw new ExploreException(400, $"{p.Name} can't read this product, so the set can't be shared with them.");
        var have = await _db.ExplorerSavedSetShares.Where(x => x.SavedSetId == s.Id).Select(x => x.UserId).ToListAsync(ct);
        foreach (var p in people.Where(p => !have.Contains(p.Id)))
            _db.ExplorerSavedSetShares.Add(new ExplorerSavedSetShareDb { SavedSetId = s.Id, UserId = p.Id, SharedById = _user.UserId });
        await _db.SaveChangesAsync(ct);
        var all = await _db.ExplorerSavedSetShares.AsNoTracking().Where(x => x.SavedSetId == s.Id).Select(x => x.UserId).ToListAsync(ct);
        var names = await _db.Users.AsNoTracking().Where(u => all.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return all.Select(i => new SavedSetShare(i, names.GetValueOrDefault(i) ?? "")).ToList();
    }

    public async Task UnshareSetAsync(long productId, long setId, long userId, CancellationToken ct)
    {
        var s = await FindAsync(productId, setId, true, ct);
        var rows = await _db.ExplorerSavedSetShares.Where(x => x.SavedSetId == s.Id && x.UserId == userId).ToListAsync(ct);
        _db.ExplorerSavedSetShares.RemoveRange(rows);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<ExplorerSavedSetDb> FindAsync(long productId, long setId, bool ownerOnly, CancellationToken ct)
    {
        var s = await _db.ExplorerSavedSets.FirstOrDefaultAsync(x => x.Id == setId && x.ProductId == productId && x.CompanyId == _user.CompanyId, ct);
        var me = _user.UserId;
        var allowed = s != null && (s.CreatedById == me || (!ownerOnly && await _db.ExplorerSavedSetShares.AnyAsync(x => x.SavedSetId == s.Id && x.UserId == me, ct)));
        if (!allowed) throw new ExploreException(404, "This set wasn't found.");
        return s!;
    }

    private static List<string>? Keys(ExplorerSavedSetDb s) =>
        string.IsNullOrEmpty(s.KeysJson) ? null : JsonSerializer.Deserialize<List<string>>(s.KeysJson, Json);

    /// <summary>Can this person read the product's ontology data (checked as them, in their own scope)?</summary>
    private async Task<bool> CanReadAsync(long productId, long userId, long roleId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IExplorerReadCheck>().CanReadAsync(productId, userId, roleId, ct);
    }

    // ------------------------------------------------------------------ run an action on many objects

    /// <param name="appId">Set when the run is made from an app (A32): the runs are marked with it; nothing else changes.</param>
    public async Task<BulkRunResult> RunAsync(long productId, string entityKey, BulkRunRequest req, CancellationToken ct, string? appId = null, string? appName = null)
    {
        var pid = productId.ToString();
        var entityId = await _explorer.EntityIdAsync(pid, entityKey);
        var actions = (await _arango.GetOntologyByProductIdAsync(pid))?.Content?.Actions ?? new();
        var action = actions.FirstOrDefault(a => a.Id == req.ActionId && a.Enabled && a.EntityId == entityId)
                     ?? throw new ExploreException(404, "This action isn't available for this object type.");
        // same rule as the object page: an action touching a column this viewer can't see isn't theirs to run (same answer as not found)
        if (!await _explorer.ActionVisibleAsync(pid, entityKey, action.KeyColumn, action.Fields.Select(f => f.Column).ToList()))
            throw new ExploreException(404, "This action isn't available for this object type.");
        List<string> ids;
        if (req.AllMatching)
        {
            var q = req.Query ?? new ExploreQuery();
            q.Skip = 0; q.Lenient = false;
            var (total, keys) = await _explorer.SelectKeysAsync(pid, entityKey, q, BulkRunMax);
            if (total > BulkRunMax)
                throw new ExploreException(400, $"This matches {total:N0} objects. An action can run on up to {BulkRunMax:N0} at a time: narrow the set with a filter.");
            ids = keys;
        }
        else
        {
            ids = (req.Keys ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
            if (ids.Count > BulkRunMax)
                throw new ExploreException(400, $"You chose {ids.Count:N0} objects. An action can run on up to {BulkRunMax:N0} at a time: narrow the set with a filter.");
        }
        if (ids.Count == 0) throw new ExploreException(400, "Choose at least one object.");
        var actionKeys = await _explorer.ActionKeysAsync(pid, entityKey, action.KeyColumn, ids);
        if (actionKeys.Count != ids.Count)
            throw new ExploreException(400, "Some of these objects no longer exist or can't be matched. Refresh the list and try again.");
        var items = new List<BulkRunItem>();
        foreach (var key in actionKeys)
        {
            try
            {
                var run = await _actions.RequestAsync(productId, action.Id, new ActionRunRequest { Key = key, Values = new(req.Values ?? new()), Reason = req.Reason, AppId = appId, AppName = appName }, ct);
                items.Add(new BulkRunItem(key, run.Key, run.Status, null));
            }
            catch (ActionException ex) { items.Add(new BulkRunItem(key, null, null, ex.Message)); }
        }
        return new BulkRunResult(ids.Count, items.Count(i => i.Run != null), items.Count(i => i.Run == null), items);
    }
}
