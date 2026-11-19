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
    public List<(string Title, string Url)> Sources { get; set; } = new();
    /// <summary>"Gmail · search_email" for each tool call made</summary>
    public List<string> Used { get; set; } = new();
}

/// <summary>
/// Answers from the person's connected apps: the model picks a tool, the result comes back, up to six calls, then a
/// short answer with the links it used. Read-only tools; nothing is sent or changed in the apps.
/// </summary>
public sealed class ConnectorAgent
{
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
            prompt.AppendLine("You answer a business user's question using THEIR connected apps through the tools below. Tools are read-only.");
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
            prompt.AppendLine("{\"action\":\"answer\",\"answer\":\"<markdown: first line '# ' and a short title; then the direct answer; then the key facts as bullets with bold lead-ins, dates and names; 60-200 words; cite each fact right after it as [n], n = the position of its link in sources (1 = first)>\",\"sources\":[{\"title\":\"<what the link is, e.g. the email subject or file name>\",\"url\":\"https://...\"}]}");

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
                observations.AppendLine($"[{app.Name}] {tool}({args.ToJsonString()}):");
                observations.AppendLine(BuiltInConnectors.Clip(result, 7000));
                observations.AppendLine();
                continue;
            }

            answer.Markdown = json?["answer"]?.ToString()
                ?? (string.IsNullOrWhiteSpace(raw) || raw!.TrimStart().StartsWith("{") ? "I couldn't find an answer in your connected apps." : raw.Trim());
            foreach (var s in json?["sources"]?.AsArray() ?? new JsonArray())
            {
                var url = s?["url"]?.ToString();
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                    answer.Sources.Add((s?["title"]?.ToString() ?? u.Host, url!));
            }
            answer.Used = answer.Used.Distinct().ToList();
            return answer;
        }
        return answer;
    }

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
