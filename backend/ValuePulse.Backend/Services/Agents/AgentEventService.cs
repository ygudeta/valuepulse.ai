using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cronos;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Agents;

public sealed class AgentException : Exception
{
    public int Status { get; }
    public AgentException(int status, string message) : base(message) => Status = status;
}

/// <summary>Where a new event comes from. Person, schedule and webhook start a chain; an agent continues one.</summary>
public sealed record AgentTrigger(string Source, long? RequesterId, string Summary, string? Text = null, string? Link = null,
    string? RefKind = null, string? RefId = null, string? RefParent = null, string? DeliveryId = null, string? BodyHash = null, string? SourceId = null);

/// <summary>
/// The agents' queue: events are recorded here when something an agent can already see asks for it; the agent claims
/// them (a lease), answers in the same place, and every step is audited.
/// </summary>
public sealed class AgentEventService
{
    public const int LoopStep = 5, MaxExpiries = 3, MaxLease = 300, MinLease = 10, MaxPayload = 64 * 1024;
    private readonly AppDbContext _db;
    private readonly AccessEventLog _audit;
    private readonly IServiceProvider _services;

    public const string SourceRemoved = "(the source was deleted)", Purged = "(removed after 30 days)", AccessLost = "(the agent no longer has access)";
    /// <summary>The event being answered right now: whatever that answer causes is its next step.</summary>
    private AgentEventDb? _answering;

    public AgentEventService(AppDbContext db, AccessEventLog audit, IServiceProvider services)
    {
        _db = db;
        _audit = audit;
        _services = services;
    }

