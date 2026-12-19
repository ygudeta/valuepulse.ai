using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Approvals;

public sealed class ApprovalException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

/// <summary>Who is calling: the company always comes from the token.</summary>
public sealed record ApprovalCaller(long UserId, long CompanyId, bool IsService, ClaimsPrincipal Principal);

public sealed record EvidenceInput(string? Label, string? Type, string? Ref);
public sealed record ApprovalInput(string? Title, string? Why, string? Kind, string? Risk, string? Action, List<EvidenceInput>? Evidence,
    List<long>? ApproverUserIds, List<long>? ApproverRoleIds, DateTime? ExpiresAt, string? RequestKey);
public sealed record DecisionInput(string? Comment, bool AcknowledgeUnopened = false);

public sealed record ApprovalItem(long Id, string Title, string Kind, string Risk, string Status, string Agent, long AgentId,
    DateTime CreatedAt, DateTime ExpiresAt, bool Used, bool CanDecide, bool MyAgent, bool ViewOnly, string? DecidedBy, DateTime? DecidedAt);
public sealed record EvidenceView(int Index, string Label, string Type, bool CanOpen, string? Name, bool Opened);
public sealed record ThreadEntry(DateTime At, string Type, string? Who, string? Text);
public sealed record ApprovalView(long Id, string Title, string Why, string Kind, string Risk, string Action, string Status, string Agent, long AgentId,
    DateTime CreatedAt, DateTime ExpiresAt, bool Used, DateTime? UsedAt, string? DecidedBy, DateTime? DecidedAt, string? Comment, string? Delegate,
    bool CanDecide, bool ViewOnly, bool Mine, int Version, List<EvidenceView> Evidence, List<ThreadEntry> History);

/// <summary>
/// Approval requests: an agent asks, a person decides. Every rule is checked here, on the server: who may see, who may
/// decide (never the requester or any integration), expiry (always means not approved), and a yes that is tied to the
/// exact action and used once. Each step goes to the request's history and the audit log.
/// </summary>
public sealed class ApprovalService
{
    public static readonly string[] Kinds = { "spec", "merge", "data_access", "write_send", "spend", "other" };
    private static readonly string[] Risks = { "low", "medium", "high" };
    private static readonly string[] EvidenceTypes = { "file", "product", "page", "link" };
    private const int MaxPending = 50;

    private readonly AppDbContext _db;
    private readonly IApprovalPeople _people;
    private readonly IApprovalNotifier _notify;
    private readonly IApprovalEvidence _evidence;
    private readonly AccessEventLog _audit;
    private readonly string _app;

    private readonly Notifications.NotificationEmitter? _centre;
    private readonly Auth.AgentBudgetService? _budgets;

    public ApprovalService(AppDbContext db, IApprovalPeople people, IApprovalNotifier notify, IApprovalEvidence evidence, AccessEventLog audit, IConfiguration cfg,
        Notifications.NotificationEmitter? centre = null, Auth.AgentBudgetService? budgets = null)
    {
        _db = db; _people = people; _notify = notify; _evidence = evidence; _audit = audit; _centre = centre; _budgets = budgets;
        _app = (cfg["Collab:AppUrl"] ?? "").TrimEnd('/');
    }

    // columns without a time zone come back "unspecified": say UTC, or a browser would read them as local time
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? Utc(DateTime? d) => d == null ? null : Utc(d.Value);

    private static ApprovalException NotFound() => new(404, "not_found", "Not found.");
    private static List<EvidenceInput> EvidenceOf(ApprovalRequestDb r) => JsonSerializer.Deserialize<List<EvidenceInput>>(r.EvidenceJson) ?? new();
    private static bool Named(ApprovalRequestDb r) => r.ApproverUserIds.Count > 0 || r.ApproverRoleIds.Count > 0;
    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>Could this account decide this request? Also the only people it may be delegated to.</summary>
    private static bool Eligible(ApprovalRequestDb r, ApprovalPerson? p, ServicePrincipalDB? sp) =>
        p is { IsPerson: true, CanDecide: true } && p.Id != r.RequesterUserId &&
        (Named(r)
            ? r.ApproverUserIds.Contains(p.Id) || r.ApproverRoleIds.Any(p.RoleIds.Contains)
            : sp != null && (sp.OwnerUserId == p.Id || sp.SupervisorUserId == p.Id));

