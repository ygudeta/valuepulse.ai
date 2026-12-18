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
    /// <summary>While 'deciding': the decision being carried out (approve | reject), so a crashed one can be reconciled.</summary>
    [JsonPropertyName("decision")] public string? Decision { get; set; }
    /// <summary>While 'deciding' (and after): the person whose decision it is.</summary>
    [JsonPropertyName("decidedBy")] public long? DecidedBy { get; set; }
    /// <summary>The id of the current 'deciding' claim; taking over a stale claim needs the one that was read.</summary>
    [JsonPropertyName("claim")] public string? Claim { get; set; }
    /// <summary>Not stored: the status this record must still have in storage for a save to go through (a decision's guard).</summary>
    [JsonIgnore] public string? ExpectedStatus { get; set; }
    /// <summary>Not stored: with ExpectedStatus, the claim id storage must still hold (null: any).</summary>
    [JsonIgnore] public string? ExpectedClaim { get; set; }
    /// <summary>Not stored: this decision took over a claim a crashed one left (the item was checked: the change is not in place).</summary>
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
            "FOR x IN @@c FILTER x._key == @k AND x.status == @from AND (@claimWas == null OR x.claim == @claimWas) " +
            "UPDATE x WITH { status: @to, decidedAt: @at, note: @note, decision: @decision, decidedBy: @by, claim: @claim } IN @@c RETURN NEW._key",
            new Dictionary<string, object?>
            {
                { "@c", Collection }, { "k", d.Key }, { "from", d.ExpectedStatus }, { "claimWas", d.ExpectedClaim }, { "to", d.Status }, { "at", d.DecidedAt },
                { "note", d.Note }, { "decision", d.Decision }, { "by", d.DecidedBy }, { "claim", d.Claim },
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
            // claim it first (pending -> deciding, conditional in storage) with the decision, who and when; then apply;
            // then record the outcome. Taking over a stale claim needs the claim id that was read, so two can't both.
            var (from, claimWas, decisionWas) = (d.Status, d.Claim, d.Decision);
            d.Status = "deciding"; d.Decision = approve ? "approve" : "reject"; d.DecidedBy = _user.UserId; d.DecidedAt = DateTime.UtcNow;
            d.Claim = Guid.NewGuid().ToString("N"); d.ExpectedStatus = from; d.ExpectedClaim = recovering ? claimWas : null; d.Recovering = recovering;
            try { await SaveAsync(d); }
            catch { (d.Status, d.Claim, d.Decision) = (from, claimWas, decisionWas); throw; }
            finally { d.ExpectedStatus = null; d.ExpectedClaim = null; }

            if (recovering)
            {
                // the crashed decision may have applied the change before it stopped: look at the item itself
                bool applied;
                try { applied = await IsAppliedAsync(d, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // can't tell: record nothing; the claim (with this decision) can be taken over again later
                    throw new McpApprovalException(503, "Couldn't check whether this was already shared, so nothing was recorded. Try again in a few minutes.");
                }
                if (applied)
                {
                    // the share exists, so the request was approved: never record a rejection over it
                    d.Decision = "approve";
                    await FinishAsync(d, "approved", approve ? note : d.Note, ct);
                    if (!approve)
                        throw new McpApprovalException(409, "An earlier approval of this request had already shared it before it stopped, so it is recorded as approved, not rejected. Change the item's sharing to stop sharing it.");
                    return d;
                }
                // absent: nothing was applied, so the decision made now is carried out (approve applies, reject applies nothing)
            }

            if (approve)
            {
                try { await ApplyAsync(d, ct); }
                catch (McpApprovalException)
                {
                    // refused before changing anything (ApplyAsync's contract): pending again, to reject or retry
                    await ReleaseAsync(d);
                    throw;
                }
                catch (Exception e)
                {
                    // it may have failed after the change was made: settle against the item, never guess
                    bool? applied = null;
                    try { applied = await IsAppliedAsync(d, ct); } catch { /* unknown */ }
                    if (applied == true)
                    {
                        await FinishAsync(d, "approved", note, ct);
                        return d;
                    }
                    if (applied == false) await ReleaseAsync(d);
                    // unknown: the 'deciding' claim (decision approve) stays; after ClaimTimeout it's reconciled as above
                    if (e is WorkIqException w) throw new McpApprovalException(w.Status, w.Message);
                    throw;
                }
            }
            await FinishAsync(d, approve ? "approved" : "rejected", note, ct);
            return d;
        }
        finally { Deciding.TryRemove(key, out _); }
    }

    /// <summary>Records the outcome of the current claim (only while storage still holds this claim) and audits it.</summary>
    private async Task FinishAsync(McpPendingDoc d, string status, string? note, CancellationToken ct)
    {
        var claim = d.Claim;
        d.Status = status; d.DecidedAt = DateTime.UtcNow; d.Note = note;
        d.ExpectedStatus = "deciding"; d.ExpectedClaim = claim;
        try { await SaveAsync(d); } finally { d.ExpectedStatus = null; d.ExpectedClaim = null; }
        await AuditDecisionAsync(d, status, Detail(d), ct);
    }

    /// <summary>Back to pending after an approval that changed nothing (only while storage still holds this claim).</summary>
    private async Task ReleaseAsync(McpPendingDoc d)
    {
        var claim = d.Claim;
        d.Status = "pending"; d.Decision = null; d.Claim = null;
        d.ExpectedStatus = "deciding"; d.ExpectedClaim = claim;
        try { await SaveAsync(d); } catch (McpApprovalException) { } finally { d.ExpectedStatus = null; d.ExpectedClaim = null; }
    }

    /// <summary>
    /// Whether exactly the recorded change is in place on the item now: the dashboard's general access is the recorded
    /// level, or the file has the recorded person/team share with the recorded role.
    /// </summary>
    protected virtual async Task<bool> IsAppliedAsync(McpPendingDoc d, CancellationToken ct)
    {
        if (d.Kind == "dashboard_share")
        {
            var level = d.Change.GetValueOrDefault("level");
            return level != null && await _boards.LevelAsync(d.CompanyId, d.ResourceId) == level;
        }
        if (d.Kind == "document_share" && Guid.TryParse(d.ResourceId, out var id))
        {
            var role = d.Change.GetValueOrDefault("role");
            var team = d.Change.GetValueOrDefault("team");
            long? person = long.TryParse(d.Change.GetValueOrDefault("person"), out var p) ? p : null;
            if (role == null || (team == null && person == null)) return false;
            return await _workiq.DirectShareRoleAsync(d.CompanyId, id, person, team, ct) == role;
        }
        return false;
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
        // idempotent: when exactly the recorded change is already in place (a crashed decision applied it) there is
        // nothing to do. Otherwise only the item as it was asked for: any change since (content, sharing, owner) needs
        // a new request. Every refusal below is an McpApprovalException thrown before anything is changed.
        if (await IsAppliedAsync(d, ct)) return;
        await EnsureUnchangedAsync(d, ct);
        if (d.Kind == "dashboard_share")
        {
            var owner = await _boards.OwnerAsync(d.CompanyId, d.ResourceId);
            if (owner == null) throw new McpApprovalException(409, "The dashboard no longer exists.");
            if (owner != d.OwnerId.ToString()) throw new McpApprovalException(409, "The dashboard changed owner since it was requested; nothing was shared.");
            var level = d.Change.GetValueOrDefault("level");
            if (level is not ("view" or "ai")) throw new McpApprovalException(400, "The recorded change is not valid.");
            var current = await _boards.LevelAsync(d.CompanyId, d.ResourceId);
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
