using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Service
{
    public sealed record CitedLine(string Text, string? Owner, string? Date, List<int> Cites);

    /// <summary>The model's answer after the server has checked it: every line has at least one citation that exists.</summary>
    public sealed class CitedAnswer
    {
        public List<CitedLine> Highlights { get; } = new();
        public List<CitedLine> Decisions { get; } = new();
        public List<CitedLine> Actions { get; } = new();
        /// <summary>the passages that stayed cited, numbered 1..n in order of first use</summary>
        public List<Passage> Sources { get; } = new();
        public bool Empty => Highlights.Count + Decisions.Count + Actions.Count == 0;
    }

    /// <summary>
    /// The cited composer: the model sees numbered passages only and answers in JSON; the server then drops every
    /// statement without a valid citation, numbers the citations again after filtering (so no gap hints at a hidden
    /// source) and writes the page. The citation text is the stored passage, never the model's rewording.
    /// </summary>
    public static class CitedComposer
    {
        public const string NotStated = "not stated in the sources";
        public const string NotAvailable = "Some sources were not available to you, so this answer may be incomplete.";
        public const string NotFound = "I couldn't find this in the meetings, recordings, chat, mail, wiki pages or files you can open.";

        public const string SystemPrompt = """
You answer a colleague's question about what was said, decided or asked in their meetings, chats, mail, wiki pages and files.
You are given numbered passages, the only things you may use. Reply with JSON only, no other text:
{"highlights":[{"text":"...","cites":[1]}],"decisions":[{"text":"...","owner":null,"date":null,"cites":[1]}],"actions":[{"text":"...","owner":"Name or null","date":"date as written or null","cites":[2]}]}
Rules:
- Every entry must have "cites": the numbers of all passages that say it (up to 4), from different kinds of source when several agree (a recording, a chat message, a wiki page, a file). Never write a statement a passage does not support; never use outside knowledge.
- decisions are things agreed or settled; actions are things someone has to do. Never put an action in decisions or a decision in actions.
- "owner" and "date" are what the passages say. If a passage does not say, use null. Never guess an owner or a date.
- highlights are short facts that are neither a decision nor an action (use them for a summary of what was missed).
- If the question asks for the asker's own action items, list only those whose owner is the asker (their name is given below); leave out the rest.
- If the passages do not answer the question, return empty lists.
""";

        public static string BuildPrompt(string question, string askerName, DateTime today, IReadOnlyList<Passage> passages, IReadOnlyList<string> chatOnly)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"QUESTION: {question.Trim()}");
            sb.AppendLine($"THE ASKER: {askerName}. Today is {today:yyyy-MM-dd}.");
            foreach (var t in chatOnly) sb.AppendLine($"NOTE: for the meeting \"{t}\" only its chat is readable; no transcript exists.");
            sb.AppendLine();
            foreach (var p in passages)
                sb.AppendLine($"[{p.N}] {Label(p)}{(p.Who != null ? $" · {p.Who}" : "")}: {p.Text}");
            return sb.ToString();
        }

        public static string Label(Passage p) => p.Kind switch
        {
            "recording" => $"Recording \"{p.Title}\" {p.Place}",
            "message" => $"Chat {p.Title}, {p.Place}",
            "wiki" => $"Wiki page \"{p.Title}\", {p.Place}",
            "file" => $"File \"{p.Title}\", {p.Place}",
            "mail" => $"Your mail \"{p.Title}\"",
            _ => p.Title,
        };

        private static string? Clean(string? s)
        {
            var t = (s ?? "").Trim();
            if (t.Length == 0) return null;
            return Regex.IsMatch(t, @"^(null|none|n/?a|unknown|unspecified|not (stated|specified|mentioned)( in the sources)?|-+)$", RegexOptions.IgnoreCase) ? null : t;
        }

        private static string Key(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();

        /// <summary>Reads the model's JSON, keeps only entries with a citation that exists, and numbers the citations again.</summary>
        public static CitedAnswer Check(string? json, IReadOnlyList<Passage> passages)
        {
            var answer = new CitedAnswer();
            if (string.IsNullOrWhiteSpace(json)) return answer;
            var start = json.IndexOf('{'); var end = json.LastIndexOf('}');
            if (start < 0 || end <= start) return answer;
            JsonElement root;
            try { root = JsonDocument.Parse(json[start..(end + 1)]).RootElement; }
            catch (JsonException) { return answer; }
            var valid = passages.Select(p => p.N).ToHashSet();
            var raw = new List<(List<CitedLine> Into, CitedLine Line)>();

            void Read(string name, List<CitedLine> into, bool people)
            {
                if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                foreach (var e in arr.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var text = e.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var cites = new List<int>();
                    if (e.TryGetProperty("cites", out var c) && c.ValueKind == JsonValueKind.Array)
                        foreach (var n in c.EnumerateArray())
                            if (n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var i) && valid.Contains(i) && !cites.Contains(i)) cites.Add(i);
                    if (cites.Count == 0) continue; // a statement nobody can check is removed
                    string? Str(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? Clean(v.GetString()) : null;
                    raw.Add((into, new CitedLine(text!, people ? Str("owner") : null, people ? Str("date") : null, cites)));
                }
            }
            Read("decisions", answer.Decisions, true);
            Read("actions", answer.Actions, true);
            Read("highlights", answer.Highlights, false);

            // an entry in both lists is an action, not a decision
            var actionKeys = raw.Where(r => r.Into == answer.Actions).Select(r => Key(r.Line.Text)).ToHashSet();
            var seen = new HashSet<string>();
            var order = new Dictionary<int, int>();
            var kept = new List<(List<CitedLine> Into, CitedLine Line)>();
            foreach (var (into, line) in raw)
            {
                var k = Key(line.Text);
                if (into == answer.Decisions && actionKeys.Contains(k)) continue;
                if (!seen.Add((into == answer.Actions ? "a:" : into == answer.Decisions ? "d:" : "h:") + k)) continue;
                kept.Add((into, line));
            }
            answer.Highlights.Clear(); answer.Decisions.Clear(); answer.Actions.Clear();
            // citation numbers follow the page: summary, decisions, then action items
            foreach (var target in new[] { "h", "d", "a" })
                foreach (var (into, line) in kept.Where(x => (x.Into == answer.Highlights ? "h" : x.Into == answer.Decisions ? "d" : "a") == target))
                {
                    var mapped = new List<int>();
                    foreach (var n in line.Cites)
                    {
                        if (!order.TryGetValue(n, out var m)) { m = order.Count + 1; order[n] = m; }
                        mapped.Add(m);
                    }
                    var fixedLine = line with { Cites = mapped.OrderBy(x => x).ToList() };
                    (target == "h" ? answer.Highlights : target == "d" ? answer.Decisions : answer.Actions).Add(fixedLine);
                }
            foreach (var (oldN, newN) in order.OrderBy(o => o.Value))
                answer.Sources.Add(passages.First(p => p.N == oldN) with { N = newN });
            return answer;
        }

        // ------------------------------------------------------------------ the page

        private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

        private static string Cites(CitedLine l, IReadOnlyList<Passage> sources) =>
            string.Concat(l.Cites.Select(n =>
            {
                var p = sources.First(x => x.N == n);
                return $"<sup><a href=\"{E(p.Href)}\" data-open=\"route\" data-cite=\"{n}\" aria-label=\"{E($"Source {n}: {Label(p)}")}\">[{n}]</a></sup>";
            }));

        public static string Render(CitedAnswer a, bool dropped, IReadOnlyList<string> chatOnly, string? when = null)
        {
            var sb = new StringBuilder("<div data-cited-answer>");
            foreach (var t in chatOnly)
                sb.Append($"<p data-cited-note=\"chat-only\">This is based on the meeting chat only: no transcript exists for <b>{E(t)}</b>.</p>");
            if (a.Highlights.Count > 0)
            {
                sb.Append("<section data-cited-section=\"highlights\"><h4>What you missed</h4><ul>");
                foreach (var l in a.Highlights) sb.Append($"<li data-cited-item=\"highlight\">{E(l.Text)} {Cites(l, a.Sources)}</li>");
                sb.Append("</ul></section>");
            }
            if (a.Decisions.Count > 0)
            {
                sb.Append("<section data-cited-section=\"decisions\"><h4>Decisions</h4><ul>");
                foreach (var l in a.Decisions)
                    sb.Append($"<li data-cited-item=\"decision\"><span>{E(l.Text)}</span> <small data-cited-meta>Owner: {E(l.Owner ?? NotStated)} · Date: {E(l.Date ?? NotStated)}</small> {Cites(l, a.Sources)}</li>");
                sb.Append("</ul></section>");
            }
            if (a.Actions.Count > 0)
            {
                sb.Append("<section data-cited-section=\"actions\"><h4>Action items</h4><ul>");
                foreach (var l in a.Actions)
                {
                    var p = a.Sources.First(x => x.N == l.Cites[0]);
                    var sourceId = p.Kind == "message" ? p.MessageId?.ToString() : p.SourceId;
                    sb.Append($"<li data-cited-item=\"action\"><span>{E(l.Text)}</span> <small data-cited-meta>Owner: {E(l.Owner ?? NotStated)} · Date: {E(l.Date ?? NotStated)}</small> {Cites(l, a.Sources)} ");
                    sb.Append($"<button type=\"button\" class=\"vp:btn vp:btn-xs vp:btn-outline\" data-add-work-card data-card-kind=\"{E(p.Kind)}\" data-card-source=\"{E(sourceId)}\" data-card-second=\"{p.Second}\" data-card-title=\"{E(l.Text)}\" data-card-owner=\"{E(l.Owner)}\" data-card-date=\"{E(l.Date)}\" data-card-cite=\"{E($"{Label(p)} (cited as [{l.Cites[0]}])")}\" data-card-link=\"{E(p.Href)}\">Add as work card</button></li>");
                }
                sb.Append("</ul></section>");
            }
            if (a.Empty) sb.Append($"<p data-cited-none>{E(NotFound)}</p>");
            if (a.Sources.Count > 0)
            {
                sb.Append("<ol data-cited-sources aria-label=\"Sources\">");
                foreach (var p in a.Sources)
                    sb.Append($"<li value=\"{p.N}\"><a href=\"{E(p.Href)}\" data-open=\"route\">{E(Label(p))}</a>{(p.Who != null ? $" · {E(p.Who)}" : "")}: <q>{E(p.Text)}</q></li>");
                sb.Append("</ol>");
            }
            if (dropped) sb.Append($"<p data-cited-note=\"unavailable\">{E(NotAvailable)}</p>");
            sb.Append("</div>");
            return sb.ToString();
        }
    }
}
