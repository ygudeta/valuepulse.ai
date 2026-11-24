using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Connectors;

public sealed class ConnectorAnswer
{
    public string Markdown { get; set; } = "";
    /// <summary>apps PulseIQ created or changed something in</summary>
    public List<string> Wrote { get; set; } = new();
    public List<(string Title, string Url)> Sources { get; set; } = new();
    /// <summary>"Gmail · search_email" for each tool call made</summary>
    public List<string> Used { get; set; } = new();
    /// <summary>the messages, emails, files and events the answer is about, shown as cards</summary>
    public List<ConnectorItem> Items { get; set; } = new();
    /// <summary>follow-up questions, shown as buttons</summary>
    public List<string> Next { get; set; } = new();
}

/// <summary>One thing found in an app: a Slack message, an email, a file, a meeting, an issue.</summary>
public sealed class ConnectorItem
{
    /// <summary>message | email | file | doc | sheet | slides | event | channel | person | issue | pr | task | opportunity | account | contact | lead | case</summary>
    public string Kind { get; set; } = "";
    /// <summary>the provider it came from (slack, gmail, google-drive …), for its icon</summary>
    public string App { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Who { get; set; }
    public string? Where { get; set; }
    public DateTime? When { get; set; }
    public string? Snippet { get; set; }
    public string? Url { get; set; }
    /// <summary>a short label: Mention, DM, Unread, Due, Shared …</summary>
    public string? Tag { get; set; }
}

/// <summary>
/// Answers from the person's connected apps: the model picks a tool, the result comes back, up to six calls, then a
/// short answer with the links it used. Read-only tools; nothing is sent or changed in the apps.
/// </summary>
public sealed class ConnectorAgent
{
    /// <summary>Models sometimes end an answer with their own JSON ({"sources": […]}, {"answer_check": "ok"}…): never show it.</summary>
    public static string StripJsonTail(string? md)
    {
        var s = (md ?? "").Trim();
        for (var i = 0; i < 3; i++)
        {
            var t = Regex.Replace(s, @"(?:^|\n)\s*(```(?:json)?\s*)?\{\s*""[A-Za-z_]+""\s*:[\s\S]*?\}\s*(```)?\s*$", "").Trim();
            if (t == s || t.Length < 20) break;
            s = t;
        }
        return s;
    }

    private const int MaxCalls = 6;
    private readonly ConnectorService _connectors;
    private readonly OpenAIService _ai;
    private readonly ICurrentUserContext _user;
    private readonly ILogger<ConnectorAgent> _log;

    public ConnectorAgent(ConnectorService connectors, OpenAIService ai, ICurrentUserContext user, ILogger<ConnectorAgent> log)
    {
        _connectors = connectors; _ai = ai; _user = user; _log = log;
    }

    /// <summary>the person's connected apps (optionally only the ones chosen in the chat)</summary>
    public async Task<List<UserConnectorDB>> ConnectedAsync(IReadOnlyCollection<long>? only, CancellationToken ct) =>
        (await _connectors.MineAsync(_user.CompanyId, _user.UserId, ct))
            .Where(c => c.Status == "connected" && (only == null || only.Count == 0 || only.Contains(c.Id))).ToList();

    private static string Signature(ConnectorTool t)
    {
        var props = t.InputSchema?["properties"] as JsonObject;
        var required = t.InputSchema?["required"]?.AsArray().Select(r => r?.ToString()).ToHashSet() ?? new HashSet<string?>();
        var args = props == null ? "" : string.Join(", ", props.Select(p => $"{p.Key}{(required.Contains(p.Key) ? "" : "?")}: {p.Value?["type"] ?? "any"}"));
        return $"{t.Name}({args}) — {BuiltInConnectors.Clip(t.Description, 220)}";
    }