    // a stored delegation gives no right of its own: a delegate who stops being eligible loses it
    private static bool MayDecide(ApprovalRequestDb r, ApprovalPerson? p, ServicePrincipalDB? sp, bool isService) =>
        !isService && Eligible(r, p, sp);

    // ------------------------------------------------------------------ audit

    private async Task LogAsync(ApprovalRequestDb r, long? userId, string type, string? text = null, bool allowed = true, CancellationToken ct = default)
    {
        _db.ApprovalEvents.Add(new ApprovalEventDb { RequestId = r.Id, CompanyId = r.CompanyId, UserId = userId, Type = type, Text = text == null ? null : Clip(text, 2000) });
        await _db.SaveChangesAsync(ct);
        // the audit log gets what happened, never the request's content or evidence
        await _audit.WriteAsync(r.CompanyId, "approval", r.Id.ToString(), userId, "approval." + type, allowed, null,
            detail: $"kind {r.Kind}, risk {r.Risk}, status {r.Status}", collapse: false, ct: ct);
    }

    private async Task<ApprovalException> RefuseAsync(ApprovalRequestDb r, long userId, int status, string code, string message, CancellationToken ct)
    {
        await LogAsync(r, userId, "refused", message, allowed: false, ct: ct);
        return new ApprovalException(status, code, message);
    }

