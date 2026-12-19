using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Agents;

/// <summary>What one step records. Metadata only: there is nowhere to put a body, a secret or a result row.</summary>
public sealed record AgentStep(string Kind, string Outcome = "ok", string? Tool = null, string? TargetKind = null, string? TargetId = null,
    string? ErrorCode = null, int? DurationMs = null, int? Rows = null, int? InputTokens = null, int? OutputTokens = null, decimal? CostUsd = null,
    DateTime? UsageFrom = null);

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
            // model use the server itself logged for this agent while the call ran; never a figure the agent sent
            if (s.UsageFrom is { } from && s.InputTokens == null && s.OutputTokens == null && s.CostUsd == null
                && scope.ServiceProvider.GetService<ValuePulse.Backend.API.Services.Auth.AgentSpend>() is { } spend
                && await spend.UsageBetweenAsync(companyId, agentId, from, now) is { } u)
                s = s with { InputTokens = u.Input, OutputTokens = u.Output, CostUsd = u.Cost };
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

/// <summary>
/// What a tool call touched and how many rows came back, read on the server from the call's arguments and result.
/// Count-only by construction: it returns a kind, an id (a key: letters, digits, '-' and '_' only) and a count, so no value from
/// a result row, no answer text and no argument text can reach a step.
/// </summary>
public static class AgentToolMeta
{
    /// <summary>Arrays that hold a result's rows, in the shapes the tools answer with.</summary>
    private static readonly string[] RowArrays = { "rows", "items", "results", "data", "top" };

    public static (string? Kind, string? Id, int? Rows) Of(string? tool, JsonElement args, JsonObject? result)
    {
        string? kind = null, id = null;
        int? rows = null;
        string? Arg(string k) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(k, out var v)
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null) : null;
        if (Ref(Arg("product_id")) is { } product && long.TryParse(product, out _)) (kind, id) = ("product", product);
        try
        {
            if (result?["isError"]?.GetValue<bool>() != true && result?["content"]?[0]?["text"]?.GetValue<string>() is { } text)
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                rows = Count(root);
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var i) && Ref(i.ValueKind == JsonValueKind.String ? i.GetString() : i.GetRawText()) is { } made)
                {
                    if (tool == "create_dashboard") (kind, id) = ("bi_board", made);
                    else if (tool is "create_document" or "create_deck") (kind, id) = ("document", made);
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { /* the row count is a convenience */ }
        if (tool == "update_document" && Arg("kind") is "document" or "deck" && Ref(Arg("id")) is { } doc2) (kind, id) = ("document", doc2);
        return (kind, id, rows);
    }

    /// <summary>How many rows: the array's length, or that of the first row array in the object (one level down for "ranking").</summary>
    private static int? Count(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root.GetArrayLength();
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in RowArrays)
            if (root.TryGetProperty(name, out var r) && r.ValueKind == JsonValueKind.Array) return r.GetArrayLength();
        return root.TryGetProperty("ranking", out var ranking) && ranking.ValueKind == JsonValueKind.Object ? Count(ranking) : null;
    }

    private static readonly Regex Key = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);

    /// <summary>An id is kept only when it looks like a key (a number, a GUID, a store key): never free text from a payload.</summary>
    private static string? Ref(string? s) => s != null && Key.IsMatch(s) ? s : null;
}
