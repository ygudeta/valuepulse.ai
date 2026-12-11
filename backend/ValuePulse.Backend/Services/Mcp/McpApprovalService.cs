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
}

public sealed class McpApprovalException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public class McpApprovalService
{
    public const string Collection = "McpPendingItem";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private static bool _ready;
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
        };
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        await _audit.WriteAsync(_user.CompanyId, ResourceKind(kind), resourceId, _user.UserId, ToolOf(kind) + ".pending", true, "mcp",
            detail: Detail(doc), collapse: false, ct: ct);
        return doc;
    }

    private static string Detail(McpPendingDoc d) =>
        $"approval={d.Key}; id={d.ResourceId}; name={d.ResourceName}" + (d.ProductId != null ? $"; product={d.ProductId}" : "") + "; change=" + string.Join(",", d.Change.Select(c => $"{c.Key}:{c.Value}"));

    /// <summary>The caller's items waiting for a decision, and the most recent decided ones.</summary>
    public async Task<List<McpPendingDoc>> ListAsync(CancellationToken ct)
    {
        await EnsureAsync();
        var rows = await _arango.QueryAsync<McpPendingDoc>(
            "FOR d IN @@c FILTER d.companyId == @co AND d.ownerId == @u SORT d.requestedAt DESC LIMIT 100 RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "co", _user.CompanyId }, { "u", _user.UserId } });
        foreach (var r in rows.Where(r => r.Status == "pending" && r.ExpiresAt <= DateTime.UtcNow)) r.Status = "expired";
        return rows;
    }

    // storage, apply and audit steps are separate so the decision rules can be tested without a database
    protected virtual async Task<McpPendingDoc?> LoadAsync(string key)
    {
        await EnsureAsync();
        return await _arango.GetVertexByKeyAsync<McpPendingDoc>(Collection, key);
    }

    protected virtual Task SaveAsync(McpPendingDoc d) => _arango.UpsertVertexAsync(Collection, d.Key, d);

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
        var d = await GetAsync(key);
        if (d.Status != "pending") throw new McpApprovalException(409, $"This request is already {d.Status}.");
        if (d.ExpiresAt <= DateTime.UtcNow)
        {
            d.Status = "expired"; d.DecidedAt = DateTime.UtcNow;
            await SaveAsync(d);
            await AuditDecisionAsync(d, "expired", $"approval={d.Key}; id={d.ResourceId}", ct);
            throw new McpApprovalException(410, "This request expired after 7 days. Nothing was shared; ask for it again.");
        }
        if (approve)
        {
            try { await ApplyAsync(d, ct); }
            catch (WorkIqException e) { throw new McpApprovalException(e.Status, e.Message); }
        }
        d.Status = approve ? "approved" : "rejected";
        d.DecidedAt = DateTime.UtcNow;
        d.Note = note;
        await SaveAsync(d);
        await AuditDecisionAsync(d, approve ? "approved" : "rejected", Detail(d), ct);
        return d;
    }

    protected virtual async Task ApplyAsync(McpPendingDoc d, CancellationToken ct)
    {
        if (d.Kind == "dashboard_share")
        {
            var owner = await _boards.OwnerAsync(d.CompanyId, d.ResourceId);
            if (owner == null) throw new McpApprovalException(409, "The dashboard no longer exists.");
            if (owner != d.OwnerId.ToString()) throw new McpApprovalException(409, "The dashboard changed owner since it was requested; nothing was shared.");
            if (await _boards.LevelAsync(d.CompanyId, d.ResourceId) != "restricted") throw new McpApprovalException(409, "The dashboard's access changed since it was requested; nothing was changed.");
            var level = d.Change.GetValueOrDefault("level");
            if (level is not ("view" or "ai")) throw new McpApprovalException(400, "The recorded change is not valid.");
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
}
