using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>
/// A change an outside AI client asked for that would share something (a dashboard with the company, a file with a
/// person or team). The item is created private; this record waits for its owner to approve it in the app. It holds
/// ids, names and the exact change only: never answer text, row values or tokens.
/// </summary>
public sealed class McpPendingDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    /// <summary>dashboard_share | document_share</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("resourceId")] public string ResourceId { get; set; } = "";
    [JsonPropertyName("resourceName")] public string ResourceName { get; set; } = "";
    [JsonPropertyName("productId")] public string? ProductId { get; set; }
    /// <summary>The person the item belongs to (the MCP caller); the one who decides.</summary>
    [JsonPropertyName("ownerId")] public long OwnerId { get; set; }
    /// <summary>The exact change applied on approval: level, or person/team + role.</summary>
    [JsonPropertyName("change")] public Dictionary<string, string> Change { get; set; } = new();
    /// <summary>pending | approved | rejected | expired</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("requestedAt")] public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(7);
    [JsonPropertyName("decidedAt")] public DateTime? DecidedAt { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    /// <summary>A fingerprint of the item when it was asked for: approval applies only while it is the same.</summary>
    [JsonPropertyName("snapshot")] public string? Snapshot { get; set; }
    /// <summary>Not stored: the status this record must still have in storage for a save to go through (a decision's guard).</summary>
    [JsonIgnore] public string? ExpectedStatus { get; set; }
    /// <summary>Not stored: this decision took over a claim a crashed one left, so the change may already be applied.</summary>
    [JsonIgnore] public bool Recovering { get; set; }
}

public sealed class McpApprovalException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public class McpApprovalService
{
    public const string Collection = "McpPendingItem";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    /// <summary>A 'deciding' claim older than this is from a decision that did not finish and may be taken over.</summary>
    public static readonly TimeSpan ClaimTimeout = TimeSpan.FromMinutes(2);
    private static bool _ready;
    // one decision at a time per request in this process; storage refuses a second one across processes (SaveAsync)
    private static readonly ConcurrentDictionary<string, byte> Deciding = new();
    private readonly ArangoGraphService _arango;
    private readonly BoardAccessService _boards;
    private readonly WorkIqService _workiq;
    private readonly AccessEventLog _audit;
    private readonly ICurrentUserContext _user;

    public McpApprovalService(ArangoGraphService arango, BoardAccessService boards, WorkIqService workiq, AccessEventLog audit, ICurrentUserContext user)
    {
        _arango = arango; _boards = boards; _workiq = workiq; _audit = audit; _user = user;
    }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    public static string ResourceKind(string kind) => kind == "dashboard_share" ? "bi_board" : "workiq_file";
    public static string ToolOf(string kind) => kind == "dashboard_share" ? "mcp.create_dashboard" : "mcp.create_document";

    /// <summary>Records a pending item for something already created private. Nothing is shared here.</summary>
    public virtual async Task<McpPendingDoc> CreateAsync(string kind, string resourceId, string resourceName, string? productId, Dictionary<string, string> change, CancellationToken ct)
    {
        await EnsureAsync();
        var doc = new McpPendingDoc
        {
            Key = Guid.NewGuid().ToString("N"), CompanyId = _user.CompanyId, Kind = kind, ResourceId = resourceId, ResourceName = resourceName,
            ProductId = productId, OwnerId = _user.UserId, Change = change,
            Snapshot = await SnapshotAsync(kind, resourceId, _user.CompanyId, _user.UserId, ct),
        };
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        await _audit.WriteAsync(_user.CompanyId, ResourceKind(kind), resourceId, _user.UserId, ToolOf(kind) + ".pending", true, "mcp",
            detail: Detail(doc), collapse: false, ct: ct);
        return doc;
    }

