using System.Net;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.OntologyActions;

/// <summary>One request to run an action on one row: what changes, before/after, who asked, who decided, what ran.</summary>
public sealed class OntologyActionRunDoc : ArangoVertex
{
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("actionId")] public string ActionId { get; set; } = "";
    [JsonPropertyName("actionName")] public string ActionName { get; set; } = "";
    [JsonPropertyName("entityId")] public string EntityId { get; set; } = "";
    [JsonPropertyName("entityName")] public string EntityName { get; set; } = "";
    [JsonPropertyName("keyColumn")] public string KeyColumn { get; set; } = "";
    [JsonPropertyName("keyValue")] public string KeyValue { get; set; } = "";
    [JsonPropertyName("changes")] public Dictionary<string, string?> Changes { get; set; } = new();
    /// <summary>The row's values when the change was applied (what Undo writes back).</summary>
    [JsonPropertyName("previous")] public Dictionary<string, string?> Previous { get; set; } = new();
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    /// <summary>pending | applied | rejected | failed | reverted</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("requestedBy")] public string? RequestedBy { get; set; }
    [JsonPropertyName("requestedById")] public long RequestedById { get; set; }
    [JsonPropertyName("requestedAt")] public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("decidedBy")] public string? DecidedBy { get; set; }
    [JsonPropertyName("decidedAt")] public DateTime? DecidedAt { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    [JsonPropertyName("via")] public string? Via { get; set; }
    /// <summary>Set when the request was made from an app (A32): the app's id and name.</summary>
    [JsonPropertyName("appId")] public string? AppId { get; set; }
    [JsonPropertyName("appName")] public string? AppName { get; set; }
    /// <summary>person | agent (who made the request)</summary>
    [JsonPropertyName("actorKind")] public string? ActorKind { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("revertedBy")] public string? RevertedBy { get; set; }
    [JsonPropertyName("revertedAt")] public DateTime? RevertedAt { get; set; }
    [JsonPropertyName("revertSql")] public string? RevertSql { get; set; }
}

public sealed class ActionRunRequest
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    /// <summary>The row as the source has it (Data tab): the key is taken from it with the action's key column.</summary>
    [JsonPropertyName("row")] public Dictionary<string, System.Text.Json.JsonElement>? Row { get; set; }
    [JsonPropertyName("values")] public Dictionary<string, string?> Values { get; set; } = new();
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    /// <summary>Server-side only (never read from a request body): the app this request comes from.</summary>
    [JsonIgnore] public string? AppId { get; set; }
    [JsonIgnore] public string? AppName { get; set; }
}

public sealed class ActionDecision
{
    [JsonPropertyName("note")] public string? Note { get; set; }
}

/// <summary>The audit-log detail for an action step: action name, row key, changed column NAMES and run key. Never the new or previous cell values.</summary>
public static class ActionAuditDetail
{
    public static string Build(string state, OntologyActionRunDoc run, string? automation) =>
        $"{state}; action \"{run.ActionName}\"; {run.KeyColumn} = {run.KeyValue}; columns: {string.Join(", ", run.Changes.Keys)}; run {run.Key}"
        + (automation == null ? "" : $"; automation \"{automation}\"")
        + (string.IsNullOrEmpty(run.AppName) ? "" : $"; run from app \"{run.AppName}\"");
}

public sealed class ActionException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Actions from the ontology (Palantir-style "action types"): a person requests a change to one row, an owner of the
/// product approves it (unless the action needs no approval), the change is written to the source with the values it
/// replaced kept for Undo, every write is audited (WriteBacks, kind "action") and both sides are told by email.
/// </summary>
public sealed class OntologyActionService
{
    public const string RunCollection = "OntologyActionRun";
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly IOntologyGraphExplorerService _data;
    private readonly ICurrentUserContext _user;
    private readonly CollabMailService _mail;
    private readonly IConfiguration _cfg;
    private readonly ILogger<OntologyActionService> _log;
    private readonly AccessEventLog? _events;

    public OntologyActionService(ArangoGraphService arango, AppDbContext db, IOntologyGraphExplorerService data, ICurrentUserContext user,
        CollabMailService mail, IConfiguration cfg, ILogger<OntologyActionService> log, AccessEventLog? events = null)
    {
        _arango = arango; _db = db; _data = data; _user = user; _mail = mail; _cfg = cfg; _log = log; _events = events;
    }

