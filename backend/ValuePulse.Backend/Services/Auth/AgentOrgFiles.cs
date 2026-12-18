using System.Text.Json;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>Reads an agent organization's files: the tables of ORG.md and the ticket routing. Text only; nothing is run.</summary>
public static class AgentOrgFiles
{
    public sealed record Row(string Text, Dictionary<string, string> Cells, List<string> Bots)
    {
        public string? Cell(string header) => Cells.FirstOrDefault(c => c.Key.Contains(header, StringComparison.OrdinalIgnoreCase)).Value;
    }

    private static string Plain(string s) => s.Replace("**", "").Replace("`", "").Trim();

    private static string[] Split(string line) => line.Trim().Trim('|').Split('|').Select(Plain).ToArray();

    /// <summary>Every row of every markdown table, with the bots it names.</summary>
    public static List<Row> Rows(string? markdown, IReadOnlyCollection<(string Bot, string Name)> bots)
    {
        var rows = new List<Row>();
        var lines = (markdown ?? "").Replace("\r", "").Split('\n');
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith('|') || !IsRule(lines[i + 1])) continue;
            var headers = Split(lines[i]);
            for (i += 2; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
            {
                var cells = Split(lines[i]);
                var map = new Dictionary<string, string>();
                for (var c = 0; c < headers.Length && c < cells.Length; c++) map[headers[c].Length > 0 ? headers[c] : $"column {c}"] = cells[c];
                // the bot column, or the first one; "reviewer-spec / -bugs" names both
                var key = map.FirstOrDefault(m => m.Key.Contains("bot", StringComparison.OrdinalIgnoreCase)).Value ?? cells.FirstOrDefault() ?? "";
                var named = Named(key);
                rows.Add(new Row(lines[i].Trim(), map, bots.Where(b => named.Contains(b.Bot, StringComparer.OrdinalIgnoreCase)
                    || named.Contains(b.Name, StringComparer.OrdinalIgnoreCase)).Select(b => b.Bot).ToList()));
            }
            i--;
        }
        return rows;
    }

    private static bool IsRule(string line) => line.TrimStart().StartsWith('|') && line.Contains("---") && line.All(c => c is '|' or '-' or ':' or ' ');

    private static List<string> Named(string cell)
    {
        var parts = cell.Split(new[] { '/', ',', '(', ')', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var first = parts.FirstOrDefault(p => p.Contains('-') && !p.StartsWith('-'));
        if (first != null)
        {
            var prefix = first[..first.IndexOf('-')];
            parts = parts.Select(p => p.StartsWith('-') ? prefix + p : p).ToList();
        }
        return parts;
    }

    /// <summary>"a, b (c, d); e" → a | b (c, d) | e.</summary>
    public static List<string> Items(string? text)
    {
        var items = new List<string>();
        var depth = 0;
        var at = new System.Text.StringBuilder();
        foreach (var c in text ?? "")
        {
            if (c == '(') depth++;
            if (c == ')') depth--;
            if (c is ',' or ';' && depth <= 0) { items.Add(at.ToString().Trim()); at.Clear(); }
            else at.Append(c);
        }
        items.Add(at.ToString().Trim());
        return items.Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ticket area → pm, builder, designer, qa[]: the areas this bot has a part in.</summary>
    public static List<AgentArea> Areas(JsonElement? routing, string bot)
    {
        var areas = new List<AgentArea>();
        if (routing is not { ValueKind: JsonValueKind.Object } root) return areas;
        if (root.TryGetProperty("areas", out var nested) && nested.ValueKind == JsonValueKind.Object) root = nested;
        foreach (var area in root.EnumerateObject().Where(a => a.Value.ValueKind == JsonValueKind.Object))
            foreach (var part in area.Value.EnumerateObject())
            {
                var names = part.Value.ValueKind == JsonValueKind.Array
                    ? part.Value.EnumerateArray().Select(v => v.ToString()) : new[] { part.Value.ToString() };
                if (names.Contains(bot))
                    areas.Add(new AgentArea(area.Name, part.Name switch { "pm" => "product", "qa" => "QA", var p => p }));
            }
        return areas;
    }
}