    private async Task SaveChangeAsync(ApprovalRequestDb r, CancellationToken ct)
    {
        r.Version++;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ApprovalException(409, "changed", "The request changed while you were answering. Reload it."); }
    }

    private async Task ExpireIfDueAsync(ApprovalRequestDb r, CancellationToken ct)
    {
        if (r.Status != "pending" || r.ExpiresAt > DateTime.UtcNow) return;
        r.Status = "expired";
        try { await SaveChangeAsync(r, ct); }
        catch (ApprovalException) { await _db.Entry(r).ReloadAsync(ct); return; }   // someone else got there first
        await LogAsync(r, null, "expired", "Expired: not approved", ct: ct);
    }

    /// <summary>Closes every pending request past its deadline (background job).</summary>
    public async Task<int> ExpireDueAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var due = await _db.ApprovalRequests.Where(r => r.Status == "pending" && r.ExpiresAt <= now).Take(200).ToListAsync(ct);
        foreach (var r in due) await ExpireIfDueAsync(r, ct);
        return due.Count;
    }

    // ------------------------------------------------------------------ create

    public async Task<(long Id, bool Created)> CreateAsync(ApprovalCaller c, ApprovalInput input, CancellationToken ct)
    {
        var me = (await _people.LoadAsync(c.CompanyId, new[] { c.UserId })).GetValueOrDefault(c.UserId);
        if (me is not { Active: true, CanRequest: true }) throw new ApprovalException(403, "forbidden", "You don't have the 'Ask for approval' permission.");

        var key = string.IsNullOrWhiteSpace(input.RequestKey) ? null : input.RequestKey.Trim();
        if (key?.Length > 120) throw Bad("requestKey can be up to 120 characters.");
        Task<ApprovalRequestDb?> SameKeyAsync() => _db.ApprovalRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.CompanyId == c.CompanyId && r.RequesterUserId == c.UserId && r.RequestKey == key, ct);
        if (key != null && await SameKeyAsync() is { } same) return (same.Id, false);

        var title = input.Title?.Trim() ?? "";
        var why = input.Why?.Trim() ?? "";
        var action = (input.Action ?? "").Replace("\r\n", "\n").Trim();
        var kind = input.Kind?.Trim().ToLowerInvariant() ?? "";
        var risk = input.Risk?.Trim().ToLowerInvariant() ?? "";
        if (title.Length is 0 or > 200) throw Bad("A title of up to 200 characters is required.");
        if (why.Length is 0 or > 2000) throw Bad("Say why, in up to 2,000 characters.");
        if (action.Length is 0 or > 4000) throw Bad("The exact action is required, up to 4,000 characters.");
        if (!Kinds.Contains(kind)) throw Bad($"kind must be one of: {string.Join(", ", Kinds)}.");
        // budget raises are made only through CreateSpendRequestAsync (the agent's owner, from the agent page); never from free text
        if (action.TrimStart().StartsWith("agent-budget", StringComparison.OrdinalIgnoreCase))
            throw Bad("This action is reserved for the agent budget page.");
        if (!Risks.Contains(risk)) throw Bad("risk must be low, medium or high.");
        if (risk == "low" && kind is "spend" or "write_send") risk = "medium";

        if (input.ExpiresAt is not { } at) throw Bad("expiresAt is required.");
        var expires = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
        var ahead = expires - DateTime.UtcNow;
        // a few seconds' grace so "now + 1 minute" from a client is accepted
        if (ahead < TimeSpan.FromSeconds(55) || ahead > TimeSpan.FromDays(30)) throw Bad("expiresAt must be between 1 minute and 30 days ahead.");

        var evidence = input.Evidence ?? new();
        if (evidence.Count > 20) throw Bad("Up to 20 evidence items.");
        foreach (var e in evidence)
        {
            if (string.IsNullOrWhiteSpace(e.Label) || e.Label.Length > 200 || e.Ref == null || e.Ref.Length > 1000 || !EvidenceTypes.Contains(e.Type))
                throw Bad("Each evidence item needs a label, a type (file, product, page or link) and a ref.");
            if (!await _evidence.ExistsAsync(c.CompanyId, e.Type!, e.Ref, ct))
                throw Bad(e.Type == "link" ? "Evidence links must be https." : $"Evidence '{e.Label}' wasn't found in your company.");
        }

        if (await _db.ApprovalRequests.CountAsync(r => r.CompanyId == c.CompanyId && r.RequesterUserId == c.UserId && r.Status == "pending" && r.ExpiresAt > DateTime.UtcNow, ct) >= MaxPending)
            throw Bad($"{MaxPending} requests are already waiting. Withdraw some or wait for decisions.");

        var row = new ApprovalRequestDb
        {
            CompanyId = c.CompanyId, RequesterUserId = c.UserId, Title = title, Why = why, Kind = kind, Risk = risk, Action = action,
            EvidenceJson = JsonSerializer.Serialize(evidence), ExpiresAt = expires, RequestKey = key,
            ApproverUserIds = input.ApproverUserIds?.Distinct().ToList() ?? new(), ApproverRoleIds = input.ApproverRoleIds?.Distinct().ToList() ?? new(),
        };
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == c.UserId && p.CompanyId == c.CompanyId, ct);
        var everyone = await _people.LoadAsync(c.CompanyId);
        var approvers = everyone.Values.Where(p => Eligible(row, p, sp)).OrderBy(p => p.Id).ToList();
        if (approvers.Count == 0)
            throw Bad(Named(row)
                ? "Nobody named can approve this: an approver must be an active person with 'Approve agent requests', not the requester."
                : "Nobody can approve this: name an approver, or give the agent an owner or supervisor with 'Approve agent requests'.");

        _db.ApprovalRequests.Add(row);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (key != null)
        {
            // another call with this key saved between the lookup and here: answer with its request, which it also announces
            _db.Entry(row).State = EntityState.Detached;
            if (await SameKeyAsync() is { } first) return (first.Id, false);
            throw;
        }
        await LogAsync(row, c.UserId, "created", row.Title, ct: ct);
        foreach (var p in approvers) await NotifyAsync(row, me, p, ct);
        return (row.Id, true);
    }

    private static ApprovalException Bad(string message) => new(400, "invalid", message);

    private async Task NotifyAsync(ApprovalRequestDb r, ApprovalPerson? agent, ApprovalPerson to, CancellationToken ct)
    {
        var link = $"{_app}/approvals/{r.Id}";
        // A link only. Nothing the request's author wrote goes into a notice: chat reads mention syntax and links from the text.
        var who = (agent?.Name ?? "An agent").Replace("@", "").Replace("[", "").Replace("]", "");
        var line = $"{who} asks for your approval ({r.Risk} risk).";
        // the notification centre points at the request; the decision stays on its own page
        if (_centre != null)
            await _centre.EmitAsync(new Notifications.NotifyEvent(r.CompanyId, "approval", "approval", r.Id.ToString(), "asked", r.RequesterUserId,
                $"{who} asks for your approval", $"{Clip(r.Title, 150)} · {r.Risk} risk", new[] { to.Id }));
        var chat = await _notify.ChatAsync(r.CompanyId, r.RequesterUserId, to.Id, $"{line}\nOpen the request: {link}", ct);
        // a send that failed half-way must not leave unsaved rows behind for the next save to trip over
        if (chat != null) _db.ChangeTracker.Clear();
        await LogAsync(r, r.RequesterUserId, "notified", $"Chat to {to.Name}: {(chat == null ? "sent" : "failed: " + chat)}", chat == null, ct);
        var mail = await _notify.MailAsync(r.CompanyId, r.RequesterUserId, to.Id, $"Approval needed from {who}", line, link, ct);
        if (mail != null) _db.ChangeTracker.Clear();
        await LogAsync(r, r.RequesterUserId, "notified", $"Email to {to.Name}: {(mail == null ? "sent" : "failed: " + mail)}", mail == null, ct);
    }

    // ------------------------------------------------------------------ read

    private sealed record Loaded(ApprovalRequestDb Row, ServicePrincipalDB? Agent, ApprovalPerson? Me, bool CanDecide, bool Mine, bool Supervises);

    private async Task<Loaded> LoadAsync(ApprovalCaller c, long id, CancellationToken ct)
    {
        var r = await _db.ApprovalRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == c.CompanyId, ct) ?? throw NotFound();
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == r.RequesterUserId && p.CompanyId == c.CompanyId, ct);
        var me = (await _people.LoadAsync(c.CompanyId, new[] { c.UserId })).GetValueOrDefault(c.UserId);
        var mine = r.RequesterUserId == c.UserId;
        var supervises = !c.IsService && me is { IsPerson: true } && sp != null && (sp.OwnerUserId == c.UserId || sp.SupervisorUserId == c.UserId);
        var decide = MayDecide(r, me, sp, c.IsService);
        if (!mine && !supervises && !decide) throw NotFound();   // existence isn't revealed
        await ExpireIfDueAsync(r, ct);
        return new Loaded(r, sp, me, decide, mine, supervises);
    }

    /// <summary>Which products' pending ontology actions the caller may decide (for the inbox).</summary>
    public Func<long, Task<bool>> ActionDecider(ApprovalCaller c, Func<long, Task<bool>> mayUpdateProduct) =>
        ActionInbox.MayDecide(_db, c.CompanyId, c.UserId, mayUpdateProduct);

    public async Task<List<ApprovalItem>> ListAsync(ApprovalCaller c, CancellationToken ct)
    {
        if (c.IsService) throw new ApprovalException(403, "forbidden", "The inbox is for people.");
        await ExpireDueAsync(ct);
        var me = (await _people.LoadAsync(c.CompanyId, new[] { c.UserId })).GetValueOrDefault(c.UserId);
        if (me is not { IsPerson: true }) return new();
        var sps = await _db.ServicePrincipals.AsNoTracking().Where(p => p.CompanyId == c.CompanyId).ToDictionaryAsync(p => p.UserId, ct);
        var watched = sps.Values.Where(p => p.OwnerUserId == c.UserId || p.SupervisorUserId == c.UserId).Select(p => p.UserId).ToHashSet();
        var rows = await InScope(_db.ApprovalRequests.AsNoTracking(), c.CompanyId, c.UserId, watched.ToList()).ToListAsync(ct);
        var visible = rows.Select(r => (r, decide: MayDecide(r, me, sps.GetValueOrDefault(r.RequesterUserId), false), mine: watched.Contains(r.RequesterUserId)))
            .Where(x => x.decide || x.mine).ToList();
        var names = await NamesAsync(c.CompanyId, visible.SelectMany(x => new[] { x.r.RequesterUserId, x.r.DecidedBy ?? 0 }), ct);
        return visible.Select(x => new ApprovalItem(x.r.Id, x.r.Title, x.r.Kind, x.r.Risk, x.r.Status, names.GetValueOrDefault(x.r.RequesterUserId, "Unknown"),
                x.r.RequesterUserId, Utc(x.r.CreatedAt), Utc(x.r.ExpiresAt), x.r.UsedAt != null, x.decide && x.r.Status == "pending", x.mine, !x.decide,
                x.r.DecidedBy == null ? null : names.GetValueOrDefault(x.r.DecidedBy.Value), Utc(x.r.DecidedAt)))
            .OrderBy(i => i.ExpiresAt).ThenBy(i => i.CreatedAt).ToList();
    }

    /// <summary>
    /// The rows one person could see, filtered in the database so nothing in scope is cut off by other people's requests.
    /// MayDecide still has the last word on who decides.
    /// </summary>
    public static IQueryable<ApprovalRequestDb> InScope(IQueryable<ApprovalRequestDb> q, long companyId, long userId, List<long> watched) =>
        q.Where(r => r.CompanyId == companyId && (watched.Contains(r.RequesterUserId) || r.DelegateUserId == userId
            || r.ApproverUserIds.Contains(userId) || r.ApproverRoleIds.Count > 0));   // which roles match is MayDecide's job

    private async Task<Dictionary<long, string>> NamesAsync(long companyId, IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await _db.Users.AsNoTracking().Where(u => u.CompanyId == companyId && list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name ?? "", ct);
    }

    /// <summary>One request. <paramref name="wait"/> (0..30 seconds) holds the answer until the status or thread changes.</summary>
    public async Task<ApprovalView> GetAsync(ApprovalCaller c, long id, int wait, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        var r = x.Row;
        if (wait > 0 && r.Status == "pending")
        {
            var until = DateTime.UtcNow.AddSeconds(Math.Min(wait, 30));
            var version = r.Version;
            while (DateTime.UtcNow < until && r.Version == version)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750), ct);
                await _db.Entry(r).ReloadAsync(ct);
                await ExpireIfDueAsync(r, ct);
            }
        }

        if (x.Mine && r.Status is "approved" or "rejected" or "expired"
            && !await _db.ApprovalEvents.AnyAsync(e => e.RequestId == id && e.Type == "decision_delivered", ct))
            await LogAsync(r, c.UserId, "decision_delivered", $"The agent received the decision: {r.Status}", ct: ct);
        if (!x.Mine && x.CanDecide && !await _db.ApprovalEvents.AnyAsync(e => e.RequestId == id && e.Type == "opened" && e.UserId == c.UserId, ct))
            await LogAsync(r, c.UserId, "opened", ct: ct);

        var events = await _db.ApprovalEvents.AsNoTracking().Where(e => e.RequestId == id).OrderBy(e => e.Id).ToListAsync(ct);
        var names = await NamesAsync(c.CompanyId, events.Select(e => e.UserId ?? 0).Append(r.RequesterUserId).Append(r.DecidedBy ?? 0).Append(r.DelegateUserId ?? 0), ct);
        var evidence = new List<EvidenceView>();
        var i = 0;
        foreach (var e in EvidenceOf(r))
        {
            var state = await _evidence.CheckAsync(c.CompanyId, c.Principal, c.UserId, e.Type!, e.Ref!, ct);
            var opened = events.Any(v => v.Type == "evidence_opened" && v.UserId == c.UserId && v.Text == i.ToString());
            evidence.Add(new EvidenceView(i++, e.Label!, e.Type!, state.CanOpen, state.CanOpen ? state.Name : null, opened));
        }
        return new ApprovalView(r.Id, r.Title, r.Why, r.Kind, r.Risk, r.Action, r.Status, names.GetValueOrDefault(r.RequesterUserId, "Unknown"), r.RequesterUserId,
            Utc(r.CreatedAt), Utc(r.ExpiresAt), r.UsedAt != null, Utc(r.UsedAt), r.DecidedBy == null ? null : names.GetValueOrDefault(r.DecidedBy.Value), Utc(r.DecidedAt), r.Comment,
            r.DelegateUserId == null ? null : names.GetValueOrDefault(r.DelegateUserId.Value),
            x.CanDecide && r.Status == "pending", !x.CanDecide && !x.Mine, x.Mine, r.Version, evidence,
            events.Select(e => new ThreadEntry(Utc(e.AtUtc), e.Type, e.UserId == null ? null : names.GetValueOrDefault(e.UserId.Value),
                e.Type == "evidence_opened" && int.TryParse(e.Text, out var n) && n < evidence.Count ? evidence[n].Label : e.Text)).ToList());
    }

    /// <summary>Opens one evidence item with the viewer's own access and records it.</summary>
    public async Task<string> OpenEvidenceAsync(ApprovalCaller c, long id, int index, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        var items = EvidenceOf(x.Row);
        if (index < 0 || index >= items.Count) throw NotFound();
        var state = await _evidence.CheckAsync(c.CompanyId, c.Principal, c.UserId, items[index].Type!, items[index].Ref!, ct);
        if (!state.CanOpen || state.Url == null) throw await RefuseAsync(x.Row, c.UserId, 403, "cannot_open", "You can't open this", ct);
        await LogAsync(x.Row, c.UserId, "evidence_opened", index.ToString(), ct: ct);
        return state.Url;
    }

    // ------------------------------------------------------------------ talk, delegate, decide

    public async Task MessageAsync(ApprovalCaller c, long id, string? text, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        var t = text?.Trim() ?? "";
        if (t.Length is 0 or > 2000) throw Bad("Write a message of up to 2,000 characters.");
        if (!x.Mine && !x.CanDecide) throw await RefuseAsync(x.Row, c.UserId, 403, "forbidden", "You can view this request but not reply to it.", ct);
        if (x.Row.Status != "pending") throw new ApprovalException(409, "closed", "The request is closed.");
        await SaveChangeAsync(x.Row, ct);
        await LogAsync(x.Row, c.UserId, x.Mine ? "reply" : "question", t, ct: ct);
    }

    public async Task<List<object>> DelegatesAsync(ApprovalCaller c, long id, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        if (!x.CanDecide) return new();
        return (await _people.LoadAsync(c.CompanyId)).Values
            .Where(p => p.Id != c.UserId && Eligible(x.Row, p, x.Agent))
            .OrderBy(p => p.Name).Select(p => (object)new { id = p.Id, name = p.Name }).ToList();
    }

    public async Task DelegateAsync(ApprovalCaller c, long id, long toUserId, string? note, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        var r = x.Row;
        if (!x.CanDecide) throw await RefuseAsync(r, c.UserId, 403, "forbidden", "Only an approver of this request can delegate it.", ct);
        if (r.Status != "pending") throw new ApprovalException(409, "closed", "The request is closed.");
        if (note?.Length > 2000) throw Bad("The note can be up to 2,000 characters.");
        var people = await _people.LoadAsync(c.CompanyId, new[] { toUserId, r.RequesterUserId });
        var to = people.GetValueOrDefault(toUserId);
        if (toUserId == c.UserId || !Eligible(r, to, x.Agent))
            throw await RefuseAsync(r, c.UserId, 400, "invalid", "Delegate only to another person who can approve this request.", ct);
        r.DelegateUserId = toUserId;
        await SaveChangeAsync(r, ct);
        await LogAsync(r, c.UserId, "delegated", $"Delegated to {to!.Name}{(string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim())}", ct: ct);
        await NotifyAsync(r, people.GetValueOrDefault(r.RequesterUserId), to, ct);
    }

    public async Task DecideAsync(ApprovalCaller c, long id, bool approve, DecisionInput input, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        var r = x.Row;
        if (!x.CanDecide)
            throw await RefuseAsync(r, c.UserId, 403, "forbidden",
                c.IsService ? "Agents and integrations can never approve or reject." : "You aren't an approver of this request.", ct);
        if (r.Status != "pending") throw new ApprovalException(409, r.Status == "expired" ? "expired" : "closed",
            r.Status == "expired" ? "Expired: not approved." : "The request is already closed.");
        var comment = input.Comment?.Trim();
        if (comment?.Length > 2000) throw Bad("The comment can be up to 2,000 characters.");
        if (string.IsNullOrEmpty(comment) && (!approve || r.Risk == "high"))
            throw await RefuseAsync(r, c.UserId, 400, "comment_required", approve ? "Write a comment to approve a high risk request." : "Write a comment to reject.", ct);
        if (approve && r.Risk == "high")
        {
            var opened = await _db.ApprovalEvents.AsNoTracking().Where(e => e.RequestId == id && e.UserId == c.UserId && e.Type == "evidence_opened")
                .Select(e => e.Text).ToListAsync(ct);
            var i = 0;
            var unopenable = 0;
            foreach (var e in EvidenceOf(r))
            {
                var state = await _evidence.CheckAsync(c.CompanyId, c.Principal, c.UserId, e.Type!, e.Ref!, ct);
                if (!state.CanOpen) unopenable++;
                else if (!opened.Contains(i.ToString()))
                    throw await RefuseAsync(r, c.UserId, 400, "evidence_unopened", $"Open \"{e.Label}\" before approving a high risk request.", ct);
                i++;
            }
            if (unopenable > 0 && !input.AcknowledgeUnopened)
                throw await RefuseAsync(r, c.UserId, 400, "acknowledge_required", "Confirm that there is evidence you can't open.", ct);
        }
        r.Status = approve ? "approved" : "rejected";
        r.DecidedBy = c.UserId;
        r.DecidedAt = DateTime.UtcNow;
        r.Comment = string.IsNullOrEmpty(comment) ? null : comment;
        await SaveChangeAsync(r, ct);
        await LogAsync(r, c.UserId, r.Status, r.Comment, ct: ct);
        // a Spend request for an agent's budget: an approval raises the limit, and the person who asked is told either way
        if (r.Kind == "spend" && _budgets != null) await _budgets.OnSpendDecidedAsync(r, approve);
    }

    /// <summary>
    /// A Spend request made by an agent's owner (a person) for more budget. The owner needs no 'Ask for approval' permission
    /// for this; the approvers are the people who can approve agent requests, never the owner.
    /// </summary>
    public async Task<long> CreateSpendRequestAsync(long companyId, long ownerId, string title, string why, string action, CancellationToken ct)
    {
        var everyone = await _people.LoadAsync(companyId);
        var me = everyone.GetValueOrDefault(ownerId);
        if (me is not { IsPerson: true }) throw new ApprovalException(403, "forbidden", "Only an active person can ask for more budget.");
        var approvers = everyone.Values.Where(p => p.IsPerson && p.CanDecide && p.Id != ownerId).OrderBy(p => p.Id).ToList();
        if (approvers.Count == 0) throw Bad("Nobody can approve a Spend request: someone needs the 'Approve agent requests' permission.");
        var row = new ApprovalRequestDb
        {
            CompanyId = companyId, RequesterUserId = ownerId, Title = Clip(title.Trim(), 200), Why = Clip(why.Trim(), 2000), Kind = "spend", Risk = "medium",
            Action = Clip(action, 4000), EvidenceJson = "[]", ExpiresAt = DateTime.UtcNow.AddDays(14),
            ApproverUserIds = approvers.Select(p => p.Id).ToList(), ApproverRoleIds = new(),
        };
        _db.ApprovalRequests.Add(row);
        await _db.SaveChangesAsync(ct);
        await LogAsync(row, ownerId, "created", row.Title, ct: ct);
        foreach (var p in approvers) await NotifyAsync(row, me, p, ct);
        return row.Id;
    }

    // ------------------------------------------------------------------ the requester

    private async Task<ApprovalRequestDb> OwnAsync(ApprovalCaller c, long id, CancellationToken ct)
    {
        var x = await LoadAsync(c, id, ct);
        if (!x.Mine) throw await RefuseAsync(x.Row, c.UserId, 403, "forbidden", "Only the requester can do this.", ct);
        if (x.Me is not { Active: true, CanRequest: true }) throw new ApprovalException(403, "forbidden", "You don't have the 'Ask for approval' permission.");
        return x.Row;
    }

    /// <summary>Consumes an approval, once, for exactly the action that was approved and before its deadline.</summary>
    public async Task UseAsync(ApprovalCaller c, long id, string? action, CancellationToken ct)
    {
        var r = await OwnAsync(c, id, ct);
        var same = (action ?? "").Replace("\r\n", "\n").Trim() == r.Action;
        var (code, message) =
            r.Status == "expired" ? ("expired", "Expired: not approved.") :
            r.Status != "approved" ? ("not_approved", "This request isn't approved.") :
            !same ? ("action_changed", "The action differs from the one approved. Ask again.") :
            r.UsedAt != null ? ("already_used", "This approval was already used.") :
            r.ExpiresAt <= DateTime.UtcNow ? ("expired", "The deadline passed before the approval was used.") : ((string?)null, (string?)null);
        if (code != null) throw await RefuseAsync(r, c.UserId, 409, code, message!, ct);
        r.UsedAt = DateTime.UtcNow;
        await SaveChangeAsync(r, ct);
        await LogAsync(r, c.UserId, "used", ct: ct);
    }

    public async Task WithdrawAsync(ApprovalCaller c, long id, CancellationToken ct)
    {
        var r = await OwnAsync(c, id, ct);
        if (r.Status != "pending") throw new ApprovalException(409, "closed", "Only a pending request can be withdrawn.");
        r.Status = "withdrawn";
        await SaveChangeAsync(r, ct);
        await LogAsync(r, c.UserId, "withdrawn", ct: ct);
    }
}

/// <summary>Marks overdue requests expired, so the history and audit log say so even if nobody looks.</summary>
public sealed class ApprovalExpiryWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ApprovalExpiryWorker> _log;
    public ApprovalExpiryWorker(IServiceScopeFactory scopes, ILogger<ApprovalExpiryWorker> log) { _scopes = scopes; _log = log; }

    private DateTime _dueSweptAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ApprovalService>().ExpireDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning("Approvals: expiry pass failed: {Message}", ex.Message); }
            await SweepWorkDueAsync(stoppingToken);
        }
    }

    /// <summary>The work tracker's due-date reminders ride on this worker, every five minutes.</summary>
    private async Task SweepWorkDueAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _dueSweptAt < TimeSpan.FromMinutes(5)) return;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            await ValuePulse.Backend.API.Services.WorkTracker.WorkTrackerService.SweepDueAsync(db, DateTime.UtcNow, ct);
            _dueSweptAt = DateTime.UtcNow;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { _log.LogWarning("Work: due-date pass failed: {Message}", ex.Message); }
    }
}
