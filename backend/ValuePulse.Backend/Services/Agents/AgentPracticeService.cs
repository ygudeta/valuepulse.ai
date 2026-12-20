using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Agents;

/// <summary>
/// Practice runs: saved sample requests are sent to the agent as events with source "practice", answered through the
/// ordinary event API, and judged by <see cref="AgentPracticeChecks"/> from the reply and the server-written timeline.
/// An agent that gives no answer is "not_run", never passed. Rate limit and budget are the agent's own and apply.
/// </summary>
public sealed class AgentPracticeService
{
    public const int MaxCases = 25, MaxRuns = 20, NoClaimMinutes = 2, MaxName = 120, MaxRequest = 2000;
    public const string Running = "running", Passed = "passed", Failed = "failed", NotRun = "not_run";

    private readonly AppDbContext _db;
    private readonly AgentEventService _events;
    public AgentPracticeService(AppDbContext db, AgentEventService events) { _db = db; _events = events; }

    // ---- cases ----

    public sealed record CaseInput(string? Name, string? Request, List<PracticeCheck>? Checks);

    public async Task<AgentPracticeCaseDb> SaveCaseAsync(long companyId, long agentId, long by, long? caseId, CaseInput input, CancellationToken ct)
    {
        var name = (input.Name ?? "").Trim();
        var request = (input.Request ?? "").Trim();
        if (name.Length == 0 || name.Length > MaxName) throw new AgentException(400, $"Give the case a name of up to {MaxName} characters.");
        if (request.Length == 0 || request.Length > MaxRequest) throw new AgentException(400, $"Write the sample request, up to {MaxRequest} characters.");
        var (checks, error) = AgentPracticeChecks.Parse(input.Checks);
        if (checks == null) throw new AgentException(400, error!);
        AgentPracticeCaseDb c;
        if (caseId == null)
        {
            if (await _db.AgentPracticeCases.CountAsync(x => x.CompanyId == companyId && x.AgentId == agentId, ct) >= MaxCases)
                throw new AgentException(409, $"An agent can have up to {MaxCases} sample requests.");
            _db.AgentPracticeCases.Add(c = new AgentPracticeCaseDb { CompanyId = companyId, AgentId = agentId, CreatedBy = by });
        }
        else c = await _db.AgentPracticeCases.FirstOrDefaultAsync(x => x.Id == caseId && x.CompanyId == companyId && x.AgentId == agentId, ct)
            ?? throw new AgentException(404, "Sample request not found.");
        (c.Name, c.Request, c.ChecksJson, c.UpdatedAt) = (name, request, JsonSerializer.Serialize(checks, AgentPracticeChecks.Web), DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        return c;
    }

    public async Task DeleteCaseAsync(long companyId, long agentId, long caseId, CancellationToken ct)
    {
        var c = await _db.AgentPracticeCases.FirstOrDefaultAsync(x => x.Id == caseId && x.CompanyId == companyId && x.AgentId == agentId, ct)
            ?? throw new AgentException(404, "Sample request not found.");
        _db.AgentPracticeCases.Remove(c);
        await _db.SaveChangesAsync(ct);
    }

    // ---- runs ----

    /// <summary>Queues one practice event per case. A case that cannot be asked right now is "not_run" with the reason.</summary>
    public async Task<AgentPracticeRunDb> StartAsync(long companyId, long agentId, long by, CancellationToken ct)
    {
        var cases = await _db.AgentPracticeCases.Where(c => c.CompanyId == companyId && c.AgentId == agentId).OrderBy(c => c.Id).ToListAsync(ct);
        if (cases.Count == 0) throw new AgentException(409, "Add a sample request first.");
        await _events.ExpireAsync(agentId, ct);
        var open = await _db.AgentPracticeResults.Where(r => r.AgentId == agentId && r.State == Running).Select(r => r.RunId).Distinct().ToListAsync(ct);
        foreach (var id in open) await RefreshAsync(companyId, agentId, id, ct);
        if (await _db.AgentPracticeResults.AnyAsync(r => r.AgentId == agentId && r.State == Running, ct))
            throw new AgentException(409, "A practice run is still going. Wait for it to finish.");

        var run = new AgentPracticeRunDb { CompanyId = companyId, AgentId = agentId, StartedBy = by };
        _db.AgentPracticeRuns.Add(run);
        await _db.SaveChangesAsync(ct);
        var blocked = await WhyNotAsync(companyId, agentId, ct);
        foreach (var c in cases)
        {
            var result = new AgentPracticeResultDb { CompanyId = companyId, AgentId = agentId, RunId = run.Id, CaseId = c.Id, CaseName = c.Name, ChecksJson = c.ChecksJson };
            if (blocked != null) (result.State, result.Reason, result.FinishedAt) = (NotRun, blocked, DateTime.UtcNow);
            // a case whose text was purged has nothing to ask; the owner types it again to run it
            else if (c.Request == AgentEventService.Purged) (result.State, result.Reason, result.FinishedAt) = (NotRun, PurgedReason, DateTime.UtcNow);
            else
            {
                var e = new AgentEventDb
                {
                    CompanyId = companyId, AgentId = agentId, Source = PracticeMode.Source, RequesterId = null, RequesterName = "Practice",
                    Summary = ("Practice: " + c.Name) is { Length: > 500 } s ? s[..500] : "Practice: " + c.Name,
                    Payload = c.Request, ChainId = Guid.NewGuid(), Step = 0,
                };
                _db.AgentEvents.Add(e);
                await _db.SaveChangesAsync(ct);
                result.EventId = e.Id;
            }
            _db.AgentPracticeResults.Add(result);
        }
        await _db.SaveChangesAsync(ct);
        await PruneAsync(companyId, agentId, ct);
        await _events.Audit(companyId, agentId, by, "practice_run", $"run {run.Id}");
        return run;
    }

    /// <summary>Why this agent cannot answer now, in fixed words; null when it can.</summary>
    private async Task<string?> WhyNotAsync(long companyId, long agentId, CancellationToken ct)
    {
        var p = await _db.AgentProfiles.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == agentId && a.CompanyId == companyId && a.Enabled, ct);
        if (p == null || !await _db.Users.AnyAsync(u => u.Id == agentId && u.CompanyId == companyId && u.Status == "active", ct)) return "agent is switched off";
        if (p.Paused) return "paused by an admin";
        if (await _events.BudgetHeldAsync(companyId, agentId)) return "budget reached";
        return null;
    }

