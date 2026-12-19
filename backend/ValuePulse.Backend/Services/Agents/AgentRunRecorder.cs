using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Agents;

/// <summary>What one step records. Metadata only: there is nowhere to put a body, a secret or a result row.</summary>
public sealed record AgentStep(string Kind, string Outcome = "ok", string? Tool = null, string? TargetKind = null, string? TargetId = null,
    string? ErrorCode = null, int? DurationMs = null, int? Rows = null, int? InputTokens = null, int? OutputTokens = null, decimal? CostUsd = null);

/// <summary>Fixed words for steps. An error is always one of these codes, never the exception's text.</summary>
public static class AgentStepWords
{
    public const string Claimed = "claimed", Call = "call", Approval = "approval", Reply = "reply";
    public const string Ok = "ok", Failed = "failed", Refused = "refused";
    public const string NotAllowed = "not_allowed", Error = "failed", InvalidInput = "invalid_input", ReplyRefused = "reply_refused";

    /// <summary>The step outcome for an audit result ("denied", "failed" or null for success).</summary>
    public static string OutcomeOf(string? failure) => failure == "denied" ? Refused : failure != null ? Failed : Ok;
    public static string? CodeOf(string? failure) => failure == "denied" ? NotAllowed : failure != null ? Error : null;
}

/// <summary>
/// The one place steps are written. Callers are the server's own handlers of an agent's authenticated requests (claim,
/// tool call, API call, approval request, reply); nothing an agent sends can add, change or hide a step. A step belongs
/// to the event the agent is working on (claimed, lease still running); without one nothing is recorded. It never throws:
/// the agent's work must not fail because its trace could not be kept.
/// </summary>
public sealed class AgentRunRecorder
{
    public const int KeepDays = 30;
    private static readonly Regex Safe = new("^[A-Za-z0-9_.:/-]{1,80}$", RegexOptions.Compiled);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AgentRunRecorder>? _log;

    public AgentRunRecorder(IServiceScopeFactory scopes, ILogger<AgentRunRecorder>? log = null) { _scopes = scopes; _log = log; }

    public async Task RecordAsync(long companyId, long agentId, AgentStep s, long? eventId = null)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            var id = eventId ?? await db.AgentEvents.AsNoTracking()
                .Where(e => e.CompanyId == companyId && e.AgentId == agentId && e.State == "in_progress" && (e.LeaseUntil == null || e.LeaseUntil > now))
                .OrderByDescending(e => e.ClaimedAt).Select(e => (long?)e.Id).FirstOrDefaultAsync();
            if (id == null) return;
            // the event must be this agent's, in this company: an id is never taken on trust
            if (!await db.AgentEvents.AsNoTracking().AnyAsync(e => e.Id == id && e.CompanyId == companyId && e.AgentId == agentId)) return;
            var next = (await db.AgentRunSteps.Where(x => x.CompanyId == companyId && x.EventId == id).MaxAsync(x => (int?)x.Sequence) ?? 0) + 1;
            db.AgentRunSteps.Add(new AgentRunStepDb
            {
                CompanyId = companyId, AgentId = agentId, EventId = id.Value, Sequence = next, Kind = s.Kind,
                Tool = s.Tool is { } t && Safe.IsMatch(t) ? t : s.Tool == null ? null : "unknown",
                TargetKind = Clip(s.TargetKind, 24), TargetId = Clip(s.TargetId, 64),
                Outcome = s.Outcome, ErrorCode = s.ErrorCode is { } c && Safe.IsMatch(c) && c.Length <= 32 ? c : s.ErrorCode == null ? null : AgentStepWords.Error,
                DurationMs = s.DurationMs, Rows = s.Rows, InputTokens = s.InputTokens, OutputTokens = s.OutputTokens, CostUsd = s.CostUsd,
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { _log?.LogWarning(ex, "Could not record an agent step"); }
    }

    private static string? Clip(string? s, int max) => s == null ? null : s.Length > max ? s[..max] : s;

    /// <summary>Steps older than 30 days go; a batch at a time, so a long backlog never holds the queue's tick.</summary>
    public static async Task<int> PurgeAsync(AppDbContext db, CancellationToken ct)
    {
        var old = DateTime.UtcNow.AddDays(-KeepDays);
        var stale = await db.AgentRunSteps.Where(x => x.CreatedAt < old).OrderBy(x => x.CreatedAt).Take(1000).ToListAsync(ct);
        if (stale.Count == 0) return 0;
        db.AgentRunSteps.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
        return stale.Count;
    }
}
