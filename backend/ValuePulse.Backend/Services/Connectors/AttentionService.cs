using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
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
    /// <summary>gmail | microsoft-365 | calendar | quality | shared | collabiq-mail | collabiq-chat | collabiq-invite | collabiq-meeting | collabiq-notes</summary>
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
        // CollabIQ is ValuePulse's own data: always fresh (answer an email or an invite and it's gone at once);
        // the connected apps (AI triage, slower) are cached for five minutes
        var collab = await Safe(() => CollabAsync(ct));
        if (!refresh && Cache.TryGetValue(uid, out var hit) && hit.At > DateTime.UtcNow.AddMinutes(-5)) return Merge(hit.Items, collab);
        var items = new List<AttentionItem>();
        var apps = (await _connectors.MineAsync(_user.CompanyId, uid, ct)).Where(c => c.Status == "connected").ToList();

        // email that needs a reply or a decision
        var gmail = apps.FirstOrDefault(a => a.Provider == "gmail");
        if (gmail != null) items.AddRange(await Safe(() => MailAsync(gmail, ct)));

        // Outlook email that needs a reply or a decision
        var outlook = apps.FirstOrDefault(a => a.Provider == "microsoft-365");
        if (outlook != null) items.AddRange(await Safe(() => OutlookAsync(outlook, ct)));

        // Teams chats where someone is waiting on the person
        var teams = apps.FirstOrDefault(a => a.Provider == "teams");
        if (teams != null) items.AddRange(await Safe(() => TeamsAsync(teams, ct)));

        // Salesforce: deals closing or overdue, open cases and tasks due, all owned by the person
        var salesforce = apps.FirstOrDefault(a => a.Provider == "salesforce");
        if (salesforce != null) items.AddRange(await Safe(() => SalesforceAsync(salesforce, ct)));

        // Slack: mentions and direct messages that wait on the person
        var slack = apps.FirstOrDefault(a => a.Provider == "slack");
        if (slack != null) items.AddRange(await Safe(() => SlackAsync(slack, ct)));

        // today's remaining meetings
        var cal = apps.FirstOrDefault(a => a.Provider is "google-calendar" or "microsoft-365");
        if (cal != null) items.AddRange(await Safe(() => MeetingsAsync(cal, ct)));

        items.AddRange(await Safe(QualityAsync));
        items.AddRange(await Safe(SharedAsync));

        var list = items.OrderByDescending(i => i.Priority).ThenBy(i => i.When ?? DateTime.MaxValue).Take(8).ToList();
        // a "can't be read" problem isn't cached: once the app is reconnected the next look shows its items
        if (list.Any(i => i.Source == "setup")) Cache.TryRemove(uid, out _);
        else Cache[uid] = (DateTime.UtcNow, list);
        return Merge(list, collab);
    }

    /// <summary>Drop the person's cached list (an app was connected, reconnected or removed).</summary>
    public static void Forget(long userId) => Cache.TryRemove(userId, out _);

    /// <summary>The subject of the email a requester gets when their data access request is approved.</summary>
    public const string AccessApprovedPrefix = "Access approved:";

    /// <summary>
    /// An "Access approved: X" email whose access is no longer live (the grant was revoked or ran out): it would point
    /// the person at data they can't open any more, so "Needs your attention" leaves it out (the email stays in Mail).
    /// </summary>
    public static bool IsOutdatedApproval(string? subject, IReadOnlySet<string> liveProductNames)
    {
        var s = (subject ?? "").Trim();
        if (!s.StartsWith(AccessApprovedPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        var product = s[AccessApprovedPrefix.Length..].Trim();
        return !liveProductNames.Contains(product);
    }

    /// <summary>Names of the products this person holds a live approved-request grant on.</summary>
    private async Task<HashSet<string>> LiveRequestedProductNamesAsync(long companyId, long userId, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var now = DateTime.UtcNow;
            var approved = await _db.Workflows.AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.Type == "access" && w.OwnerId == userId && w.Status == "approved" && w.GrantId != null)
                .Select(w => new { w.ProductId, w.GrantId }).ToListAsync(ct);
            if (approved.Count == 0) return names;
            var grantIds = approved.Select(a => a.GrantId!.Value).ToList();
            var grants = await _db.ResourceGrants.AsNoTracking().Where(g => grantIds.Contains(g.Id)).ToListAsync(ct);
            var live = approved.Where(a => grants.Any(g => g.Id == a.GrantId && ValuePulse.Backend.API.Services.ResourceGrants.ResourceAccessEvaluator.IsLive(g, now)))
                .Select(a => a.ProductId).Distinct().ToList();
            foreach (var n in await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId && live.Contains(p.Id)).Select(p => p.Name).ToListAsync(ct))
                names.Add(n);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogInformation("Attention: access grants not read ({Message})", ex.Message);
        }
        return names;
    }

    private static List<AttentionItem> Merge(List<AttentionItem> apps, List<AttentionItem> collab) =>
        apps.Concat(collab).OrderByDescending(i => i.Priority).ThenBy(i => i.When ?? DateTime.MaxValue).Take(8).ToList();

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
        if (raw.StartsWith("TOOL ERROR")) return Transient(raw) ? new() : new() { Problem(gmail.Name, raw) };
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

    /// <summary>a cheap model picks what needs the person; JSON array of picks (empty when nothing does)</summary>
    private async Task<JsonArray> TriageAsync(string intro, string shape, string raw, CancellationToken ct)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine(intro);
        prompt.AppendLine("Skip messages the person sent, ones they already answered, newsletters, marketing, notifications, receipts, bots, automated alerts, announcements and FYI.");
        prompt.AppendLine("Answer with JSON only: " + shape + " (empty array if none).");
        prompt.AppendLine();
        prompt.AppendLine(BuiltInConnectors.Clip(raw, 7000));
        var answer = await _ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "attention-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = "pulseiq-attention", ComponentName = "PulseIQ Attention Triage", TierKey = "tier3",
        }, ct);
        var m = Regex.Match(answer ?? "", @"\[[\s\S]*\]");
        try { return m.Success ? JsonNode.Parse(m.Value)?.AsArray() ?? new JsonArray() : new JsonArray(); }
        catch { return new JsonArray(); }
    }

    /// <summary>unread Outlook inbox mail from the last 3 days that asks something of the person</summary>
    private async Task<List<AttentionItem>> OutlookAsync(Models.DB.UserConnectorDB outlook, CancellationToken ct)
    {
        var raw = await _connectors.CallAsync(outlook, "list_unread", new JsonObject { ["days"] = 3, ["max"] = 15 }, ct);
        if (raw.StartsWith("No emails")) return new();
        if (raw.StartsWith("TOOL ERROR")) return Transient(raw) ? new() : new() { Problem(outlook.Name, raw) };
        var picks = await TriageAsync("These are the person's unread Outlook emails from the last 3 days. Pick at most 3 that need THEM to do something: a question to answer, a request, an approval, a deadline, a meeting to confirm.",
            "[{\"id\":\"<message id>\",\"from\":\"<sender name>\",\"subject\":\"...\",\"why\":\"<what they need, at most 10 words>\",\"action\":\"Reply|Review|Approve|Confirm\",\"link\":\"<its webLink>\",\"urgent\":true|false}]", raw, ct);
        return picks.Take(3).Select(p => new AttentionItem
        {
            Source = "outlook",
            Title = p?["subject"]?.ToString() ?? "Email",
            Detail = $"{p?["from"]} · {p?["why"]}",
            Action = p?["action"]?.ToString() ?? "Reply",
            Url = Uri.TryCreate(p?["link"]?.ToString(), UriKind.Absolute, out _) ? p?["link"]?.ToString() : "https://outlook.office.com/mail/",
            Prompt = $"Read the Outlook email \"{p?["subject"]}\" from {p?["from"]} (message id {p?["id"]}), tell me what they need from me, and draft a short reply.",
            Priority = p?["urgent"]?.GetValue<bool>() == true ? 90 : 70,
        }).ToList();
    }

    /// <summary>Teams chats active in the last 3 days whose latest message is someone else's and asks something</summary>
    private async Task<List<AttentionItem>> TeamsAsync(Models.DB.UserConnectorDB teams, CancellationToken ct)
    {
        var raw = await _connectors.CallAsync(teams, "list_chats", new JsonObject { ["max"] = 20 }, ct);
        if (raw.StartsWith("No Teams chats")) return new();
        if (raw.StartsWith("TOOL ERROR")) return Transient(raw) ? new() : new() { Problem(teams.Name, raw) };
        var since = DateTime.UtcNow.AddDays(-3);
        var recent = string.Join("\n", raw.Split('\n').Where(l =>
        {
            var at = Regex.Match(l, @"\| last (\S+)").Groups[1].Value;
            return DateTime.TryParse(at, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t) && t >= since;
        }));
        if (recent.Length == 0) return new();
        var me = teams.Account ?? "the person";
        var picks = await TriageAsync($"These are the person's Teams chats active in the last 3 days, with each chat's latest message (the person is {me}). Pick at most 3 where the latest message is from someone else and needs THEM to reply or act.",
            "[{\"chat_id\":\"...\",\"from\":\"<sender name>\",\"chat\":\"<chat topic or members>\",\"why\":\"<what they need, at most 10 words>\",\"action\":\"Reply|Review|Approve\",\"link\":\"<the chat's link>\",\"urgent\":true|false}]", recent, ct);
        return picks.Take(3).Select(p => new AttentionItem
        {
            Source = "teams",
            Title = $"{p?["from"]} in Teams",
            Detail = p?["why"]?.ToString(),
            Action = p?["action"]?.ToString() ?? "Reply",
            Url = Uri.TryCreate(p?["link"]?.ToString(), UriKind.Absolute, out _) ? p?["link"]?.ToString() : "https://teams.microsoft.com/",
            Prompt = $"Read my Teams chat with {p?["chat"]} (chat id {p?["chat_id"]}), tell me what {p?["from"]} needs from me, and suggest a short reply.",
            Priority = p?["urgent"]?.GetValue<bool>() == true ? 91 : 74,
        }).ToList();
    }

    /// <summary>
    /// Salesforce records the person owns that need a move: open opportunities overdue or closing within 14 days, open
    /// cases (high priority first) and tasks due today or overdue, read with SOQL and triaged by a cheap model. Each one
    /// opens in Salesforce (through login, which lands on the person's own org).
    /// </summary>
    private async Task<List<AttentionItem>> SalesforceAsync(Models.DB.UserConnectorDB sf, CancellationToken ct)
    {
        var me = await _connectors.CallAsync(sf, "getUserInfo", new JsonObject(), ct);
        if (me.StartsWith("TOOL ERROR")) return Transient(me) ? new() : new() { Problem(sf.Name, me) };
        var uid = Regex.Match(me, @"\b005[A-Za-z0-9]{12,15}\b").Value;
        if (uid == "") return new();
        var queries = new (string Label, string Soql)[]
        {
            ("Open opportunities overdue or closing within 14 days",
                $"SELECT Id, Name, Account.Name, StageName, Amount, CloseDate FROM Opportunity WHERE OwnerId = '{uid}' AND IsClosed = false AND CloseDate <= NEXT_N_DAYS:14 ORDER BY CloseDate LIMIT 10"),
            ("Open cases",
                $"SELECT Id, CaseNumber, Subject, Priority, Status, CreatedDate, Account.Name FROM Case WHERE OwnerId = '{uid}' AND IsClosed = false ORDER BY Priority, CreatedDate LIMIT 10"),
            ("Tasks due today or overdue",
                $"SELECT Id, Subject, ActivityDate, Priority, What.Name, Who.Name FROM Task WHERE OwnerId = '{uid}' AND IsClosed = false AND ActivityDate <= TODAY ORDER BY ActivityDate LIMIT 10"),
        };
        var found = new StringBuilder();
        foreach (var (label, soql) in queries)
        {
            var r = await _connectors.CallAsync(sf, "soqlQuery", new JsonObject { ["q"] = soql }, ct);
            // an object the org doesn't use (no Cases) or can't query is just left out
            if (r.StartsWith("TOOL ERROR") || r.Contains("\"totalSize\":0")) continue;
            found.AppendLine("## " + label).AppendLine(BuiltInConnectors.Clip(r, 2500));
        }
        if (found.Length == 0) return new();
        var picks = await TriageAsync($"These are Salesforce records the person owns (today is {DateTime.UtcNow:yyyy-MM-dd}). Pick at most 3 that most need THEM to act now: an overdue or soon-closing deal (bigger amounts first), a high-priority or old open case, an overdue task.",
            "[{\"id\":\"<record Id>\",\"kind\":\"Opportunity|Case|Task\",\"title\":\"<deal name, 'Case 00001026: subject' or task subject>\",\"why\":\"<what needs doing and when, at most 12 words, e.g. 'Closes in 3 days, still in Negotiation · $270,000'>\",\"action\":\"Update|Follow up|Close|Review\",\"urgent\":true|false}]", found.ToString(), ct);
        return picks.Take(3).Select(p =>
        {
            var id = Regex.Match(p?["id"]?.ToString() ?? "", "^[A-Za-z0-9]{15,18}$").Value;
            return new AttentionItem
            {
                Source = "salesforce",
                Title = p?["title"]?.ToString() ?? "Salesforce record",
                Detail = $"{p?["kind"]} · {p?["why"]}",
                Action = p?["action"]?.ToString() ?? "Review",
                Url = id != "" ? $"https://login.salesforce.com/?startURL=%2F{id}" : "https://login.salesforce.com/",
                Prompt = $"Look up the Salesforce {p?["kind"]} \"{p?["title"]}\"{(id != "" ? $" (Id {id})" : "")}: its details, recent activity and what I should do next.",
                Priority = p?["urgent"]?.GetValue<bool>() == true ? 88 : 72,
            };
        }).ToList();
    }

    /// <summary>
    /// Slack messages that wait on the person: the last week's mentions (search) and the latest messages of their direct
    /// and group conversations (DM search isn't reliable, so those are read directly), triaged by a cheap model.
    /// </summary>
    private async Task<List<AttentionItem>> SlackAsync(Models.DB.UserConnectorDB slack, CancellationToken ct)
    {
        var tools = await _connectors.ToolsAsync(slack, refresh: false, ct);
        if (tools.Count == 0) return new() { Problem(slack.Name, "TOOL ERROR: " + (slack.LastError ?? "no tools")) };
        var me = Regex.Match(string.Join(" ", tools.Select(t => t.Description)), @"user_id is (U[A-Z0-9]+)").Groups[1].Value;
        var after = DateTime.UtcNow.AddDays(-7).ToString("yyyy-MM-dd");
        var found = new StringBuilder();
        if (me != "")
        {
            var mentions = await _connectors.CallAsync(slack, "slack_search_public_and_private",
                new JsonObject { ["keywords"] = new JsonArray($"<@{me}>"), ["filters"] = $"after:{after}", ["natural_language_query"] = "" }, ct);
            if (mentions.StartsWith("TOOL ERROR")) return Transient(mentions) ? new() : new() { Problem(slack.Name, mentions) };
            if (!mentions.Contains("No results")) found.AppendLine("## Messages that mention them").AppendLine(BuiltInConnectors.Clip(mentions, 4000));
        }
        var convos = await _connectors.CallAsync(slack, "slack_list_user_channels", new JsonObject { ["types"] = "im,mpim" }, ct);
        foreach (var id in Regex.Matches(convos, @"\b[DG][A-Z0-9]{8,}\b").Select(x => x.Value).Distinct().Take(6))
        {
            var msgs = await _connectors.CallAsync(slack, "slack_read_channel", new JsonObject { ["channel_id"] = id, ["limit"] = 5 }, ct);
            // an empty read is just the header line
            if (msgs.StartsWith("TOOL ERROR") || msgs.Length < 160) continue;
            found.AppendLine($"## Direct conversation (channel id {id})").AppendLine(BuiltInConnectors.Clip(msgs, 1500));
        }
        if (found.Length == 0) return new();

        var prompt = new StringBuilder();
        prompt.AppendLine($"These are recent Slack messages to the person (their Slack user id is {(me == "" ? "unknown" : me)}; today is {DateTime.UtcNow:yyyy-MM-dd}).");
        prompt.AppendLine("Pick at most 3 that need THEM to reply or act: a direct question, a request, an approval, a mention that asks something.");
        prompt.AppendLine("Skip messages the person sent, ones they already answered (their reply comes later), bots, announcements and FYI.");
        prompt.AppendLine("Answer with JSON only: [{\"from\":\"<sender name>\",\"where\":\"<#channel, or 'DM'>\",\"why\":\"<what they need, at most 10 words>\",\"action\":\"Reply|Review|Approve\",\"url\":\"<the message permalink if shown, else empty>\",\"channel\":\"<channel id>\",\"urgent\":true|false}] (empty array if none).");
        prompt.AppendLine();
        prompt.AppendLine(found.ToString());
        var answer = await _ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext
        {
            CompanyId = _user.CompanyId, UserId = _user.UserId, SessionId = "attention-" + Guid.NewGuid().ToString("N")[..10],
            ComponentId = "pulseiq-attention", ComponentName = "PulseIQ Attention Triage", TierKey = "tier3",
        }, ct);
        var m = Regex.Match(answer ?? "", @"\[[\s\S]*\]");
        if (!m.Success) return new();
        return (JsonNode.Parse(m.Value)?.AsArray() ?? new JsonArray()).Take(3).Select(p =>
        {
            var where = p?["where"]?.ToString() ?? "";
            var dm = where.Length == 0 || where.Equals("DM", StringComparison.OrdinalIgnoreCase);
            var url = p?["url"]?.ToString();
            var channel = p?["channel"]?.ToString();
            return new AttentionItem
            {
                Source = "slack",
                Title = dm ? $"{p?["from"]} messaged you" : $"{p?["from"]} in {where}",
                Detail = p?["why"]?.ToString(),
                Action = p?["action"]?.ToString() ?? "Reply",
                Url = Uri.TryCreate(url, UriKind.Absolute, out _) ? url : !string.IsNullOrEmpty(channel) ? $"https://slack.com/app_redirect?channel={channel}" : null,
                Prompt = $"Read my Slack {(dm ? $"conversation with {p?["from"]}" : $"messages in {where} from {p?["from"]}")}{(string.IsNullOrEmpty(channel) ? "" : $" (channel id {channel})")}, tell me what they need from me, and suggest a short reply.",
                Priority = p?["urgent"]?.GetValue<bool>() == true ? 92 : 75,
            };
        }).ToList();
    }

    /// <summary>a slow or briefly unavailable app: left out this time, not reported as something to fix</summary>
    private static bool Transient(string error) =>
        Regex.IsMatch(error, @"Timeout|timed out|canceled|502|503|504|temporarily", RegexOptions.IgnoreCase);

    /// <summary>"Gmail can't be read yet": the reason in plain words, opening Manage connectors.</summary>
    private static AttentionItem Problem(string app, string error)
    {
        var why = error.Contains("not enabled for Slack MCP")
            ? "Turn on Slack MCP access under Agents & AI Apps in your Slack app"
            : error.Contains("has not been used") || error.Contains("is disabled") || error.Contains("SERVICE_DISABLED")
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
        if (raw.StartsWith("TOOL ERROR")) return Transient(raw) ? new() : new() { Problem(cal.Name, raw) };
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

    /// <summary>
    /// What waits on the person in CollabIQ (no AI call: fast and free): a meeting starting soon, invitations to
    /// answer, chat mentions and direct messages, unread email from people, and meeting notes with action items.
    /// Each opens the right place in CollabIQ (OpenKind "collab", OpenId = the route).
    /// </summary>
    private async Task<List<AttentionItem>> CollabAsync(CancellationToken ct)
    {
        long companyId = _user.CompanyId, userId = _user.UserId;
        var now = DateTime.UtcNow;
        var items = new List<AttentionItem>();
        var box = await _db.CollabMailboxes.Where(x => x.UserId == userId && x.CompanyId == companyId).Select(x => x.Address).FirstOrDefaultAsync(ct);
        var login = await _db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var mine = new[] { box, login?.ToLowerInvariant() }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        var names = new Dictionary<long, string>();
        async Task<string> Name(long id) => names.TryGetValue(id, out var n) ? n : names[id] = await _db.Users.Where(u => u.Id == id).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "Someone";

        // meetings: starting within two hours, and invitations not answered yet
        var soon = now.AddHours(2);
        var meetings = await _db.CollabMeetings.Where(m => m.CompanyId == companyId && m.Status != "cancelled" && m.EndsAt > now && m.StartsAt < now.AddDays(14)).ToListAsync(ct);
        meetings = meetings.Where(m => m.OrganizerUserId == userId || m.Attendees.Any(a => mine.Contains(a.Email))).OrderBy(m => m.StartsAt).ToList();
        foreach (var m in meetings.Where(m => m.StartsAt < soon).Take(1))
        {
            var mins = (int)(m.StartsAt - now).TotalMinutes;
            items.Add(new AttentionItem
            {
                Source = "collabiq-meeting", Title = m.Title,
                Detail = mins <= 0 ? "Happening now" : $"Starts in {mins} min · {m.Attendees.Count + 1} people",
                Action = "Join", When = DateTime.SpecifyKind(m.StartsAt, DateTimeKind.Utc),
                OpenKind = "collab", OpenId = $"/collab/meet?room={m.Room}", Priority = mins <= 15 ? 92 : 82,
            });
        }
        var pending = meetings.Where(m => m.OrganizerUserId != userId && m.Attendees.Any(a => mine.Contains(a.Email) && a.Status == "needs-action"))
            .GroupBy(m => m.SeriesId ?? m.Id).Select(g => g.First()).Take(2);
        foreach (var m in pending)
            items.Add(new AttentionItem
            {
                Source = "collabiq-invite", Title = $"Answer {(await Name(m.OrganizerUserId)).Split(' ')[0]}'s invite: {m.Title}",
                Detail = $"{DateTime.SpecifyKind(m.StartsAt, DateTimeKind.Utc):ddd MMM d}{(m.SeriesRule != null ? " · repeating" : "")}",
                Action = "Answer", When = DateTime.SpecifyKind(m.StartsAt, DateTimeKind.Utc),
                OpenKind = "collab", OpenId = $"/collab/calendar?event={m.Id}", Priority = m.StartsAt < now.AddDays(1) ? 74 : 64,
            });

        // chat: unread @mentions and direct messages
        var memberships = await _db.CollabChannelMembers.Where(x => x.UserId == userId).ToListAsync(ct);
        var channelIds = memberships.Select(x => x.ChannelId).ToList();
        var channels = await _db.CollabChannels.Where(c => channelIds.Contains(c.Id) && c.CompanyId == companyId).ToDictionaryAsync(c => c.Id, ct);
        var tag = $",{userId},";
        var waiting = new List<(CollabMessageDb Msg, CollabChannelDb Ch, bool Dm)>();
        foreach (var mb in memberships)
        {
            if (!channels.TryGetValue(mb.ChannelId, out var ch) || ch.LastMessageAt <= mb.LastReadAt) continue;
            var dm = ch.Kind == "dm";
            var msg = await _db.CollabMessages.Where(x => x.ChannelId == ch.Id && !x.Deleted && x.UserId != userId && x.CreatedAt > mb.LastReadAt
                    && (dm || (x.MentionIds != null && x.MentionIds.Contains(tag)) || x.MentionsAll))
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (msg != null) waiting.Add((msg, ch, dm));
        }
        foreach (var (msg, ch, dm) in waiting.OrderByDescending(w => w.Msg.CreatedAt).Take(2))
        {
            var who = await Name(msg.UserId);
            var body = System.Text.RegularExpressions.Regex.Replace(msg.Body, @"@\[([^\]]+)\]\((user|product):\d+\)", "@$1");
            items.Add(new AttentionItem
            {
                Source = "collabiq-chat",
                Title = dm ? $"{who} messaged you" : $"{who} mentioned you in {(ch.Kind == "meeting" ? ch.Name : "#" + ch.Name)}",
                Detail = body.Length > 120 ? body[..120] + "…" : body,
                Action = "Reply", When = DateTime.SpecifyKind(msg.CreatedAt, DateTimeKind.Utc),
                OpenKind = "collab", OpenId = $"/collab/chat?c={ch.Id}{(msg.ParentId is long p ? $"&t={p}" : "")}", Priority = 76,
            });
        }

        // unread email from people
        try
        {
            var mail = _services.GetRequiredService<ValuePulse.Backend.API.Services.Collab.CollabMailService>();
            var unread = await mail.UnreadFromPeopleAsync(companyId, userId, ct);
            // "Access approved: <product>" is outdated once that access ended (revoked or expired): not worth attention
            var approvals = unread.Where(e => e.Subject.StartsWith(AccessApprovedPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var liveAccess = approvals.Count > 0 ? await LiveRequestedProductNamesAsync(companyId, userId, ct) : new HashSet<string>();
            foreach (var e in unread.Where(e => !IsOutdatedApproval(e.Subject, liveAccess)).Take(3))
            {
                var urgent = System.Text.RegularExpressions.Regex.IsMatch(e.Subject + " " + e.Preview, @"\b(today|asap|urgent|by (monday|tuesday|wednesday|thursday|friday|eod|tomorrow|noon))\b|\?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                items.Add(new AttentionItem
                {
                    Source = "collabiq-mail", Title = $"{e.From.Split(' ')[0]}: {e.Subject}",
                    Detail = e.Preview.Length > 120 ? e.Preview[..120] + "…" : e.Preview,
                    Action = "Reply", When = e.Date,
                    OpenKind = "collab", OpenId = $"/collab/mail?uid={e.Uid}", Priority = urgent ? 73 : 62,
                });
            }
        }
        catch (Exception ex) { _log.LogInformation("Attention: CollabIQ mail not read ({Message})", ex.Message); }

        items.AddRange(await MeetingNotesAsync(_db, userId, now, ct));
        return items;
    }

    /// <summary>
    /// Meeting notes from the last day with action items. Items from skipped (trimmed) minutes are never counted: a
    /// trimmed recording counts only the notes written from its trimmed transcript, and nothing until those exist.
    /// </summary>
    public static async Task<List<AttentionItem>> MeetingNotesAsync(AppDbContext db, long userId, DateTime now, CancellationToken ct)
    {
        var items = new List<AttentionItem>();
        var since = now.AddDays(-1);
        var notes = await db.CollabRecordings.Where(r => r.UserId == userId && r.Status == "ready" && r.CreatedDate > since && r.NotesJson != null && r.MeetingId != null)
            .OrderByDescending(r => r.CreatedDate).Take(1).ToListAsync(ct);
        var cuts = await ValuePulse.Backend.API.Services.Collab.CollabTrims.ForAsync(db, notes.Select(r => r.Id), ct);
        foreach (var r in notes)
        {
            var (_, json) = await ValuePulse.Backend.API.Services.Collab.CollabTrims.NotesAsync(db, r, cuts.GetValueOrDefault(r.Id) ?? new(), ct);
            if (json == null) continue;
            var count = System.Text.RegularExpressions.Regex.Matches(json, "\"task\"").Count;
            if (count == 0) continue;
            items.Add(new AttentionItem
            {
                Source = "collabiq-notes", Title = $"Notes ready: {r.Title}",
                Detail = $"{count} action item{(count == 1 ? "" : "s")} from the meeting", Action = "Review",
                When = DateTime.SpecifyKind(r.CreatedDate, DateTimeKind.Utc),
                OpenKind = "collab", OpenId = $"/collab/recordings?r={r.Id}", Priority = 58,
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
        foreach (var o in issues.Where(o => JsonSerializer.SerializeToNode(o)?["status"]?.ToString() != "Closed").Take(10))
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