    private static string Detail(McpPendingDoc d) =>
        $"approval={d.Key}; id={d.ResourceId}; name={d.ResourceName}" + (d.ProductId != null ? $"; product={d.ProductId}" : "") + "; change=" + string.Join(",", d.Change.Select(c => $"{c.Key}:{c.Value}"));

    /// <summary>
    /// The caller's items waiting for a decision, and the most recent decided ones. A pending item past its 7 days is
    /// stored as expired (and audited) here, so it stops being pending everywhere, not only in this list.
    /// </summary>
    public async Task<List<McpPendingDoc>> ListAsync(CancellationToken ct)
    {
        var rows = await QueryOwnAsync();
        foreach (var r in rows.Where(r => r.Status == "pending" && r.ExpiresAt <= DateTime.UtcNow))
            await ExpireAsync(r, ct);
        return rows;
    }

    protected virtual async Task<List<McpPendingDoc>> QueryOwnAsync()
    {
        await EnsureAsync();
        return await _arango.QueryAsync<McpPendingDoc>(
            "FOR d IN @@c FILTER d.companyId == @co AND d.ownerId == @u SORT d.requestedAt DESC LIMIT 100 RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "co", _user.CompanyId }, { "u", _user.UserId } });
    }

    /// <summary>Stores a pending item as expired and audits it once (another process that got there first wins).</summary>
    private async Task<bool> ExpireAsync(McpPendingDoc d, CancellationToken ct)
    {
        d.Status = "expired"; d.DecidedAt = DateTime.UtcNow; d.ExpectedStatus = "pending";
        try { await SaveAsync(d); }
        catch (McpApprovalException) { return false; }
        finally { d.ExpectedStatus = null; }
        await AuditDecisionAsync(d, "expired", $"approval={d.Key}; id={d.ResourceId}", ct);
        return true;
    }

    // storage, apply and audit steps are separate so the decision rules can be tested without a database
    protected virtual async Task<McpPendingDoc?> LoadAsync(string key)
    {
        await EnsureAsync();
        return await _arango.GetVertexByKeyAsync<McpPendingDoc>(Collection, key);
    }

    /// <summary>
    /// Stores the record. With ExpectedStatus set the write happens only if the stored record still has that status
    /// (one AQL statement, so two decisions can't both pass); otherwise 409 and nothing is written.
    /// </summary>
    protected virtual async Task SaveAsync(McpPendingDoc d)
    {
        if (d.ExpectedStatus == null) { await _arango.UpsertVertexAsync(Collection, d.Key, d); return; }
        var done = await _arango.QueryAsync<string>(
            "FOR x IN @@c FILTER x._key == @k AND x.status == @from UPDATE x WITH { status: @to, decidedAt: @at, note: @note } IN @@c RETURN NEW._key",
            new Dictionary<string, object?>
            {
                { "@c", Collection }, { "k", d.Key }, { "from", d.ExpectedStatus }, { "to", d.Status }, { "at", d.DecidedAt }, { "note", d.Note },
            }!);
        if (done.Count == 0) throw new McpApprovalException(409, "This request was decided meanwhile; nothing was changed.");
    }

    protected virtual Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct) =>
        _audit.WriteAsync(d.CompanyId, ResourceKind(d.Kind), d.ResourceId, _user.UserId, ToolOf(d.Kind) + "." + action, true, "app", detail: detail, collapse: false, ct: ct);

    public async Task<McpPendingDoc> GetAsync(string key)
    {
        var d = await LoadAsync(key);
        if (d == null || d.CompanyId != _user.CompanyId || d.OwnerId != _user.UserId) throw new McpApprovalException(404, "That request was not found.");
        return d;
    }