    /// <summary>
    /// Runs work that follows something a person already did (sent, posted, saved). It must never make that action look
    /// failed, so errors are logged and the unsaved rows dropped.
    /// </summary>
    private async Task SafeAsync(string what, Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            foreach (var entry in _db.ChangeTracker.Entries<AgentEventDb>().Where(x => x.State is EntityState.Added or EntityState.Modified).ToList())
                entry.State = EntityState.Detached;
            _services.GetService<ILogger<AgentEventService>>()?.LogWarning(ex, "Agent trigger {What} failed", what);
        }
    }

    public Task Audit(long companyId, long agentId, long? by, string action, string detail, bool ok = true) =>
        _audit.WriteAsync(companyId, "agent", agentId.ToString(), by, "agent." + action, ok, "agent", detail: detail, collapse: false);

    private static bool On(AgentProfileDb p, string source) => source switch
    {
        "mention" or "message" => p.MentionOn,
        "email" => p.EmailOn,
        "invite" => p.InviteOn,
        "assignment" => p.AssignOn,
        "schedule" => p.ScheduleOn,
        "webhook" => p.WebhookOn,
        _ => false,
    };

    /// <summary>The agents of a company (switched on, account active).</summary>
    public async Task<List<AgentProfileDb>> AgentsAsync(long companyId, CancellationToken ct)
    {
        var agents = await _db.AgentProfiles.Where(a => a.CompanyId == companyId && a.Enabled).ToListAsync(ct);
        if (agents.Count == 0) return agents;
        var ids = agents.Select(a => a.UserId).ToList();
        var active = await _db.Users.Where(u => ids.Contains(u.Id) && u.CompanyId == companyId && u.Status == "active").Select(u => u.Id).ToListAsync(ct);
        return agents.Where(a => active.Contains(a.UserId)).ToList();
    }

    /// <summary>Records a wake-up, unless the trigger is off, the agent did it itself, or it is already there.</summary>
    public async Task<AgentEventDb?> EnqueueAsync(long companyId, long agentId, AgentTrigger t, CancellationToken ct = default)
    {
        var p = await _db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == agentId && a.CompanyId == companyId && a.Enabled, ct);
        if (p == null || !On(p, t.Source) || t.RequesterId == agentId) return null;
        if (!await _db.Users.AnyAsync(u => u.Id == agentId && u.CompanyId == companyId && u.Status == "active", ct)) return null;
        if (t.DeliveryId != null && await _db.AgentEvents.AnyAsync(e => e.AgentId == agentId && e.Source == t.Source && e.DeliveryId == t.DeliveryId, ct)) return null;
        // the delivery id header is not signed: a signed body seen before is a replay whatever id it arrives with
        if (t.BodyHash != null && await _db.AgentEvents.AnyAsync(e => e.AgentId == agentId && e.BodyHash == t.BodyHash, ct)) return null;

        var requester = t.RequesterId == null ? null
            : await _db.Users.Where(u => u.Id == t.RequesterId && u.CompanyId == companyId).Select(u => new { u.Name, u.Kind }).FirstOrDefaultAsync(ct);
        if (t.RequesterId != null && requester == null) return null; // never across companies

        var chain = Guid.NewGuid();
        var step = 0;
        long? parent = null;
        if (requester?.Kind == "service")
        {
            // a reply is caused by the event it answers; for other actions take what the agent is on (or was on in the
            // last 10 minutes), and of several the furthest along, so a chain can never restart itself
            var cause = _answering?.AgentId == t.RequesterId ? _answering : await CauseAsync(companyId, t.RequesterId!.Value, ct);
            step = cause == null ? 1 : cause.Step + 1;
            chain = cause?.ChainId ?? chain;
            parent = cause?.Id;
        }

        var text = t.Text ?? "";
        if (text.Length > MaxPayload) text = text[..MaxPayload];
        var e = new AgentEventDb
        {
            CompanyId = companyId, AgentId = agentId, Source = t.Source, RequesterId = t.RequesterId,
            RequesterName = requester?.Name ?? (t.Source == "schedule" ? "Schedule" : "Webhook"),
            Summary = t.Summary.Length > 500 ? t.Summary[..500] : t.Summary,
            Payload = text, Link = t.Link, RefKind = t.RefKind, RefId = t.RefId, RefParent = t.RefParent,
            DeliveryId = t.DeliveryId, BodyHash = t.BodyHash, SourceId = t.SourceId, ChainId = chain, Step = step, ParentEventId = parent,
        };
        if (step >= LoopStep) { e.State = "failed"; e.Error = "Loop stopped"; }
        _db.AgentEvents.Add(e);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (t.DeliveryId != null) // two copies arrived at once
        {
            _db.Entry(e).State = EntityState.Detached;
            return null;
        }
        await Audit(companyId, agentId, t.RequesterId, "received", $"event {e.Id}: {t.Source} from {e.RequesterName}");
        if (e.State == "failed") await Audit(companyId, agentId, null, "failed", $"event {e.Id}: Loop stopped at step {step}", false);
        return e;
    }

    private async Task<AgentEventDb?> CauseAsync(long companyId, long agentId, CancellationToken ct)
    {
        var mine = _db.AgentEvents.Where(e => e.CompanyId == companyId && e.AgentId == agentId && e.ClaimedAt != null);
        var recent = DateTime.UtcNow.AddMinutes(-10);
        return await mine.Where(e => e.State == "in_progress" || e.UpdatedAt > recent)
            .OrderByDescending(e => e.Step).ThenByDescending(e => e.ClaimedAt).FirstOrDefaultAsync(ct);
    }

    // ---- deleted, edited and old sources ----

    /// <summary>Takes the copied text off an event; one still waiting or claimed is dismissed.</summary>
    private static void Redact(AgentEventDb e, string note)
    {
        e.Payload = null;
        e.Summary = note;
        if (e.Reply != null) e.Reply = note;
        if (e.Error != null && e.Error != "Loop stopped") e.Error = note;
        // UpdatedAt stays: it says when the agent last worked on this, which CauseAsync relies on
        e.Version++;
    }

    /// <summary>A chat message, comment or meeting was deleted or cancelled: the copy goes with it.</summary>
    public Task OnSourceRemovedAsync(long companyId, string kind, string id) => SafeAsync("source removed", async () =>
    {
        var events = await _db.AgentEvents.Where(e => e.CompanyId == companyId && e.RefKind == kind && (e.RefId == id || e.SourceId == id)).ToListAsync();
        var dropped = new List<AgentEventDb>();
        foreach (var e in events)
        {
            if (e.State is "pending" or "in_progress") { e.State = "dismissed"; e.LeaseUntil = null; e.UpdatedAt = DateTime.UtcNow; dropped.Add(e); }
            Redact(e, SourceRemoved);
        }
        if (events.Count == 0) return;
        await _db.SaveChangesAsync();
        foreach (var e in dropped) await Audit(companyId, e.AgentId, null, "dismissed", $"event {e.Id}: source deleted");
    });

    /// <summary>The source was changed: the agent gets the current text, not what was there before.</summary>
    public Task OnSourceEditedAsync(long companyId, string kind, string id, string text) => SafeAsync("source edited", async () =>
    {
        var events = await _db.AgentEvents.Where(e => e.CompanyId == companyId && e.RefKind == kind && (e.SourceId == id || (e.SourceId == null && e.RefId == id)) && e.Payload != null).ToListAsync();
        foreach (var e in events)
        {
            var plain = Plain(text);
            e.Summary = plain.Length > 500 ? plain[..500] : plain;
            e.Payload = text.Length > MaxPayload ? text[..MaxPayload] : text;
            Touch(e);
        }
        if (events.Count > 0) await _db.SaveChangesAsync();
    });

    private async Task<bool> SourceGoneAsync(AgentEventDb e, CancellationToken ct)
    {
        switch (e.RefKind)
        {
            case "chat":
                var message = long.Parse(e.RefId!);
                return !await _db.CollabMessages.AnyAsync(m => m.Id == message && !m.Deleted, ct);
            case "comment":
                var source = Guid.Parse(e.SourceId ?? e.RefId!);
                return !await _db.WorkIqComments.AnyAsync(c => c.Id == source && c.DeletedAt == null, ct);
            case "meeting":
                var id = Guid.Parse(e.RefId!);
                var m = await _db.CollabMeetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                if (m == null) return true;
                if (m.Status != "cancelled") return false;
                var series = m.SeriesId ?? m.Id;
                return !await _db.CollabMeetings.AnyAsync(x => x.SeriesId == series && x.Status != "cancelled", ct);
            default:
                return false;
        }
    }

    /// <summary>Can the agent itself still see what the event is about? Mail is its own; schedules and webhooks have no source.</summary>
    private async Task<bool> AgentCanSeeAsync(AgentEventDb e, CancellationToken ct) => e.RefKind switch
    {
        "chat" => await CanSeeChannelAsync(e.CompanyId, e.AgentId, Guid.Parse(e.RefParent!), ct),
        "comment" => await CanOpenAsync(e.CompanyId, e.AgentId, Guid.Parse(e.RefParent!), ct),
        "meeting" => await InMeetingAsync(e.CompanyId, e.AgentId, Guid.Parse(e.RefId!), ct),
        _ => true,
    };

    /// <summary>
    /// Asked before an event is handed out, because access can change while it waits. False once the source is gone or
    /// the agent lost access to it; the request is then closed and its copied text removed.
    /// </summary>
    private async Task<bool> StillVisibleAsync(AgentEventDb e, CancellationToken ct)
    {
        if (await SourceGoneAsync(e, ct))
        {
            await OnSourceRemovedAsync(e.CompanyId, e.RefKind!, e.SourceId ?? e.RefId!);
            return false;
        }
        if (await AgentCanSeeAsync(e, ct)) return true;
        await SafeAsync("access lost", async () =>
        {
            var own = await OwnAsync(e.AgentId, e.Id, ct);
            own.State = "dismissed";
            own.LeaseUntil = null;
            own.UpdatedAt = DateTime.UtcNow;
            own.DeliveryId = null; // if access comes back (invited again), that is a new request
            Redact(own, AccessLost);
            await _db.SaveChangesAsync(ct);
            await Audit(own.CompanyId, own.AgentId, null, "dismissed", $"event {own.Id}: the agent lost access");
        });
        return false;
    }

    /// <summary>Claims that ran out go back to pending; the third one fails the event.</summary>
    public async Task ExpireAsync(long? agentId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var late = await _db.AgentEvents.Where(e => (agentId == null || e.AgentId == agentId) && e.State == "in_progress" && e.LeaseUntil < now).ToListAsync(ct);
        foreach (var e in late)
        {
            e.Expiries++;
            // a practice request is never given a second try: the answer would not be the same test
            e.State = e.Expiries >= MaxExpiries || e.Source == PracticeMode.Source ? "failed" : "pending";
            if (e.State == "failed") e.Error = e.Source == PracticeMode.Source ? "The agent did not finish in time" : "The agent did not finish in time (three times)";
            e.LeaseUntil = null;
            Touch(e);
        }
        if (late.Count == 0) return;
        await _db.SaveChangesAsync(ct);
        foreach (var e in late.Where(e => e.State == "failed")) await Audit(e.CompanyId, e.AgentId, null, "failed", $"event {e.Id}: {e.Error}", false);
    }

    private static void Touch(AgentEventDb e) { e.UpdatedAt = DateTime.UtcNow; e.Version++; }

    /// <summary>A step of the run timeline, written here by the server (never from what the agent says).</summary>
    private Task StepAsync(AgentEventDb e, AgentStep step) =>
        _services.GetService<AgentRunRecorder>() is { } recorder ? recorder.RecordAsync(e.CompanyId, e.AgentId, step, e.Id) : Task.CompletedTask;

    /// <summary>How many more events may be handed out for the first time this hour.</summary>
    public async Task<int> RoomAsync(AgentProfileDb p, CancellationToken ct)
    {
        var hour = DateTime.UtcNow.AddHours(-1);
        var used = await _db.AgentEvents.CountAsync(e => e.AgentId == p.UserId && e.FirstClaimedAt > hour, ct);
        return Math.Max(0, p.RatePerHour - used);
    }

    public const string BudgetReached = "Budget reached";

    /// <summary>Is this agent at 100 % of a budget limit? Its new events then wait (they stay pending, so they run again when
    /// the budget is raised or the period resets, with no further step).</summary>
    public async Task<bool> BudgetHeldAsync(long companyId, long agentId) =>
        _services.GetService<Auth.AgentBudgetService>() is { } budgets && await budgets.IsReachedAsync(companyId, agentId);

    /// <summary>Pending events the agent may work on now: none while paused or at its budget; new ones only within the rate limit.</summary>
    public async Task<List<AgentEventDb>> ReadyAsync(long agentId, CancellationToken ct)
    {
        await ExpireAsync(agentId, ct);
        var p = await _db.AgentProfiles.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == agentId && a.Enabled, ct);
        if (p == null || p.Paused) return new();
        if (await BudgetHeldAsync(p.CompanyId, agentId)) return new();
        var room = await RoomAsync(p, ct);
        // one request at a time across live and practice: while one is being practised only practice requests are listed,
        // and none is while a live request is being worked on, so a call is never in doubt about which request it belongs to
        var now = DateTime.UtcNow;
        var working = await _db.AgentEvents.AsNoTracking().Where(e => e.AgentId == agentId && e.State == "in_progress" && e.LeaseUntil > now).Select(e => e.Source).ToListAsync(ct);
        var practising = working.Contains(PracticeMode.Source);
        var busyLive = working.Any(s => s != PracticeMode.Source);
        var pending = await _db.AgentEvents.AsNoTracking()
            .Where(e => e.AgentId == agentId && e.State == "pending" && (practising ? e.Source == PracticeMode.Source : !busyLive || e.Source != PracticeMode.Source))
            .OrderBy(e => e.Id).Take(100).ToListAsync(ct);
        var live = new List<AgentEventDb>();
        foreach (var e in pending)
        {
            if (live.Count == 20) break;
            if (await StillVisibleAsync(e, ct) && (e.FirstClaimedAt != null || room-- > 0)) live.Add(e);
        }
        return live;
    }

    /// <summary>The agent's own event, or 404 (another agent's is never admitted to exist).</summary>
    private async Task<AgentEventDb> OwnAsync(long agentId, long id, CancellationToken ct) =>
        await _db.AgentEvents.FirstOrDefaultAsync(e => e.Id == id && e.AgentId == agentId, ct) ?? throw new AgentException(404, "Event not found.");

    /// <summary>The settings of an agent that is switched on; a switched-off one may not work on its queue.</summary>
    private async Task<AgentProfileDb> RequireOnAsync(long agentId, CancellationToken ct) =>
        await _db.AgentProfiles.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == agentId && a.Enabled, ct)
        ?? throw new AgentException(403, "This integration is not switched on as an AI agent.");

    public async Task<AgentEventDb> ClaimAsync(long agentId, long id, int? leaseSeconds, CancellationToken ct)
    {
        await ExpireAsync(agentId, ct);
        var e = await OwnAsync(agentId, id, ct);
        if (e.State != "pending") throw new AgentException(409, "This event is not waiting to be claimed.");
        var p = await RequireOnAsync(agentId, ct);
        if (p.Paused) throw new AgentException(409, "This agent is paused by an admin.");
        if (await BudgetHeldAsync(p.CompanyId, agentId)) throw new AgentException(409, "Budget reached: this agent's new events wait until its budget is raised or the period resets.");
        if (!await StillVisibleAsync(e, ct)) throw new AgentException(409, "What this event was about is no longer available to this agent.");
        var soon = DateTime.UtcNow;
        var others = _db.AgentEvents.Where(x => x.AgentId == agentId && x.Id != e.Id && x.State == "in_progress" && x.LeaseUntil > soon);
        if (e.Source == PracticeMode.Source)
        {
            if (await others.AnyAsync(ct)) throw new AgentException(409, "Finish the request you are working on first: a practice request is answered on its own.");
        }
        else if (await others.AnyAsync(x => x.Source == PracticeMode.Source, ct))
            throw new AgentException(409, "A practice request is being answered: live requests wait until it is done.");
        if (e.FirstClaimedAt == null && await RoomAsync(p, ct) == 0) throw new AgentException(429, "Rate limit reached; try again later.");
        var now = DateTime.UtcNow;
        e.State = "in_progress";
        e.Reply = null; // an answer that was cut off before may be given again
        e.ClaimedAt = now;
        e.FirstClaimedAt ??= now;
        e.LeaseUntil = now.AddSeconds(Math.Clamp(leaseSeconds ?? MaxLease, MinLease, MaxLease));
        Touch(e);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new AgentException(409, "Someone else claimed this event."); }
        await Audit(e.CompanyId, agentId, agentId, "claimed", $"event {e.Id}");
        await StepAsync(e, new AgentStep(AgentStepWords.Claimed));
        return e;
    }

    private static void RequireClaimed(AgentEventDb e)
    {
        if (e.State != "in_progress") throw new AgentException(409, "Claim the event first.");
    }

    private async Task FinishAsync(AgentEventDb e, string state, string? error, CancellationToken ct)
    {
        e.State = state;
        e.Error = error is { Length: > 500 } ? error[..500] : error;
        e.LeaseUntil = null;
        Touch(e);
        await _db.SaveChangesAsync(ct);
        // the reason stays on the event, where it is removed with the rest of the text; the audit log is kept longer
        await Audit(e.CompanyId, e.AgentId, e.AgentId, state, $"event {e.Id}", state != "failed");
        await NotifyRequesterAsync(e, state);
    }

    /// <summary>The person who asked hears that the agent finished, or why it failed (one short line, never a stack trace or data).</summary>
    private async Task NotifyRequesterAsync(AgentEventDb e, string state)
    {
        if (state is not ("done" or "failed") || e.RequesterId is not long asked || asked == e.AgentId) return;
        if (_services.GetService<Notifications.NotificationEmitter>() is not { } centre) return;
        var name = await _db.Users.AsNoTracking().Where(u => u.Id == e.AgentId).Select(u => u.Name).FirstOrDefaultAsync() ?? "An agent";
        string? detail;
        if (state == "done") detail = e.Summary;
        else
        {
            var line = (e.Error ?? "").Split('\n', 2)[0].Trim();
            detail = line.Length > 160 ? line[..160] : line;
        }
        await centre.EmitAsync(new Notifications.NotifyEvent(e.CompanyId, state == "done" ? "agent_finished" : "agent_failed", "agent_event", e.Id.ToString(),
            state, e.AgentId, state == "done" ? $"{name} finished" : $"{name} failed", detail, new[] { asked }));
    }

    public async Task DoneAsync(long agentId, long id, CancellationToken ct)
    {
        await ExpireAsync(agentId, ct);
        var e = await OwnAsync(agentId, id, ct);
        await RequireOnAsync(agentId, ct);
        RequireClaimed(e);
        await FinishAsync(e, "done", null, ct);
    }

    public async Task FailAsync(long agentId, long id, string? reason, CancellationToken ct)
    {
        await ExpireAsync(agentId, ct);
        var e = await OwnAsync(agentId, id, ct);
        await RequireOnAsync(agentId, ct);
        RequireClaimed(e);
        await FinishAsync(e, "failed",string.IsNullOrWhiteSpace(reason) ? "No reason given" : reason.Trim(), ct);
    }

    /// <summary>Answers where the request was made, and nowhere else.</summary>
    public async Task<AgentEventDb> ReplyAsync(long agentId, long id, string? text, string? response, CancellationToken ct)
    {
        await ExpireAsync(agentId, ct);
        var e = await OwnAsync(agentId, id, ct);
        await RequireOnAsync(agentId, ct);
        RequireClaimed(e);
        text = (text ?? "").Trim();
        if (text.Length == 0 && e.RefKind != "meeting") throw new AgentException(400, "Write a reply.");
        if (text.Length > 8000) throw new AgentException(400, "Replies are limited to 8,000 characters.");
        if (e.Reply != null) throw new AgentException(409, "This event is already being answered.");

        // reserve the event before anything is sent, so two calls cannot both deliver and the claim cannot run out
        // while the answer is on its way
        e.Reply = e.RefKind == "meeting" ? $"{response}{(text.Length > 0 ? ": " + text : "")}" : text;
        e.LeaseUntil = DateTime.UtcNow.AddSeconds(MaxLease);
        Touch(e);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new AgentException(409, "This event is already being answered."); }

        _answering = e;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { e.ReplyLink = await DeliverReplyAsync(e, text, response, ct); }
        catch (Exception ex) when (ex is AgentException { Status: 403 } or CollabException { Status: 403 or 404 } or WorkIqException)
        {
            e.Reply = null;
            await StepAsync(e, new AgentStep(AgentStepWords.Reply, AgentStepWords.Refused, ErrorCode: AgentStepWords.ReplyRefused, DurationMs: (int)clock.ElapsedMilliseconds));
            await FinishAsync(e, "failed", "Reply refused: " + ex.Message, ct);
            throw new AgentException(403, ex.Message);
        }
        catch
        {
            e.Reply = null; // nothing was sent: the agent may try again
            Touch(e);
            await _db.SaveChangesAsync(CancellationToken.None);
            await StepAsync(e, new AgentStep(AgentStepWords.Reply, AgentStepWords.Failed, ErrorCode: AgentStepWords.Error, DurationMs: (int)clock.ElapsedMilliseconds));
            throw;
        }
        finally { _answering = null; }
        await StepAsync(e, new AgentStep(AgentStepWords.Reply, DurationMs: (int)clock.ElapsedMilliseconds));
        await Audit(e.CompanyId, agentId, agentId, "replied", $"event {e.Id}");
        await FinishAsync(e, "done", null, ct);
        return e;
    }

    /// <summary>Can the requester still see the chat conversation?</summary>
    private async Task<bool> CanSeeChannelAsync(long companyId, long userId, Guid channelId, CancellationToken ct)
    {
        var c = await _db.CollabChannels.FirstOrDefaultAsync(x => x.Id == channelId && x.CompanyId == companyId, ct);
        return c != null && ((c.Kind == "channel" && !c.Private) || await _db.CollabChannelMembers.AnyAsync(m => m.ChannelId == channelId && m.UserId == userId, ct));
    }

    private async Task<string?> DeliverReplyAsync(AgentEventDb e, string text, string? response, CancellationToken ct)
    {
        const string gone = "The person who asked can no longer see this.";
        // a practice answer stays on the event: nothing is delivered, whatever else the event says
        if (e.Source == PracticeMode.Source) return null;
        switch (e.RefKind)
        {
            case "chat":
            {
                var messageId = long.Parse(e.RefId!);
                var channelId = Guid.Parse(e.RefParent!);
                if (!await _db.CollabMessages.AnyAsync(m => m.Id == messageId && !m.Deleted, ct)
                    || (e.RequesterId is long r && !await CanSeeChannelAsync(e.CompanyId, r, channelId, ct)))
                    throw new AgentException(403, gone);
                await _services.GetRequiredService<CollabChatService>().PostAsync(e.CompanyId, e.AgentId, channelId, new CollabPostInput { Body = text, ParentId = messageId }, ct);
                return e.Link;
            }
            case "comment":
            {
                var fileId = Guid.Parse(e.RefParent!);
                if (e.RequesterId is long r) await _services.GetRequiredService<WorkIqService>().RequireAsync(e.CompanyId, r, fileId, WorkIqService.Commenter, ct);
                await _services.GetRequiredService<WorkIqComments>().CreateAsync(e.CompanyId, e.AgentId, fileId, new WorkIqComments.CreateInput { Text = text, ParentId = Guid.Parse(e.RefId!) }, ct);
                return e.Link;
            }
            case "meeting":
            {
                if (response is not ("accepted" or "declined" or "tentative")) throw new AgentException(400, "Answer accepted, declined or tentative.");
                await _services.GetRequiredService<CollabService>().RespondAsync(e.CompanyId, e.AgentId, Guid.Parse(e.RefId!), response, ct);
                return e.Link;
            }
            case "mail":
            {
                var to = await _db.CollabMailboxes.Where(b => b.CompanyId == e.CompanyId && b.UserId == e.RequesterId).Select(b => b.Address).FirstOrDefaultAsync(ct)
                    ?? throw new AgentException(403, "The sender no longer has a mailbox.");
                var subject = e.Summary.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? e.Summary : "Re: " + e.Summary;
                var html = "<p>" + System.Net.WebUtility.HtmlEncode(text).Replace("\n", "<br>") + "</p>";
                await _services.GetRequiredService<CollabMailService>().SendAsync(e.CompanyId, e.AgentId,
                    new CollabSendInput { To = new() { to }, Subject = subject, Html = html, InReplyTo = e.RefId }, ct);
                return e.Link;
            }
            default:
                return null; // schedule and webhook: the text stays on the event
        }
    }

    // ---- sources ----

    /// <summary>A chat message: agents @mentioned who are in the conversation, and agents in a direct message.</summary>
    public Task OnChatAsync(CollabChannelDb c, CollabMessageDb m) => SafeAsync("chat", () => ChatAsync(c, m, CancellationToken.None));

    private async Task ChatAsync(CollabChannelDb c, CollabMessageDb m, CancellationToken ct)
    {
        var agents = await AgentsAsync(c.CompanyId, ct);
        if (agents.Count == 0) return;
        var members = await _db.CollabChannelMembers.Where(x => x.ChannelId == c.Id).Select(x => x.UserId).ToListAsync(ct);
        foreach (var a in agents.Where(a => members.Contains(a.UserId)))
        {
            var mentioned = m.MentionIds?.Contains($",{a.UserId},") == true;
            if (!mentioned && c.Kind != "dm") continue;
            await EnqueueAsync(c.CompanyId, a.UserId, new AgentTrigger(c.Kind == "dm" ? "message" : "mention", m.UserId, Plain(m.Body), m.Body,
                $"/collab/chat?c={c.Id}&m={m.ParentId ?? m.Id}", "chat", m.Id.ToString(), c.Id.ToString()), ct);
        }
    }

    /// <summary>Mentions are stored as @[Name](user:1): show the name.</summary>
    public static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"@\[([^\]]+)\]\([a-z]+:[^)]+\)", "@$1");

    /// <summary>Mail sent in ValuePulse to an agent's address. Mail from outside never gets here.</summary>
    public Task OnMailAsync(long companyId, long senderId, IEnumerable<string> recipients, string? messageId, string subject, string body) =>
        SafeAsync("mail", () => MailAsync(companyId, senderId, recipients, messageId, subject, body, CancellationToken.None));

    private async Task MailAsync(long companyId, long senderId, IEnumerable<string> recipients, string? messageId, string subject, string body, CancellationToken ct)
    {
        var to = recipients.Select(r => r.ToLowerInvariant()).ToList();
        var boxes = await _db.CollabMailboxes.Where(b => b.CompanyId == companyId && to.Contains(b.Address)).Select(b => b.UserId).ToListAsync(ct);
        foreach (var agent in (await AgentsAsync(companyId, ct)).Where(a => boxes.Contains(a.UserId)))
            await EnqueueAsync(companyId, agent.UserId, new AgentTrigger("email", senderId, subject, body, "/collab/mail", "mail", messageId, null, messageId), ct);
    }

    /// <summary>A meeting with an agent among the guests (once per meeting or series).</summary>
    public Task OnMeetingAsync(CollabMeetingDb m) => SafeAsync("meeting", () => MeetingAsync(m, CancellationToken.None));

    /// <summary>A comment assigned to an agent that can open the file.</summary>
    public Task OnAssignedAsync(long companyId, long agentId, AgentTrigger t) =>
        SafeAsync("assignment", () => EnqueueAsync(companyId, agentId, t, CancellationToken.None));

    private async Task MeetingAsync(CollabMeetingDb m, CancellationToken ct)
    {
        var agents = await AgentsAsync(m.CompanyId, ct);
        if (agents.Count == 0) return;
        var guests = m.Attendees.Select(a => a.Email.ToLowerInvariant()).ToList();
        foreach (var a in agents)
        {
            var login = await _db.Users.Where(u => u.Id == a.UserId).Select(u => u.Email.ToLower()).FirstAsync(ct);
            var box = await _db.CollabMailboxes.Where(b => b.UserId == a.UserId).Select(b => b.Address).FirstOrDefaultAsync(ct);
            if (!guests.Contains(login) && (box == null || !guests.Contains(box.ToLowerInvariant()))) continue;
            var text = $"{m.Title}\nStarts {m.StartsAt:u}, ends {m.EndsAt:u}\n{m.Agenda}";
            var added = await EnqueueAsync(m.CompanyId, a.UserId, new AgentTrigger("invite", m.OrganizerUserId, m.Title,
                text, $"/collab/calendar?event={m.Id}", "meeting", m.Id.ToString(), null, (m.SeriesId ?? m.Id).ToString()), ct);
            if (added != null) continue;
            // already asked: keep that request's copy current
            var meetingId = m.Id.ToString();
            var waiting = await _db.AgentEvents.Where(e => e.AgentId == a.UserId && e.RefKind == "meeting" && e.RefId == meetingId && e.State == "pending" && e.Payload != null).ToListAsync(ct);
            foreach (var e in waiting) { e.Summary = m.Title.Length > 500 ? m.Title[..500] : m.Title; e.Payload = text; Touch(e); }
            if (waiting.Count > 0) await _db.SaveChangesAsync(ct);
        }
    }

    // ---- schedule and webhook ----

    /// <summary>The next run after now, or an error: five cron fields, so never more often than once a minute.</summary>
    public static DateTime NextRun(string cron, string? timeZone)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone);
            return CronExpression.Parse(cron).GetNextOccurrence(DateTime.UtcNow, zone) ?? throw new AgentException(400, "That schedule never runs.");
        }
        catch (CronFormatException) { throw new AgentException(400, "Use a five-field cron expression, for example 0 9 * * 1-5."); }
        catch (TimeZoneNotFoundException) { throw new AgentException(400, "Unknown time zone."); }
    }

    public Task<AgentEventDb?> RunScheduleAsync(AgentProfileDb p, long? by, CancellationToken ct) =>
        EnqueueAsync(p.CompanyId, p.UserId, new AgentTrigger("schedule", by, $"Scheduled run ({p.Cron ?? "run now"})", $"Cron: {p.Cron}\nTime zone: {p.TimeZone}"), ct);

    public async Task TickAsync(CancellationToken ct)
    {
        await ExpireAsync(null, ct);
        var now = DateTime.UtcNow;
        foreach (var p in await _db.AgentProfiles.Where(a => a.Enabled && a.ScheduleOn && a.Cron != null && a.NextRunAt <= now).ToListAsync(ct))
        {
            p.NextRunAt = NextRun(p.Cron!, p.TimeZone);
            await _db.SaveChangesAsync(ct);
            await RunScheduleAsync(p, null, ct);
        }
        // retention is counted in days: the scans run once an hour, not on every 10-second tick (no throttle registered = every call)
        var throttle = _services.GetService<AgentPurgeThrottle>();
        if (throttle != null && !throttle.Due()) return;
        await PurgeOldAsync(now, ct);
        throttle?.Done();
    }

    private async Task PurgeOldAsync(DateTime now, CancellationToken ct)
    {
        var old = now.AddDays(-30);
        // every copy of what was written goes, not only the payload. A row already redacted is never picked again, so
        // the oldest text still there is always reached.
        var stale = await _db.AgentEvents.Where(e => e.CreatedAt < old && (e.Payload != null
                || (e.Summary != Purged && e.Summary != SourceRemoved)
                || (e.Reply != null && e.Reply != Purged && e.Reply != SourceRemoved)
                || (e.Error != null && e.Error != "Loop stopped" && e.Error != Purged && e.Error != SourceRemoved)))
            .OrderBy(e => e.CreatedAt).Take(500).ToListAsync(ct);
        foreach (var e in stale) Redact(e, Purged);
        if (stale.Count > 0) await _db.SaveChangesAsync(ct);
        await AgentRunRecorder.PurgeAsync(_db, ct); // the run timeline keeps 30 days too
        await AgentPracticeService.PurgeAsync(_db, ct); // and so does practice text (results and idle sample requests)
    }

    public static bool SignatureOk(string secret, byte[] body, string? header)
    {
        if (header == null || !header.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) return false;
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(header[7..].Trim().ToLowerInvariant()));
    }

    // ---- receipts ----

    public static string Receipt(AgentEventDb e, bool paused, bool held = false) => e.State switch
    {
        "pending" => paused ? "Paused by an admin" : held ? BudgetReached : "Queued",
        "in_progress" => "Working",
        // a meeting has no thread for the answer, so the note is shown with the receipt
        "done" => e.RefKind == "meeting" && e.Reply != null && e.Reply != Purged ? "Done, " + e.Reply : "Done",
        "failed" => "Failed: " + e.Error,
        _ => e.Summary == AccessLost ? "Not run: the agent no longer has access" : "Dismissed",
    };

    /// <summary>Where-is-my-request chips, only for items the person can see.</summary>
    public async Task<Dictionary<string, List<object>>> ReceiptsAsync(long companyId, long userId, string kind, List<string> refs, CancellationToken ct)
    {
        var result = new Dictionary<string, List<object>>();
        refs = refs.Distinct().Take(200).ToList();
        // a repeating meeting is asked about once, for the series: every occurrence shows that request
        var series = new Dictionary<string, List<string>>();
        if (kind == "meeting")
        {
            var ids2 = refs.Select(r => Guid.TryParse(r, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
            foreach (var m in await _db.CollabMeetings.AsNoTracking().Where(m => m.CompanyId == companyId && ids2.Contains(m.Id) && m.SeriesId != null).ToListAsync(ct))
            {
                var key = m.SeriesId!.Value.ToString();
                if (!series.TryGetValue(key, out var list)) series[key] = list = new();
                list.Add(m.Id.ToString());
            }
        }
        var keys = series.Keys.ToList();
        var events = await _db.AgentEvents.AsNoTracking().Where(e => e.CompanyId == companyId && e.RefKind == kind && e.RefId != null
            && (refs.Contains(e.RefId) || (e.DeliveryId != null && keys.Contains(e.DeliveryId)))).ToListAsync(ct);
        var agents = await _db.AgentProfiles.AsNoTracking().Where(a => a.CompanyId == companyId).ToDictionaryAsync(a => a.UserId, ct);
        var ids = agents.Keys.ToList();
        var names = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var held = _services.GetService<Auth.AgentBudgetService>() is { } budgets
            ? await budgets.ReachedAsync(companyId, events.Where(e => e.State == "pending").Select(e => e.AgentId).Distinct().ToList())
            : new HashSet<long>();
        void Add(string r, long agentId, string state, string text)
        {
            if (!result.TryGetValue(r, out var list)) result[r] = list = new();
            list.Add(new { agent = names.GetValueOrDefault(agentId), state, text });
        }
        foreach (var e in events)
        {
            var visible = kind switch
            {
                "chat" => await CanSeeChannelAsync(companyId, userId, Guid.Parse(e.RefParent!), ct),
                "comment" => await CanOpenAsync(companyId, userId, Guid.Parse(e.RefParent!), ct),
                "meeting" => await InMeetingAsync(companyId, userId, Guid.Parse(e.RefId!), ct),
                _ => e.RequesterId == userId,
            };
            if (!visible) continue;
            var text = Receipt(e, agents.GetValueOrDefault(e.AgentId)?.Paused == true, held.Contains(e.AgentId));
            var shownOn = e.DeliveryId != null && series.TryGetValue(e.DeliveryId, out var occurrences) ? occurrences : new() { e.RefId! };
            foreach (var r in shownOn)
                if (r == e.RefId || await InMeetingAsync(companyId, userId, Guid.Parse(r), ct)) Add(r, e.AgentId, e.State, text);
        }
        if (kind != "chat") return result;
        // the sender is told when a mentioned agent is not in the channel
        var messageIds = refs.Select(r => long.TryParse(r, out var x) ? x : 0).Where(x => x > 0).ToList();
        var mine = await _db.CollabMessages.AsNoTracking().Where(m => messageIds.Contains(m.Id) && m.UserId == userId && m.MentionIds != null).ToListAsync(ct);
        foreach (var m in mine)
        {
            if (!await _db.CollabChannels.AnyAsync(c => c.Id == m.ChannelId && c.CompanyId == companyId, ct)) continue;
            foreach (var a in agents.Values.Where(a => a.Enabled && m.MentionIds!.Contains($",{a.UserId},")))
                if (!await _db.CollabChannelMembers.AnyAsync(x => x.ChannelId == m.ChannelId && x.UserId == a.UserId, ct))
                    Add(m.Id.ToString(), a.UserId, "not_member", "Not a member of this channel, so it was not woken");
        }
        return result;
    }

    private async Task<bool> CanOpenAsync(long companyId, long userId, Guid fileId, CancellationToken ct)
    {
        try { await _services.GetRequiredService<WorkIqService>().RequireAsync(companyId, userId, fileId, WorkIqService.Commenter, ct); return true; }
        catch (WorkIqException) { return false; }
    }

    private async Task<bool> InMeetingAsync(long companyId, long userId, Guid meetingId, CancellationToken ct)
    {
        var m = await _db.CollabMeetings.FirstOrDefaultAsync(x => x.Id == meetingId && x.CompanyId == companyId, ct);
        if (m == null) return false;
        if (m.OrganizerUserId == userId) return true;
        var mine = await _db.CollabMailboxes.Where(b => b.UserId == userId).Select(b => b.Address).ToListAsync(ct);
        mine.Add(await _db.Users.Where(u => u.Id == userId).Select(u => u.Email.ToLower()).FirstAsync(ct));
        return m.Attendees.Any(a => mine.Contains(a.Email, StringComparer.OrdinalIgnoreCase));
    }
}

/// <summary>Schedules, expired claims and old payloads.</summary>
public sealed class AgentScheduleWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AgentScheduleWorker> _log;
    public AgentScheduleWorker(IServiceScopeFactory scopes, ILogger<AgentScheduleWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AgentEventService>().TickAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log.LogWarning(ex, "Agent schedule tick failed"); }
        }
    }
}
