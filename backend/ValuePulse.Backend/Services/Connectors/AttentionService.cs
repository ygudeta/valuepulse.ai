using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services.DataQuality;

namespace ValuePulse.Backend.API.Services.Connectors;

public sealed class AttentionItem
{
    /// <summary>gmail | microsoft-365 | calendar | quality | shared</summary>
    public string Source { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Detail { get; set; }
    /// <summary>what to do: Reply, Review, Join, Fix, Open …</summary>
    public string? Action { get; set; }
    public DateTime? When { get; set; }
    public string? Url { get; set; }
    /// <summary>asked in PulseIQ when the item is clicked</summary>
    public string? Prompt { get; set; }
    /// <summary>opened in the app instead (thread id, table id)</summary>
    public string? OpenKind { get; set; }
    public string? OpenId { get; set; }
    public int Priority { get; set; }
}

/// <summary>
/// "Needs your attention" on the PulseIQ page: unread email that asks something of the person (triaged by a cheap
/// model), today's meetings, data-quality issues assigned to them, and chats shared with them they haven't opened.
/// Cached per person for a few minutes; every source is optional and failures only leave that source out.
/// </summary>
public sealed class AttentionService
{
    private static readonly ConcurrentDictionary<long, (DateTime At, List<AttentionItem> Items)> Cache = new();
    private readonly ConnectorService _connectors;
    private readonly OpenAIService _ai;
    private readonly ICurrentUserContext _user;
    private readonly ArangoGraphService _graph;
    private readonly AppDbContext _db;
    private readonly IServiceProvider _services;
    private readonly ILogger<AttentionService> _log;

    public AttentionService(ConnectorService connectors, OpenAIService ai, ICurrentUserContext user, ArangoGraphService graph, AppDbContext db,
        IServiceProvider services, ILogger<AttentionService> log)
    {
        _connectors = connectors; _ai = ai; _user = user; _graph = graph; _db = db; _services = services; _log = log;
    }

    public async Task<List<AttentionItem>> ListAsync(bool refresh, CancellationToken ct)
    {
        var uid = _user.UserId;
        if (!refresh && Cache.TryGetValue(uid, out var hit) && hit.At > DateTime.UtcNow.AddMinutes(-5)) return hit.Items;
        var items = new List<AttentionItem>();
        var apps = (await _connectors.MineAsync(_user.CompanyId, uid, ct)).Where(c => c.Status == "connected").ToList();

        // email that needs a reply or a decision
        var gmail = apps.FirstOrDefault(a => a.Provider == "gmail");
        if (gmail != null) items.AddRange(await Safe(() => MailAsync(gmail, ct)));

        // today's remaining meetings
        var cal = apps.FirstOrDefault(a => a.Provider is "google-calendar" or "microsoft-365");
        if (cal != null) items.AddRange(await Safe(() => MeetingsAsync(cal, ct)));

        items.AddRange(await Safe(QualityAsync));
        items.AddRange(await Safe(SharedAsync));

        var list = items.OrderByDescending(i => i.Priority).ThenBy(i => i.When ?? DateTime.MaxValue).Take(6).ToList();
        Cache[uid] = (DateTime.UtcNow, list);
        return list;
    }

    private async Task<List<AttentionItem>> Safe(Func<Task<List<AttentionItem>>> run)
    {
        try { return await run(); }
        catch (Exception ex) { _log.LogWarning(ex, "Attention source failed"); return new(); }
    }