    public async Task<ConnectorAnswer> AnswerAsync(string question, IReadOnlyList<string> history, List<UserConnectorDB> connected,
        Func<string, Task> step, CancellationToken ct)
    {
        var catalog = new StringBuilder();
        var tools = new Dictionary<long, List<ConnectorTool>>();
        foreach (var c in connected)
        {
            try { tools[c.Id] = await _connectors.ToolsAsync(c, refresh: false, ct); }
            catch (Exception ex) { _log.LogWarning(ex, "Tools of connector {Id} unavailable", c.Id); continue; }
            catalog.AppendLine($"app {c.Id}: {c.Name}{(c.Account != null ? $" ({c.Account})" : "")}");
            foreach (var t in tools[c.Id].Take(80)) catalog.AppendLine("  - " + Signature(t));
        }
        var answer = new ConnectorAnswer();
        if (tools.Count == 0)
        {
            answer.Markdown = "None of your connected apps could be reached. Check them under **+ › Connectors › Manage connectors**.";
            return answer;
        }

        var observations = new StringBuilder();
        for (var call = 0; call <= MaxCalls; call++)
        {
            var mustAnswer = call == MaxCalls;
            var prompt = new StringBuilder();
            prompt.AppendLine("You answer a business user's question using THEIR connected apps through the tools below.");
            prompt.AppendLine($"Today is {DateTime.UtcNow:yyyy-MM-dd}. When a search tool needs keywords or filters and the question has no subject (\"what's new\", \"recent activity\"), search with a date filter such as after:{DateTime.UtcNow.AddDays(-7):yyyy-MM-dd} instead of leaving both empty.");
            prompt.AppendLine("Tools that create or change something (their description starts with WRITES, or names like create_, append_, update_, send_, post_, draft_, delete_) only when the person clearly asks for that change in this question; never to answer a question. Say what you created or changed, with its link.");
            prompt.AppendLine($"Today is {DateTime.UtcNow:yyyy-MM-dd} (UTC).");
            prompt.AppendLine("Call tools one at a time. Search first, then read the most relevant items. Prefer recent items. Never invent results.");
            prompt.AppendLine();
            prompt.AppendLine("Connected apps and tools (call them by app id and tool name):");
            prompt.Append(catalog);
            if (history.Count > 0)
            {
                prompt.AppendLine();
                prompt.AppendLine("Earlier in this chat:");
                foreach (var h in history.TakeLast(4)) prompt.AppendLine("- " + BuiltInConnectors.Clip(h, 300));
            }
            prompt.AppendLine();
            prompt.AppendLine($"Question: {question}");
            if (observations.Length > 0)
            {
                prompt.AppendLine();
                prompt.AppendLine("Tool results so far:");
                prompt.Append(observations);
            }
            prompt.AppendLine();
            prompt.AppendLine(mustAnswer
                ? "You have made enough calls. Answer now."
                : "Reply with JSON only, one of:");
            prompt.AppendLine("{\"action\":\"call\",\"app\":<app number, e.g. 6>,\"tool\":\"<tool name>\",\"arguments\":{...},\"why\":\"<5-10 words, shown to the user>\"}");
            prompt.AppendLine("{\"action\":\"answer\",\"answer\":\"<markdown: first line '# ' and a short title (2-6 words); then ONE or TWO plain sentences that answer directly (the headline: how many, who, what changed); then at most 3 bullets with bold lead-ins only for insight the cards below don't show (a pattern, a deadline, what to do next). 25-110 words. Never list the messages, emails or files one by one in the text: they go in items. Never mention tools, searches, calls, API errors or what you couldn't check, unless nothing at all was found, then say so in one sentence and suggest what to ask instead. Cite facts as [n], n = the position of its link in sources (1 = first)>\",");
            prompt.AppendLine(" \"items\":[{\"app\":<app number>,\"kind\":\"message|email|file|doc|sheet|slides|event|channel|person|issue|pr|task|opportunity|account|contact|lead|case\",\"title\":\"<subject, file name, meeting title or channel name; for a chat message, its gist in under 8 words>\",\"who\":\"<sender/author/organizer>\",\"where\":\"<#channel, folder, calendar or repo>\",\"when\":\"<ISO 8601 date-time exactly as shown in the result (keep its Z or offset); empty if the result shows none, never guess>\",\"snippet\":\"<the key line, under 160 characters, from the result; for files only real content, never the file type or modified date>\",\"url\":\"<its link from the result; for a CRM record with an id, the org's instance URL + '/' + id when the instance URL is known; else empty>\",\"tag\":\"<optional and only when true: Mention (it @-mentions the person), DM, Unread, Due, Shared, Open, Merged>\"}] (the specific things the answer is about, newest first, at most 8; empty when the question isn't about items),");
            prompt.AppendLine(" \"next\":[\"<2-3 short follow-up questions the person would likely ask next, in their voice>\"],");
            prompt.AppendLine(" \"sources\":[{\"title\":\"<what the link is, e.g. the email subject or file name>\",\"url\":\"https://...\"}]}");

            string raw;
            try
            {
                raw = await _ai.GetChatCompletionAsync(prompt.ToString(), new AiModelRequestContext
                {
                    CompanyId = _user.CompanyId,
                    UserId = _user.UserId,
                    SessionId = "pulseiq-connectors-" + Guid.NewGuid().ToString("N")[..10],
                    ComponentId = "pulseiq-connectors",
                    ComponentName = "PulseIQ Connectors Agent",
                    TierKey = "tier2",
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                answer.Markdown = "The AI model couldn't be reached to read your apps. Try again in a moment.";
                _log.LogWarning(ex, "Connector agent model call failed");
                return answer;
            }
            var m = Regex.Match(raw ?? "", @"\{[\s\S]*\}");
            JsonNode? json = null;
            try { json = m.Success ? JsonNode.Parse(m.Value) : null; } catch { /* below */ }
            var action = json?["action"]?.ToString();

            // the app as a number, whatever the model wrapped it in ("[6]", "6", "app 6")
            long appId = 0;
            var appText = Regex.Match(json?["app"]?.ToString() ?? "", @"\d+").Value;
            var known = long.TryParse(appText, out appId) && tools.ContainsKey(appId);
            if (action == "call" && !mustAnswer && !known)
            {
                observations.AppendLine($"(could not tell which app \"{json?["app"]}\" is: use the app number from the list)");
                continue;
            }
            if (action == "call" && !mustAnswer && known)
            {
                var app = connected.First(c => c.Id == appId);
                var tool = json?["tool"]?.ToString() ?? "";
                if (!tools[appId].Any(t => t.Name == tool))
                {
                    observations.AppendLine($"[{app.Name}] {tool}: unknown tool, pick one from the list.");
                    continue;
                }
                var args = json?["arguments"] as JsonObject ?? new JsonObject();
                await step($"{app.Name}: {json?["why"]?.ToString() ?? tool.Replace('_', ' ')}");
                var result = await _connectors.CallAsync(app, tool, (JsonObject)args.DeepClone(), ct);
                answer.Used.Add($"{app.Name} · {tool.Replace('_', ' ')}");
                // a change that went through (the answer's header says "Updated …", not "Read …")
                if (System.Text.RegularExpressions.Regex.IsMatch(tool, "^(create|append|update|add|send|delete|post|write|draft|save)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                    && !result.StartsWith("TOOL ERROR", StringComparison.OrdinalIgnoreCase))
                    answer.Wrote.Add(app.Name);
                observations.AppendLine($"[{app.Name}] {tool}({args.ToJsonString()}):");
                observations.AppendLine(BuiltInConnectors.Clip(result, 7000));
                observations.AppendLine();
                continue;
            }

            answer.Markdown = StripJsonTail(json?["answer"]?.ToString()
                ?? (string.IsNullOrWhiteSpace(raw) || raw!.TrimStart().StartsWith("{") ? "I couldn't find an answer in your connected apps." : raw.Trim()));
            foreach (var s in json?["sources"]?.AsArray() ?? new JsonArray())
            {
                var url = s?["url"]?.ToString();
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                    answer.Sources.Add((s?["title"]?.ToString() ?? u.Host, url!));
            }
            var providers = connected.ToDictionary(c => c.Id.ToString(), c => c.Provider);
            foreach (var it in (json?["items"] as JsonArray ?? new JsonArray()).Take(8))
            {
                var title = it?["title"]?.ToString();
                if (string.IsNullOrWhiteSpace(title)) continue;
                var appKey = Regex.Match(it?["app"]?.ToString() ?? "", @"\d+").Value;
                var link = it?["url"]?.ToString();
                answer.Items.Add(new ConnectorItem
                {
                    Kind = it?["kind"]?.ToString() ?? "",
                    App = providers.TryGetValue(appKey, out var prov) ? prov : connected.Count == 1 ? connected[0].Provider : "",
                    Title = title!,
                    Who = Blank(Regex.Replace(it?["who"]?.ToString() ?? "", @"\s*<[^>]*>\s*$", "").Trim('"', ' ')) ?? Blank(it?["who"]?.ToString()),
                    Where = Blank(it?["where"]?.ToString()),
                    When = DateTime.TryParse(it?["when"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var w) ? w : null,
                    Snippet = Regex.IsMatch(it?["snippet"]?.ToString() ?? "", @"(last )?modified|^(Google )?(Doc|Sheet|Spreadsheet|Slides|Presentation|PDF|File)\b", RegexOptions.IgnoreCase)
                        && (it?["kind"]?.ToString() is "file" or "doc" or "sheet" or "slides") ? null : Blank(it?["snippet"]?.ToString()),
                    Url = Uri.TryCreate(link, UriKind.Absolute, out var lu) && lu.Scheme is "https" or "http" ? link : null,
                    Tag = Blank(it?["tag"]?.ToString()),
                });
            }
            if (answer.Wrote.Count > 0)
                foreach (var it in answer.Items.Where(i => i.When == null || i.When < DateTime.UtcNow.AddMinutes(-10)))
                    if (observations.ToString().Contains(it.Title, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(observations.ToString(), @"Created the [^\n]*" + Regex.Escape(Path.GetFileNameWithoutExtension(it.Title)), RegexOptions.IgnoreCase))
                        it.When = DateTime.UtcNow;
            answer.Next = (json?["next"] as JsonArray ?? new JsonArray()).Select(n => n?.ToString() ?? "").Where(n => n.Length > 3).Take(3).ToList();
            answer.Used = answer.Used.Distinct().ToList();
            return answer;
        }
        return answer;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>"2h ago", "Yesterday", "Mon", "Nov 3", "Nov 3, 2025"</summary>
    public static string Ago(DateTime utc, DateTime now)
    {
        var d = now - utc;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h ago";
        if (d.TotalDays < 2) return "Yesterday";
        if (d.TotalDays < 7) return utc.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);
        if (d.TotalDays < 0) return utc.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture);
        return utc.ToString(utc.Year == now.Year ? "MMM d" : "MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The items as cards: an avatar with the person's initials (a stable colour per name), who · where · when, the
    /// title, the key line, the app's mark and a link out. Grouped under a small heading per kind when kinds mix.
    /// </summary>
    public static string ItemsHtml(IReadOnlyList<ConnectorItem> items, DateTime now)
    {
        if (items.Count == 0) return "";
        var sb = new StringBuilder("<div data-app-items>");
        var kinds = items.Select(i => Group(i.Kind)).Distinct().ToList();
        foreach (var g in kinds)
        {
            var these = items.Where(i => Group(i.Kind) == g).ToList();
            sb.Append($"<p data-app-items-head>{E(g)}<small>{these.Count}</small></p><ul>");
            foreach (var i in these)
            {
                var name = i.Who ?? i.Where ?? i.Title;
                var initials = string.Concat(Regex.Matches(name.TrimStart('#', '@'), @"\b\p{L}").Select(x => x.Value).Take(2)).ToUpperInvariant();
                var hue = Math.Abs(name.Aggregate(7, (h, c) => h * 31 + c)) % 360;
                var future = i.When > now;
                var when = i.When is { } w ? (future ? w.ToString("ddd MMM d · HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture) : Ago(w, now)) : null;
                var tagName = i.Url != null ? "a" : "div";
                var href = i.Url != null ? $" href=\"{E(i.Url)}\" target=\"_blank\" rel=\"noopener\"" : "";
                sb.Append($"<li><{tagName} data-app-item data-kind=\"{E(i.Kind)}\"{href}>");
                var fileHue = i.Kind switch { "doc" => 255, "sheet" => 150, "slides" => 75, _ => hue };
                sb.Append(i.Kind is "file" or "doc" or "sheet" or "slides"
                    ? $"<span data-app-avatar data-file=\"{E(i.Kind)}\" style=\"--h:{fileHue}\"></span>"
                    : $"<span data-app-avatar style=\"--h:{hue}\">{E(initials.Length > 0 ? initials : "·")}</span>");
                sb.Append("<span data-app-item-body><span data-app-item-meta>");
                if (i.Who != null) sb.Append($"<b>{E(i.Who)}</b>");
                if (i.Where != null) sb.Append($"<span data-app-where>{E(i.Where)}</span>");
                if (when != null) sb.Append($"<time datetime=\"{i.When:o}\">{E(when)}</time>");
                if (i.Tag != null) sb.Append($"<em data-app-tag>{E(i.Tag)}</em>");
                sb.Append("</span>");
                if (i.Who == null || !string.Equals(i.Title, i.Snippet, StringComparison.OrdinalIgnoreCase)) sb.Append($"<strong>{E(i.Title)}</strong>");
                if (i.Snippet != null) sb.Append($"<span data-app-snippet>{E(i.Snippet)}</span>");
                sb.Append("</span>");
                if (i.Url != null)
                {
                    var host = new Uri(i.Url).Host.Replace("www.", "");
                    sb.Append($"<span data-app-open><img src=\"{E(ValuePulse.Backend.API.Service.AnswerComposer.Favicon(host))}\" alt=\"\" loading=\"lazy\"></span>");
                }
                sb.Append($"</{tagName}></li>");
            }
            sb.Append("</ul>");
        }
        return sb.Append("</div>").ToString();
    }

    private static string Group(string kind) => kind switch
    {
        "message" => "Messages",
        "email" => "Emails",
        "file" or "doc" or "sheet" or "slides" => "Files",
        "event" => "Meetings",
        "channel" => "Channels",
        "person" => "People",
        "issue" => "Issues",
        "pr" => "Pull requests",
        "task" => "Tasks",
        "opportunity" => "Opportunities",
        "account" => "Accounts",
        "contact" => "Contacts",
        "lead" => "Leads",
        "case" => "Cases",
        _ => "Results",
    };

    /// <summary>the answer as chat chunks: the text, the links it used, and which apps were read</summary>
    public static string SourcesHtml(ConnectorAnswer a)
    {
        var sb = new StringBuilder();
        if (a.Sources.Count > 0)
        {
            sb.Append("<div data-web-sources><small>Sources</small>");
            foreach (var (title, url) in a.Sources.DistinctBy(s => s.Url).Take(10))
            {
                var host = new Uri(url).Host.Replace("www.", "");
                sb.Append($"<a data-source href=\"{WebUtility.HtmlEncode(url)}\" target=\"_blank\" rel=\"noopener\" title=\"{WebUtility.HtmlEncode(host)}\"><span data-source-mark>{WebUtility.HtmlEncode(title.Length > 0 ? title[..1].ToUpperInvariant() : "·")}</span>{WebUtility.HtmlEncode(BuiltInConnectors.Clip(title, 60))}</a>");
            }
            sb.Append("</div>");
        }
        if (a.Used.Count > 0) sb.Append($"<p data-search-meta>Read from {WebUtility.HtmlEncode(string.Join(", ", a.Used))}</p>");
        return sb.ToString();
    }
}