    /// <summary>
    /// The owner approves (applies exactly the recorded change, if the item is unchanged and not expired) or rejects
    /// (applies nothing). Someone else, or an integration token, cannot decide.
    /// </summary>
    public async Task<McpPendingDoc> DecideAsync(string key, bool approve, bool viaIntegration, string? note, CancellationToken ct)
    {
        if (viaIntegration) throw new McpApprovalException(403, "Approve this in the app, signed in as the owner. Only your own signed-in app session can; an API or MCP token can't approve its own requests.");
        // a single decision: a second one while this runs is refused here, and storage refuses it from another process
        if (!Deciding.TryAdd(key, 0)) throw new McpApprovalException(409, "This request is being decided right now.");
        try
        {
            var d = await GetAsync(key);
            // a claim left behind by a crashed decision (no one is deciding it now) can be taken over and finished
            var recovering = d.Status == "deciding" && (d.DecidedAt == null || d.DecidedAt <= DateTime.UtcNow - ClaimTimeout);
            if (d.Status != "pending" && !recovering) throw new McpApprovalException(409, $"This request is already {d.Status}.");
            if (!recovering && d.ExpiresAt <= DateTime.UtcNow)
            {
                await ExpireAsync(d, ct);
                throw new McpApprovalException(410, "This request expired after 7 days. Nothing was shared; ask for it again.");
            }
            // claim it first (pending -> deciding, conditional in storage), then apply, then record the outcome
            var from = d.Status;
            d.Status = "deciding"; d.ExpectedStatus = from; d.DecidedAt = DateTime.UtcNow; d.Recovering = recovering;
            try { await SaveAsync(d); }
            catch { d.Status = from; throw; }
            finally { d.ExpectedStatus = null; }
            if (approve)
            {
                try { await ApplyAsync(d, ct); }
                catch (Exception e)
                {
                    // nothing was applied: the request is pending again and can be rejected or retried
                    d.Status = "pending"; d.ExpectedStatus = "deciding";
                    try { await SaveAsync(d); } catch (McpApprovalException) { } finally { d.ExpectedStatus = null; }
                    if (e is WorkIqException w) throw new McpApprovalException(w.Status, w.Message);
                    throw;
                }
            }
            d.Status = approve ? "approved" : "rejected";
            d.DecidedAt = DateTime.UtcNow;
            d.Note = note;
            d.ExpectedStatus = "deciding";
            try { await SaveAsync(d); } finally { d.ExpectedStatus = null; }
            await AuditDecisionAsync(d, approve ? "approved" : "rejected", Detail(d), ct);
            return d;
        }
        finally { Deciding.TryRemove(key, out _); }
    }

    /// <summary>
    /// What the item looks like now, as a fingerprint: a dashboard's name, owner, sharing, pages and widgets (not who
    /// viewed or starred it); a file's name, size, place, owner and last change. Null when it no longer exists.
    /// </summary>
    protected virtual async Task<string?> SnapshotAsync(string kind, string resourceId, long companyId, long ownerId, CancellationToken ct)
    {
        if (kind == "dashboard_share")
        {
            var rows = await _arango.QueryAsync<JsonElement>(
                "FOR b IN Board FILTER b._key == @k AND b.companyId == @co LIMIT 1 RETURN { n: b.name, d: b.description, o: b.owner, g: b.grants, p: b.pages, s: b.sources, " +
                "w: (FOR x IN (b.widgets || []) RETURN [x.name, x.type, x.query, x.queryTemplate, x.semantic, x.dimensions, x.measures, x.metrics, x.series, x.sources, x.config, x.display, x.page]) }",
                new Dictionary<string, object> { { "k", resourceId }, { "co", companyId } });
            return rows.Count == 0 ? null : Fingerprint(rows[0]);
        }
        if (kind == "document_share" && Guid.TryParse(resourceId, out var id))
        {
            try
            {
                var f = await _workiq.GetAsync(companyId, ownerId, id, ct);
                return Fingerprint(JsonSerializer.SerializeToElement(new { f.Name, f.Size, f.ParentId, f.OwnerId, f.Trashed, Updated = f.UpdatedDate.ToUniversalTime().ToString("O") }));
            }
            catch (WorkIqException) { return null; }
        }
        return null;
    }