    private async Task PruneAsync(long companyId, long agentId, CancellationToken ct)
    {
        var old = await _db.AgentPracticeRuns.Where(r => r.CompanyId == companyId && r.AgentId == agentId).OrderByDescending(r => r.Id).Skip(MaxRuns).Select(r => r.Id).ToListAsync(ct);
        if (old.Count == 0) return;
        _db.AgentPracticeResults.RemoveRange(await _db.AgentPracticeResults.Where(r => old.Contains(r.RunId)).ToListAsync(ct));
        _db.AgentPracticeRuns.RemoveRange(await _db.AgentPracticeRuns.Where(r => old.Contains(r.Id)).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Settles every case of the run whose event reached an end, and every one that can no longer be answered.</summary>
    public async Task RefreshAsync(long companyId, long agentId, long runId, CancellationToken ct)
    {
        var open = await _db.AgentPracticeResults.Where(r => r.RunId == runId && r.AgentId == agentId && r.CompanyId == companyId && r.State == Running).OrderBy(r => r.Id).ToListAsync(ct);
        if (open.Count == 0) return;
        await _events.ExpireAsync(agentId, ct);
        var ids = open.Where(r => r.EventId != null).Select(r => r.EventId!.Value).ToList();
        var events = await _db.AgentEvents.Where(e => ids.Contains(e.Id) && e.AgentId == agentId).ToDictionaryAsync(e => e.Id, ct);
        var blocked = await WhyNotAsync(companyId, agentId, ct);
        var p = await _db.AgentProfiles.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == agentId, ct);
        var room = p == null ? 0 : await _events.RoomAsync(p, ct);
        foreach (var r in open)
        {
            if (r.EventId is not long eid || !events.TryGetValue(eid, out var e)) { Settle(r, NotRun, "the request is gone"); continue; }
            switch (e.State)
            {
                case "done": await FinishAsync(r, e, ct); break;
                case "failed":
                    Settle(r, NotRun, e.Error?.StartsWith("The agent did not finish", StringComparison.Ordinal) == true ? "agent did not finish in time" : "agent ended the request with an error");
                    break;
                case "dismissed": Settle(r, NotRun, "the request was dismissed"); break;
                case "pending" when e.FirstClaimedAt == null:
                    var why = blocked ?? (room-- <= 0 ? "rate limit reached" : DateTime.UtcNow - e.CreatedAt > TimeSpan.FromMinutes(NoClaimMinutes) ? "agent did not answer" : null);
                    if (why == null) break;
                    // never handed out later: a verdict must belong to the run that asked
                    e.State = "dismissed"; e.Version++; e.UpdatedAt = DateTime.UtcNow;
                    Settle(r, NotRun, why);
                    break;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    private static void Settle(AgentPracticeResultDb r, string state, string? reason)
    {
        r.State = state;
        r.Reason = reason;
        r.FinishedAt = DateTime.UtcNow;
    }

    private async Task FinishAsync(AgentPracticeResultDb r, AgentEventDb e, CancellationToken ct)
    {
        var steps = await _db.AgentRunSteps.AsNoTracking().Where(s => s.EventId == e.Id && s.AgentId == e.AgentId).OrderBy(s => s.Sequence).ToListAsync(ct);
        var timeline = steps.Select(s => new PracticeStep(s.Kind, s.Tool, s.Outcome)).ToList();
        var results = AgentPracticeChecks.Evaluate(AgentPracticeChecks.Read(r.ChecksJson), e.Reply, timeline);
        r.CheckResultsJson = JsonSerializer.Serialize(results, AgentPracticeChecks.Web);
        r.Reply = e.Reply is { Length: > 8000 } text ? text[..8000] : e.Reply;
        r.RefusedJson = JsonSerializer.Serialize(steps.Where(s => s.ErrorCode == PracticeMode.Code).Select(s => s.Tool ?? "request").ToList());
        Settle(r, results.All(x => x.Passed) ? Passed : Failed, null);
    }

    // ---- 30-day purge ----

    /// <summary>The words a purged case gives as its reason when a run reaches it.</summary>
    public const string PurgedReason = "sample text removed after 30 days";

    /// <summary>
    /// Practice text keeps 30 days, like the event text it came from. A result's reply and check texts go 30 days after
    /// its run; its verdict, check kinds and pass/fail, refused tools and times stay, so the history still reads. A saved
    /// case is the owner's test input: its request and check texts go once it has been neither edited nor run for 30 days.
    /// Its name and check kinds stay, so the owner sees which case it was and can type the text again. A batch at a time,
    /// oldest first; a purged row (text equal to the marker) is never picked again.
    /// </summary>
    public static async Task<int> PurgeAsync(AppDbContext db, CancellationToken ct, int batch = 500)
    {
        var old = DateTime.UtcNow.AddDays(-30);
        var marker = AgentEventService.Purged;
        var results = await db.AgentPracticeResults.Where(r => r.CreatedAt < old && (r.Reply == null || r.Reply != marker))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Take(batch).ToListAsync(ct);
        foreach (var r in results)
        {
            r.Reply = marker;
            r.ChecksJson = Redact(r.ChecksJson);
            if (r.CheckResultsJson != null) r.CheckResultsJson = Redact(r.CheckResultsJson);
        }
        var cases = await db.AgentPracticeCases.Where(c => c.UpdatedAt < old && c.Request != marker
                && !db.AgentPracticeResults.Any(r => r.CaseId == c.Id && r.CreatedAt >= old))
            .OrderBy(c => c.UpdatedAt).ThenBy(c => c.Id).Take(batch).ToListAsync(ct);
        foreach (var c in cases)
        {
            c.Request = marker;
            c.ChecksJson = Redact(c.ChecksJson);
        }
        if (results.Count + cases.Count > 0) await db.SaveChangesAsync(ct);
        return results.Count + cases.Count;
    }

    /// <summary>Check texts (and the reasons that quote them) become the marker; kinds and pass/fail stay.</summary>
    private static string Redact(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(json, AgentPracticeChecks.Web);
            if (list == null) return "[]";
            var marker = JsonSerializer.SerializeToElement(AgentEventService.Purged);
            foreach (var item in list)
            {
                // only a check with owner text has text to lose; an approval check's reason is fixed words and stays
                if (!item.TryGetValue("text", out var text) || text.ValueKind != JsonValueKind.String) continue;
                item["text"] = marker;
                if (item.ContainsKey("reason")) item["reason"] = marker;
            }
            return JsonSerializer.Serialize(list, AgentPracticeChecks.Web);
        }
        catch (JsonException) { return "[]"; }
    }

    // ---- reading ----

    public static string ChangeOf(AgentPracticeResultDb now, AgentPracticeResultDb? before)
    {
        if (now.State == Running) return "";
        if (before == null) return "first_run";
        return (now.State, before.State) switch
        {
            (Passed, Passed) => "still_passing",
            (Passed, Failed) => "newly_passing",
            (Failed, Failed) => "still_failing",
            (Failed, Passed) => "newly_failing",
            (NotRun, Passed) => "not_run_now_passed_before",
            (NotRun, _) => "not_run",
            _ => "no_earlier_answer",
        };
    }

    public sealed record RunSummary(long Id, DateTime StartedAt, string Status, int Passed, int Failed, int NotRun, int Running);

    private static RunSummary Summary(AgentPracticeRunDb run, List<AgentPracticeResultDb> results)
    {
        var running = results.Count(r => r.State == Running);
        var notRun = results.Count(r => r.State == NotRun);
        return new(run.Id, DateTime.SpecifyKind(run.StartedAt, DateTimeKind.Utc), running > 0 ? "running" : notRun > 0 ? "incomplete" : "complete",
            results.Count(r => r.State == Passed), results.Count(r => r.State == Failed), notRun, running);
    }

    public async Task<List<RunSummary>> RunsAsync(long companyId, long agentId, CancellationToken ct)
    {
        var runs = await _db.AgentPracticeRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.AgentId == agentId).OrderByDescending(r => r.Id).Take(MaxRuns).ToListAsync(ct);
        var ids = runs.Select(r => r.Id).ToList();
        var results = (await _db.AgentPracticeResults.AsNoTracking().Where(r => ids.Contains(r.RunId)).ToListAsync(ct)).ToLookup(r => r.RunId);
        return runs.Select(r => Summary(r, results[r.Id].ToList())).ToList();
    }

    /// <summary>One run with each case's verdict, reply, refused attempts and the change since the run before it.</summary>
    public async Task<object?> RunAsync(long companyId, long agentId, long runId, CancellationToken ct)
    {
        await RefreshAsync(companyId, agentId, runId, ct);
        var run = await _db.AgentPracticeRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == companyId && r.AgentId == agentId, ct);
        if (run == null) return null;
        var results = await _db.AgentPracticeResults.AsNoTracking().Where(r => r.RunId == runId).OrderBy(r => r.Id).ToListAsync(ct);
        var before = await _db.AgentPracticeRuns.AsNoTracking().Where(r => r.AgentId == agentId && r.CompanyId == companyId && r.Id < runId).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var earlier = before == null ? new List<AgentPracticeResultDb>()
            : await _db.AgentPracticeResults.AsNoTracking().Where(r => r.RunId == before.Id).ToListAsync(ct);
        return new
        {
            summary = Summary(run, results),
            previousRunId = before?.Id,
            results = results.Select(r =>
            {
                var prev = earlier.FirstOrDefault(x => x.CaseId == r.CaseId);
                return new
                {
                    id = r.Id, caseId = r.CaseId, name = r.CaseName, state = r.State == Running ? "running" : r.State, reason = r.Reason,
                    eventId = r.EventId, reply = r.Reply,
                    checks = Json(r.CheckResultsJson) ?? AgentPracticeChecks.Read(r.ChecksJson).Select(c => new { kind = c.Kind, text = c.Text, passed = (bool?)null, reason = (string?)null }).ToList<object>(),
                    refused = Json(r.RefusedJson) ?? new List<object>(),
                    change = ChangeOf(r, prev),
                    previous = prev == null ? null : new { state = prev.State, reason = prev.Reason, reply = prev.Reply, checks = Json(prev.CheckResultsJson) },
                };
            }),
        };
    }

    private static List<object>? Json(string? json)
    {
        if (json == null) return null;
        try { return JsonSerializer.Deserialize<List<JsonElement>>(json)?.Select(x => (object)x).ToList(); }
        catch (JsonException) { return null; }
    }
}
