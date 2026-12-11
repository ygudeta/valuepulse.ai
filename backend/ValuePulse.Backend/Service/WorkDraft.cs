using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Service;

/// <summary>
/// The writer streams its JSON; this turns the text so far into a readable draft for the panel (slides with their
/// points, report sections with their text, sheets with their columns and first rows), so people watch the document
/// being written instead of a spinner.
/// </summary>
public static class WorkDraft
{
    /// <summary>JSON cut off mid-way, closed so it parses: an open string is ended, a dangling key gets null, open arrays and objects are closed.</summary>
    public static JsonNode? Partial(string text)
    {
        var start = text.IndexOf('{');
        if (start < 0) return null;
        var sb = new StringBuilder();
        var stack = new Stack<(char Kind, bool ExpectKey)>();
        bool inString = false, escaped = false, stringIsKey = false, pendingKey = false;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            sb.Append(c);
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') { inString = false; pendingKey = stringIsKey; }
                continue;
            }
            switch (c)
            {
                case '"':
                    inString = true;
                    stringIsKey = stack.Count > 0 && stack.Peek().Kind == '{' && stack.Peek().ExpectKey;
                    break;
                case '{': stack.Push(('{', true)); break;
                case '[': stack.Push(('[', false)); break;
                case '}': case ']': if (stack.Count > 0) stack.Pop(); if (stack.Count == 0) return Parse(sb.ToString()); break;
                case ':': pendingKey = false; if (stack.Count > 0 && stack.Peek().Kind == '{') { stack.Pop(); stack.Push(('{', false)); } break;
                case ',': if (stack.Count > 0 && stack.Peek().Kind == '{') { stack.Pop(); stack.Push(('{', true)); } break;
            }
        }
        if (inString)
        {
            if (escaped) sb.Length--;
            sb.Append('"');
            if (stringIsKey) sb.Append(":null");
        }
        else if (pendingKey) sb.Append(":null");
        var s = sb.ToString().TrimEnd();
        if (s.EndsWith(':')) s += "null";
        s = s.TrimEnd(',');
        // a number or literal cut short ("12." or "tru") parses badly: drop it
        s = Regex.Replace(s, @"(?<=[:\[,])\s*(-?\d+\.|-|t|tr|tru|f|fa|fal|fals|n|nu|nul)$", "null");
        var close = new StringBuilder(s);
        foreach (var (kind, _) in stack) close.Append(kind == '{' ? '}' : ']');
        return Parse(close.ToString());
    }

    private static JsonNode? Parse(string s)
    {
        try { return JsonNode.Parse(s); } catch { return null; }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToString();
    private static string Clean(string? s) => Regex.Replace(s ?? "", @"\s*(\[\d{1,2}\])+", "").Replace("**", "");

    /// <summary>what the panel draws while the writer works (null until there is something to show)</summary>
    public static JsonObject? Of(JsonNode? root, string kind)
    {
        if (root is not JsonObject o) return null;
        var d = new JsonObject { ["title"] = Clean(Str(o["title"])) };
        if (kind == "deck" && o["slides"] is JsonArray slides)
        {
            var list = new JsonArray();
            foreach (var s in slides.OfType<JsonObject>())
            {
                var lines = new List<string>();
                if (Str(s["lead"]) is { Length: > 0 } lead) lines.Add(lead);
                if (s["bullets"] is JsonArray b) lines.AddRange(b.Select(Str).Where(x => !string.IsNullOrEmpty(x))!);
                if (s["stats"] is JsonArray st) lines.AddRange(st.OfType<JsonObject>().Select(x => $"{Str(x["value"])} {Str(x["label"])}".Trim()));
                if (s["columns"] is JsonArray cols) lines.AddRange(cols.OfType<JsonObject>().Select(x => Str(x["heading"]) ?? ""));
                if (s["steps"] is JsonArray steps) lines.AddRange(steps.OfType<JsonObject>().Select(x => Str(x["title"]) ?? ""));
                if (Str(s["quote"]) is { Length: > 0 } q) lines.Add(q);
                if (s["chart"] is JsonObject ch) lines.Add($"{(Str(ch["type"]) ?? "column")} chart: {Str(ch["title"])}{(ch["categories"] is JsonArray cats && cats.Count > 0 ? $" ({cats.Count} points)" : "")}");
                if (s["table"] is JsonObject tb && tb["columns"] is JsonArray tc)
                    lines.Add($"Table: {string.Join(", ", tc.Select(Str))}{(tb["rows"] is JsonArray tr && tr.Count > 0 ? $" · {tr.Count} rows" : "")}");
                if (Str(s["notes"]) is { Length: > 0 } notes) lines.Add("Notes: " + notes);
                list.Add(new JsonObject
                {
                    ["layout"] = Str(s["layout"]) ?? "bullets",
                    ["title"] = Clean(Str(s["title"])),
                    ["lines"] = new JsonArray(lines.Where(l => l.Length > 0).Take(6).Select(l => (JsonNode)Clean(l)).ToArray()),
                });
            }
            d["slides"] = list;
            return list.Count > 0 || d["title"]?.ToString().Length > 0 ? d : null;
        }
        if (kind == "workbook")
        {
            var sheets = new JsonArray();
            foreach (var s in (o["sheets"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var cols = (s["columns"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(c => (JsonNode)(Str(c["name"]) ?? "")).ToArray();
                var rows = (s["rows"] as JsonArray ?? new JsonArray()).OfType<JsonArray>().ToList();
                sheets.Add(new JsonObject
                {
                    ["name"] = Str(s["name"]) ?? "",
                    ["title"] = Clean(Str(s["title"])),
                    ["fromTable"] = Str(s["fromTable"]),
                    ["columns"] = new JsonArray(cols),
                    ["rowCount"] = rows.Count,
                    ["rows"] = new JsonArray(rows.TakeLast(12).Select(r => (JsonNode)new JsonArray(r.Select(v => (JsonNode?)(v == null ? "" : Clean(Str(v)))).ToArray())).ToArray()),
                });
            }
            d["summary"] = Clean(Str(o["summary"]));
            d["findings"] = new JsonArray((o["findings"] as JsonArray ?? new JsonArray()).Select(f => (JsonNode)Clean(Str(f))).ToArray());
            d["sheets"] = sheets;
            return d;
        }
        // a report: the text as it is written (the newest part when long)
        d["subtitle"] = Clean(Str(o["subtitle"]));
        d["summary"] = Clean(Str(o["summary"]));
        var sections = new JsonArray();
        foreach (var s in (o["sections"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            sections.Add(new JsonObject { ["heading"] = Clean(Str(s["heading"])), ["markdown"] = Clean(Str(s["markdown"])) });
        // keep the message small: earlier sections as headings only once there is a lot of text
        var total = 0;
        for (var i = sections.Count - 1; i >= 0; i--)
        {
            var md = sections[i]!["markdown"]!.ToString();
            total += md.Length;
            if (total > 6000) sections[i]!["markdown"] = "";
        }
        d["sections"] = sections;
        return d;
    }
}