    /// <summary>
    /// Records one step of an action run on the product's audit log (action.request, .approve, .reject, .undo, .failed). The detail names the
    /// action, the row key, the changed column names and the run key, never the cell values. Never throws: auditing must not change the action.
    /// </summary>
    private async Task AuditEventAsync(long productId, string action, OntologyActionRunDoc run, long actorId, string state, string? automation, CancellationToken ct)
    {
        if (_events == null) return; // the app always registers the log; only a hand-built service has none
        try
        {
            var detail = ActionAuditDetail.Build(state, run, automation);
            await _events.WriteAsync(_user.CompanyId, "product", productId.ToString(), actorId, action, true, null, null, detail, false, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Ontology action: audit event {Action} not recorded", action);
        }
    }

    public async Task<object> ListAsync(long productId, CancellationToken ct)
    {
        await EnsureAsync();
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        var runs = await _arango.QueryAsync<OntologyActionRunDoc>(
            "FOR r IN @@c FILTER r.productId == @p AND r.companyId == @co SORT r.requestedAt DESC LIMIT 200 RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        return new { version = ontology?.Version ?? 1, actions = ontology?.Content?.Actions ?? new(), runs };
    }

    /// <summary>The runs made from one app (newest first): who, person or agent, status and approver. No cell values.</summary>
    public async Task<List<OntologyActionRunDoc>> RunsFromAppAsync(long productId, string appId, CancellationToken ct)
    {
        await EnsureAsync();
        var runs = await _arango.QueryAsync<OntologyActionRunDoc>(
            "FOR r IN @@c FILTER r.productId == @p AND r.companyId == @co AND r.appId == @a SORT r.requestedAt DESC LIMIT 100 RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "p", productId.ToString() }, { "co", _user.CompanyId }, { "a", appId } });
        return runs.ToList();
    }

    /// <summary>The company's requests still waiting, on any product (the approvals inbox filters them by who may decide).</summary>
    public async Task<List<OntologyActionRunDoc>> PendingAsync(CancellationToken ct)
    {
        await EnsureAsync();
        var runs = await _arango.QueryAsync<OntologyActionRunDoc>(
            "FOR r IN @@c FILTER r.companyId == @co AND r.status == 'pending' SORT r.requestedAt ASC LIMIT 200 RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "co", _user.CompanyId } });
        return runs.ToList();
    }

    /// <param name="automation">Set when an automation proposes the change: it is recorded as the requester (so the person who set
    /// it up can approve it) and a row with a request already waiting is skipped.</param>
    public async Task<OntologyActionRunDoc> RequestAsync(long productId, string actionId, ActionRunRequest req, CancellationToken ct, string? automation = null)
    {
        await EnsureAsync();
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        var action = ontology?.Content?.Actions?.FirstOrDefault(a => a.Id == actionId && a.Enabled)
                     ?? throw new ActionException(404, "This action isn't available on this product.");
        var entity = ontology.Content.Entities.FirstOrDefault(e => e.Id == action.EntityId)
                     ?? throw new ActionException(409, "The action's entity is no longer in the ontology.");
        // only the action's columns, only allowed values
        var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in action.Fields)
        {
            req.Values.TryGetValue(f.Column, out var v);
            v = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            if (v == null && f.Required) throw new ActionException(400, $"{f.Label ?? f.Column} is required.");
            if (v != null && f.Allowed?.Count > 0 && !f.Allowed.Contains(v, StringComparer.OrdinalIgnoreCase))
                throw new ActionException(400, $"{f.Label ?? f.Column} must be one of: {string.Join(", ", f.Allowed)}.");
            changes[f.Column] = v;
        }
        if (req.Values.Keys.Any(k => !action.Fields.Any(f => string.Equals(f.Column, k, StringComparison.OrdinalIgnoreCase))))
            throw new ActionException(400, "The request changes a column this action doesn't allow.");
        OntologyGraphExplorerService.ActionTarget target;
        Dictionary<string, object> row;
        try
        {
            target = await _data.ActionTargetAsync(productId.ToString(), entity.Id, action.KeyColumn);
            if (string.IsNullOrWhiteSpace(req.Key) && req.Row != null)
            {
                var k = req.Row.Keys.FirstOrDefault(x => string.Equals(x, target.KeyColumn, StringComparison.OrdinalIgnoreCase));
                if (k != null) req.Key = req.Row[k].ValueKind == System.Text.Json.JsonValueKind.String ? req.Row[k].GetString() ?? "" : req.Row[k].GetRawText();
            }
            if (string.IsNullOrWhiteSpace(req.Key)) throw new ActionException(400, "Choose the row to change.");
            if (automation != null)
            {
                var waiting = await _arango.QueryAsync<OntologyActionRunDoc>(
                    "FOR r IN @@c FILTER r.productId == @p AND r.companyId == @co AND r.actionId == @a AND r.keyValue == @k AND r.status == 'pending' LIMIT 1 RETURN r",
                    new Dictionary<string, object> { { "@c", RunCollection }, { "p", productId.ToString() }, { "co", _user.CompanyId }, { "a", action.Id }, { "k", req.Key.Trim() } });
                if (waiting.Count > 0) throw new ActionException(409, "A request for this row is already waiting for approval.");
            }
            // an automation hands over the row it just read (approval reads it again before writing): no second read
            row = automation != null && req.Row != null && changes.Keys.All(c => req.Row.Keys.Any(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)))
                ? req.Row.ToDictionary(kv => kv.Key, kv => (object)(kv.Value.ValueKind switch
                    {
                        System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => null,
                        System.Text.Json.JsonValueKind.String => kv.Value.GetString(),
                        _ => kv.Value.GetRawText(),
                    })!, StringComparer.OrdinalIgnoreCase)
                : await _data.ReadActionRowAsync(target, req.Key.Trim(), changes.Keys);
        }
        catch (InvalidOperationException ex) { throw new ActionException(400, ex.Message); }
        if (row == null) throw new ActionException(404, $"No {entity.Name} has {target.KeyColumn} = {req.Key}.");
        var previous = changes.Keys.ToDictionary(k => k, k => Text(row.TryGetValue(k, out var x) ? x : null), StringComparer.OrdinalIgnoreCase);
        if (changes.All(kv => string.Equals(previous[kv.Key], kv.Value, StringComparison.Ordinal)))
            throw new ActionException(400, "Nothing would change: the row already has these values.");
        var who = await WhoAsync(ct);
        var run = new OntologyActionRunDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], ProductId = productId.ToString(), CompanyId = _user.CompanyId,
            ActionId = action.Id, ActionName = action.Name, EntityId = entity.Id, EntityName = entity.Name,
            KeyColumn = target.KeyColumn, KeyValue = req.Key.Trim(), Changes = changes, Previous = previous,
            Reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim(), RequestedBy = automation == null ? who.Name : $"Automation \"{automation}\" (set up by {who.Name})",
            RequestedById = automation == null ? who.Id : 0,
            AppId = req.AppId, AppName = req.AppName,
            ActorKind = automation != null ? "automation" : AgentActionScope.Current is { } sc && sc.UserId == who.Id ? "agent" : "person",
        };
        if (!action.RequiresApproval)
        {
            await AuditEventAsync(productId, "action.request", run, who.Id, "auto-applied", automation, ct);
            await ApplyAsync(productId, run, target, who, ct);
            return run;
        }
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await AuditEventAsync(productId, "action.request", run, who.Id, "pending", automation, ct);
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product != null)
            await MailAsync(who.Id, product.OwnerId, $"Approval needed: {action.Name} · {entity.Name} {run.KeyValue}",
                Card($"{who.Name} asks to {action.Name.ToLowerInvariant()}", $"{entity.Name} <b>{E(run.KeyValue)}</b> on {E(product.Name)}:", Diff(run), run.Reason,
                    "Review the request", $"{AppUrl}/products?actions={productId}"), ct);
        return run;
    }

    public async Task<OntologyActionRunDoc> ApproveAsync(long productId, string runKey, ActionDecision d, CancellationToken ct)
    {
        var run = await LoadAsync(productId, runKey);
        if (run.Status != "pending") throw new ActionException(409, $"This request is already {run.Status}.");
        await RequireDeciderAsync(productId, ct);
        var who = await WhoAsync(ct);
        if (who.Id == run.RequestedById) throw new ActionException(403, "Someone other than the requester must approve it.");
        var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
        var action = ontology?.Content?.Actions?.FirstOrDefault(a => a.Id == run.ActionId);
        OntologyGraphExplorerService.ActionTarget target;
        try { target = await _data.ActionTargetAsync(productId.ToString(), run.EntityId, action?.KeyColumn ?? run.KeyColumn); }
        catch (InvalidOperationException ex) { throw new ActionException(409, ex.Message); }
        run.Note = string.IsNullOrWhiteSpace(d.Note) ? null : d.Note.Trim();
        await AuditEventAsync(productId, "action.approve", run, who.Id, "approved", null, ct);
        await ApplyAsync(productId, run, target, who, ct);
        await MailAsync(who.Id, run.RequestedById, $"{(run.Status == "applied" ? "Approved" : "Failed")}: {run.ActionName} · {run.EntityName} {run.KeyValue}",
            Card(run.Status == "applied" ? $"{who.Name} approved your change" : "Your approved change could not be written",
                $"{run.EntityName} <b>{E(run.KeyValue)}</b>:", Diff(run), run.Error ?? run.Note, "Open", $"{AppUrl}/products?actions={productId}"), ct);
        return run;
    }

    public async Task<OntologyActionRunDoc> RejectAsync(long productId, string runKey, ActionDecision d, CancellationToken ct)
    {
        var run = await LoadAsync(productId, runKey);
        if (run.Status != "pending") throw new ActionException(409, $"This request is already {run.Status}.");
        await RequireDeciderAsync(productId, ct);
        var who = await WhoAsync(ct);
        run.Status = "rejected"; run.DecidedBy = who.Name; run.DecidedAt = DateTime.UtcNow;
        run.Note = string.IsNullOrWhiteSpace(d.Note) ? null : d.Note.Trim();
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await AuditEventAsync(productId, "action.reject", run, who.Id, "declined", null, ct);
        await MailAsync(who.Id, run.RequestedById, $"Declined: {run.ActionName} · {run.EntityName} {run.KeyValue}",
            Card($"{who.Name} declined your change", $"{run.EntityName} <b>{E(run.KeyValue)}</b>:", Diff(run), run.Note, "Open", $"{AppUrl}/products?actions={productId}"), ct);
        return run;
    }

    /// <summary>Writes the values the change replaced, if nobody changed the row since.</summary>
    public async Task<OntologyActionRunDoc> UndoAsync(long productId, string runKey, CancellationToken ct)
    {
        var run = await LoadAsync(productId, runKey);
        if (run.Status != "applied") throw new ActionException(409, "Only an applied change can be undone.");
        await RequireDeciderAsync(productId, ct);
        var who = await WhoAsync(ct);
        OntologyGraphExplorerService.ActionTarget target;
        Dictionary<string, object> row;
        try
        {
            target = await _data.ActionTargetAsync(productId.ToString(), run.EntityId, run.KeyColumn);
            row = await _data.ReadActionRowAsync(target, run.KeyValue, run.Changes.Keys);
        }
        catch (InvalidOperationException ex) { throw new ActionException(409, ex.Message); }
        if (row == null) throw new ActionException(409, "The row no longer exists.");
        var drift = run.Changes.Where(kv => !string.Equals(Text(row.TryGetValue(kv.Key, out var x) ? x : null), kv.Value, StringComparison.Ordinal)).Select(kv => kv.Key).ToList();
        if (drift.Count > 0) throw new ActionException(409, $"{string.Join(", ", drift)} changed since this action ran, so undoing it would overwrite someone else's change.");
        try
        {
            var (sql, via) = await _data.ApplyActionAsync(target, run.KeyValue, run.Previous, ct);
            run.Status = "reverted"; run.RevertedBy = who.Name; run.RevertedAt = DateTime.UtcNow; run.RevertSql = sql;
            await AuditAsync(target, sql, who.Id, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ActionException(502, $"Undo failed: {ex.Message}");
        }
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await AuditEventAsync(productId, "action.undo", run, who.Id, "reverted", null, ct);
        return run;
    }

    private async Task ApplyAsync(long productId, OntologyActionRunDoc run, OntologyGraphExplorerService.ActionTarget target, (long Id, string Name) who, CancellationToken ct)
    {
        run.DecidedBy = who.Name; run.DecidedAt = DateTime.UtcNow;
        try
        {
            // the values Undo restores are the ones in the row right now, not when it was requested
            var row = await _data.ReadActionRowAsync(target, run.KeyValue, run.Changes.Keys);
            if (row == null) throw new InvalidOperationException("The row no longer exists.");
            run.Previous = run.Changes.Keys.ToDictionary(k => k, k => Text(row.TryGetValue(k, out var x) ? x : null), StringComparer.OrdinalIgnoreCase);
            var (sql, via) = await _data.ApplyActionAsync(target, run.KeyValue, run.Changes, ct);
            run.Status = "applied"; run.Sql = sql; run.Via = via;
            await AuditAsync(target, sql, who.Id, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Status = "failed"; run.Error = ex.Message.Length > 400 ? ex.Message[..400] : ex.Message;
            _log.LogWarning(ex, "Ontology action {Action} on {Key} failed", run.ActionName, LogSafe.Clean(run.KeyValue));
        }
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        if (run.Status == "failed") await AuditEventAsync(productId, "action.failed", run, who.Id, "failed", null, ct);
    }

    private async Task AuditAsync(OntologyGraphExplorerService.ActionTarget t, string sql, long userId, CancellationToken ct)
    {
        _db.WriteBacks.Add(new WriteBackDb
        {
            CompanyId = _user.CompanyId, ConnectionId = t.Connection.Id, SourceRepositoryId = t.TableId, Kind = "action",
            Target = t.TableName.Length > 300 ? t.TableName[..300] : t.TableName, Statement = sql, CreatedBy = userId,
        });
        await _db.SaveChangesAsync(ct);
    }

    private async Task<OntologyActionRunDoc> LoadAsync(long productId, string key)
    {
        await EnsureAsync();
        var list = await _arango.QueryAsync<OntologyActionRunDoc>("FOR r IN @@c FILTER r._key == @k AND r.productId == @p AND r.companyId == @co RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", key }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        return list.FirstOrDefault() ?? throw new ActionException(404, "Request not found.");
    }

    /// <summary>Approving, declining and undoing belong to the product's owner, its custodians and its named approvers.</summary>
    public static bool IsDecider(ProductDB p, long userId)
    {
        var id = userId.ToString();
        return p.OwnerId == userId
               || (p.Custodians?.Any(u => string.Equals(u.Id, id, StringComparison.Ordinal)) ?? false)
               || (p.Approvals?.Any(x => string.Equals(x.Signatory, id, StringComparison.Ordinal)) ?? false);
    }

    private async Task RequireDeciderAsync(long productId, CancellationToken ct)
    {
        var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId && x.CompanyId == _user.CompanyId, ct)
                ?? throw new ActionException(404, "Product not found.");
        if (!IsDecider(p, _user.UserId))
            throw new ActionException(403, "Only the product's owner, custodians or approvers can decide on changes to its data.");
    }

    private async Task<(long Id, string Name)> WhoAsync(CancellationToken ct)
    {
        var name = await _db.Users.Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        return (_user.UserId, name ?? "Someone");
    }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(RunCollection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    private static string? Text(object? v) => v switch
    {
        null => null,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd") : d.ToString("yyyy-MM-dd HH:mm:ss"),
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    private string AppUrl => (_cfg["Collab:AppUrl"] ?? "https://localhost:7771").TrimEnd('/');
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Diff(OntologyActionRunDoc r) =>
        string.Join("<br>", r.Changes.Select(kv => $"{E(kv.Key)}: {E(r.Previous.TryGetValue(kv.Key, out var p) ? p ?? "—" : "—")} → <b>{E(kv.Value ?? "—")}</b>"));

    private static string Card(string headline, string intro, string diff, string? quote, string button, string href) =>
        "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:560px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">"
        + $"<h2 style=\"font-weight:400;font-size:22px;margin:0 0 16px\">{E(headline)}</h2>"
        + $"<p style=\"font-size:14px;line-height:20px;margin:0 0 12px\">{intro}</p>"
        + $"<div style=\"border:1px solid #dadce0;border-radius:6px;padding:12px 14px;margin:0 0 16px;font-size:14px\">{diff}</div>"
        + (string.IsNullOrWhiteSpace(quote) ? "" : $"<blockquote style=\"margin:0 0 18px;padding:10px 14px;background:#f1f3f4;border-radius:6px;font-size:14px;white-space:pre-wrap\">{E(quote)}</blockquote>")
        + $"<a href=\"{E(href)}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">{E(button)}</a>"
        + "<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Sent by ValuePulse ontology actions.</p></div>";

    private async Task MailAsync(long fromId, long toId, string subject, string html, CancellationToken ct)
    {
        if (fromId == toId || toId <= 0 || fromId <= 0) return; // 0 = an automation asked: nobody to email
        try
        {
            async Task<string?> Box(long id)
            {
                var a = await _mail.AddressAsync(_user.CompanyId, id, ct);
                if (a != null) return a;
                await _mail.MailboxAsync(_user.CompanyId, id, true, null, ct);
                return await _mail.AddressAsync(_user.CompanyId, id, ct);
            }
            var from = await Box(fromId);
            var to = await Box(toId);
            if (from == null || to == null) return;
            await _mail.SendAsync(_user.CompanyId, fromId, new CollabSendInput { Automated = true,To = new() { to }, Subject = subject, Html = html }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Ontology action: email to {User} not sent: {Message}", toId, ex.Message);
        }
    }
}