    private async Task<List<AttentionItem>> MailAsync(Models.DB.UserConnectorDB gmail, CancellationToken ct)
    {
        var raw = await _connectors.CallAsync(gmail, "search_email", new JsonObject { ["query"] = "in:inbox is:unread category:primary newer_than:3d", ["max"] = 15 }, ct);
        if (raw.StartsWith("No emails")) return new();
        // a connection that can't be read is itself something to fix
        if (raw.StartsWith("TOOL ERROR")) return new() { Problem(gmail.Name, raw) };
        var prompt = new StringBuilder();
        prompt.AppendLine("These are the person's unread emails from the last 3 days. Pick at most 3 that need THEM to do something:");
        prompt.AppendLine("a question to answer, a request, an approval, a deadline, a meeting to confirm. Skip newsletters, marketing, notifications, receipts, automated alerts and anything FYI.");
        prompt.AppendLine("Answer with JSON only: [{\"id\":\"<message id>\",\"from\":\"<sender name>\",\"subject\":\"...\",\"why\":\"<what they need, at most 10 words>\",\"action\":\"Reply|Review|Approve|Confirm\",\"urgent\":true|false}] (empty array if none).");
        prompt.AppendLine();
        prompt.AppendLine(BuiltInConnectors.Clip(raw, 6000));
        var answer = await _ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "attention-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = "pulseiq-attention", ComponentName = "PulseIQ Attention Triage", TierKey = "tier3",
        }, ct);
        var m = Regex.Match(answer ?? "", @"\[[\s\S]*\]");
        if (!m.Success) return new();
        var picks = JsonNode.Parse(m.Value)?.AsArray() ?? new JsonArray();
        return picks.Take(3).Select(p => new AttentionItem
        {
            Source = "gmail",
            Title = p?["subject"]?.ToString() ?? "Email",
            Detail = $"{p?["from"]} · {p?["why"]}",
            Action = p?["action"]?.ToString() ?? "Reply",
            Url = $"https://mail.google.com/mail/u/0/#all/{p?["id"]}",
            Prompt = $"Read the email \"{p?["subject"]}\" from {p?["from"]} (Gmail message id {p?["id"]}), tell me what they need from me, and draft a short reply.",
            Priority = p?["urgent"]?.GetValue<bool>() == true ? 90 : 70,
        }).ToList();
    }

    /// <summary>"Gmail can't be read yet": the reason in plain words, opening Manage connectors.</summary>
    private static AttentionItem Problem(string app, string error)
    {
        var why = error.Contains("has not been used") || error.Contains("is disabled") || error.Contains("SERVICE_DISABLED")
            ? $"Enable the {app} API in Google Cloud Console (APIs & Services › Library)"
            : error.Contains("sign in again") || error.Contains("401")
                ? "Sign in again to reconnect"
                : BuiltInConnectors.Clip(error.Replace("TOOL ERROR:", "").Trim(), 90);
        return new AttentionItem { Source = "setup", Title = $"{app} can't be read yet", Detail = why, Action = "Fix", OpenKind = "connectors", Priority = 95 };
    }

    private async Task<List<AttentionItem>> MeetingsAsync(Models.DB.UserConnectorDB cal, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var raw = await _connectors.CallAsync(cal, "list_events", new JsonObject
        {
            ["time_min"] = now.ToString("o"),
            ["time_max"] = now.Date.AddDays(1).AddHours(6).ToString("o"),
        }, ct);
        if (raw.StartsWith("No events")) return new();
        if (raw.StartsWith("TOOL ERROR")) return new() { Problem(cal.Name, raw) };
        var items = new List<AttentionItem>();
        foreach (var line in raw.Split('\n').Where(l => l.StartsWith("- ")).Take(2))
        {
            var parts = line[2..].Split(" | ");
            var start = DateTime.TryParse(parts[0].Split(" → ")[0].Replace(" (UTC)", ""), out var s) ? s.ToUniversalTime() : (DateTime?)null;
            var title = parts.Length > 1 ? parts[1].Trim() : "Meeting";
            items.Add(new AttentionItem
            {
                Source = "calendar",
                Title = title,
                Detail = parts.Length > 2 && parts[2].Trim().Length > 0 ? parts[2].Trim() : "Today",
                Action = "Prepare",
                When = start,
                Url = parts.LastOrDefault(p => p.Trim().StartsWith("http"))?.Trim(),
                Prompt = $"Help me prepare for my meeting \"{title}\" today: who is attending, what it's about, and any related emails or documents.",
                Priority = start != null && start < now.AddHours(2) ? 80 : 50,
            });
        }
        return items;
    }

    private async Task<List<AttentionItem>> QualityAsync()
    {
        var dq = _services.GetService<DataQualityService>();
        if (dq == null) return new();
        var issues = await dq.MyIssuesAsync();
        var items = new List<AttentionItem>();
        foreach (var o in issues.Take(10))
        {
            var j = JsonSerializer.SerializeToNode(o);
            var sev = j?["severity"]?.ToString() ?? "";
            items.Add(new AttentionItem
            {
                Source = "quality",
                Title = j?["title"]?.ToString() ?? "Data quality issue",
                Detail = $"{j?["table"]}{(j?["column"] != null ? $" · {j["column"]}" : "")} · {sev}",
                Action = "Fix",
                When = DateTime.TryParse(j?["since"]?.ToString(), out var d) ? d : null,
                OpenKind = "table",
                OpenId = j?["tableId"]?.ToString(),
                Priority = sev.Equals("critical", StringComparison.OrdinalIgnoreCase) ? 85 : sev.Equals("high", StringComparison.OrdinalIgnoreCase) ? 65 : 40,
            });
        }
        return items.OrderByDescending(i => i.Priority).Take(2).ToList();
    }

    private async Task<List<AttentionItem>> SharedAsync()
    {
        var shared = await _graph.GetThreadsPagedAsync(0, 10, _user.CompanyId, null, "updated", true, null, _user.UserId);
        var items = new List<AttentionItem>();
        foreach (var t in shared)
        {
            var full = await _graph.GetThreadByIdAsync(t.Key);
            if (full == null || (full.Views?.Any(v => v.UserId == _user.UserId) ?? false)) continue;
            var owner = _db.Users.Where(u => u.Id == full.OwnerId).Select(u => u.Name).FirstOrDefault();
            items.Add(new AttentionItem
            {
                Source = "shared",
                Title = full.Name,
                Detail = $"{owner ?? "Someone"} shared a chat with you",
                Action = "Open",
                When = t.Updated,
                OpenKind = "thread",
                OpenId = t.Key,
                Priority = 60,
            });
            if (items.Count >= 2) break;
        }
        return items;
    }
}