    /// <summary>SHA-256 of the JSON with object keys sorted, so the same content always gives the same value.</summary>
    public static string Fingerprint(JsonElement e)
    {
        var sb = new StringBuilder();
        void Write(JsonElement x)
        {
            switch (x.ValueKind)
            {
                case JsonValueKind.Object:
                    sb.Append('{');
                    foreach (var p in x.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)) { sb.Append(JsonSerializer.Serialize(p.Name)).Append(':'); Write(p.Value); sb.Append(','); }
                    sb.Append('}'); break;
                case JsonValueKind.Array:
                    sb.Append('[');
                    foreach (var i in x.EnumerateArray()) { Write(i); sb.Append(','); }
                    sb.Append(']'); break;
                default: sb.Append(x.GetRawText()); break;
            }
        }
        Write(e);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    protected virtual async Task ApplyAsync(McpPendingDoc d, CancellationToken ct)
    {
        // only the item as it was asked for: any change since (content, sharing, owner) needs a new request.
        // When finishing a crashed decision the share may already be in place (which changes the fingerprint), so the
        // fingerprint is skipped and the change, which only sets the same level or role again, is simply repeated.
        if (!d.Recovering) await EnsureUnchangedAsync(d, ct);
        if (d.Kind == "dashboard_share")
        {
            var owner = await _boards.OwnerAsync(d.CompanyId, d.ResourceId);
            if (owner == null) throw new McpApprovalException(409, "The dashboard no longer exists.");
            if (owner != d.OwnerId.ToString()) throw new McpApprovalException(409, "The dashboard changed owner since it was requested; nothing was shared.");
            var level = d.Change.GetValueOrDefault("level");
            if (level is not ("view" or "ai")) throw new McpApprovalException(400, "The recorded change is not valid.");
            var current = await _boards.LevelAsync(d.CompanyId, d.ResourceId);
            if (d.Recovering && current == level) return; // already applied before the crash
            if (current != "restricted") throw new McpApprovalException(409, "The dashboard's access changed since it was requested; nothing was changed.");
            await _boards.SetAsync(d.CompanyId, d.ResourceId, level, "approved:" + d.Key);
        }
        else if (d.Kind == "document_share")
        {
            var id = Guid.Parse(d.ResourceId);
            var file = await _workiq.GetAsync(d.CompanyId, d.OwnerId, id, ct);
            if (file.Trashed || file.OwnerId != d.OwnerId) throw new McpApprovalException(409, "The file changed since it was requested; nothing was shared.");
            var role = d.Change.GetValueOrDefault("role");
            if (d.Change.TryGetValue("team", out var team)) await _workiq.SetTeamShareAsync(d.CompanyId, d.OwnerId, id, team, role, ct);
            else if (long.TryParse(d.Change.GetValueOrDefault("person"), out var person)) await _workiq.SetShareAsync(d.CompanyId, d.OwnerId, id, person, role, ct);
            else throw new McpApprovalException(400, "The recorded change is not valid.");
        }
        else throw new McpApprovalException(400, "Unknown request type.");
    }

    /// <summary>Refuses (409) when the item is gone, or differs from the fingerprint taken when sharing was asked for.</summary>
    protected async Task EnsureUnchangedAsync(McpPendingDoc d, CancellationToken ct)
    {
        var what = d.Kind == "dashboard_share" ? "dashboard" : "file";
        var now = await SnapshotAsync(d.Kind, d.ResourceId, d.CompanyId, d.OwnerId, ct);
        if (now == null) throw new McpApprovalException(409, $"The {what} no longer exists; nothing was shared.");
        if (d.Snapshot == null || !string.Equals(now, d.Snapshot, StringComparison.Ordinal))
            throw new McpApprovalException(409, $"The {what} changed since sharing it was asked for, so nothing was shared. Ask for it again if it should still be shared.");
    }
}
