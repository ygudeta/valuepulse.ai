using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>A caller's mistake, said in plain words (the tool returns it as an error and creates nothing).</summary>
public sealed class McpInputException(string message) : Exception(message);

/// <summary>
/// Reads and checks the arguments of the MCP build tools (create_dashboard, create_document, create_scenario). Pure
/// code, no I/O, so every rule is tested: only the listed arguments are read (anything else, such as "publish", is
/// ignored and reported back), sharing is never applied here (it becomes a pending item), formats and sizes are limited.
/// </summary>
public static class McpBuildInputs
{
    public const int MaxWidgets = 20;
    public const int MaxSqlLength = 8000;
    public const int MaxAnswerLength = 20000;
    public const int MaxRows = 500;
    public static readonly string[] DocumentFormats = { "docx", "xlsx", "pptx" };
    public static readonly string[] DashboardShareLevels = { "view", "ai" };
    public static readonly string[] ShareRoles = { "viewer", "commenter", "editor" };

    /// <summary>The arguments each build tool reads. Anything else is ignored.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Known = new Dictionary<string, string[]>
    {
        ["create_dashboard"] = new[] { "product_id", "name", "question", "widgets", "share" },
        ["create_document"] = new[] { "title", "format", "answer", "product_id", "share_with" },
        ["create_scenario"] = new[] { "product_id", "template", "name", "description", "parameters" },
    };

    /// <summary>Argument names the tool does not read (reported in the result so the client knows they had no effect).</summary>
    public static List<string> Ignored(string tool, JsonElement args)
    {
        var known = Known.GetValueOrDefault(tool) ?? Array.Empty<string>();
        return args.ValueKind != JsonValueKind.Object ? new() : args.EnumerateObject().Select(p => p.Name).Where(n => !known.Contains(n)).ToList();
    }

    private static string? Str(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static string Required(JsonElement args, string name, int max = 200)
    {
        var s = Str(args, name)?.Trim();
        if (string.IsNullOrEmpty(s)) throw new McpInputException($"{name} is required.");
        if (s.Length > max) throw new McpInputException($"{name} is too long (at most {max} characters).");
        return s;
    }

    /// <summary>The company-wide level asked for (view / ai), or null for a private dashboard. Anything else is refused.</summary>
    public static string? ShareLevel(JsonElement args)
    {
        var s = Str(args, "share")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(s) || s is "restricted" or "none" or "private") return null;
        if (!DashboardShareLevels.Contains(s)) throw new McpInputException("share must be 'view' or 'ai' (or left out for a private dashboard). Sharing waits for the owner's approval.");
        return s;
    }

    public static string Format(JsonElement args)
    {
        var f = (Str(args, "format") ?? "docx").Trim().ToLowerInvariant();
        if (!DocumentFormats.Contains(f)) throw new McpInputException("format must be docx, xlsx or pptx.");
        return f;
    }

    /// <summary>Who the file would be shared with: { "person_id": 12 | "team": "everyone", "role": "viewer|commenter|editor" }. Null when not asked.</summary>
    public static Dictionary<string, string>? ShareWith(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("share_with", out var sw) || sw.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (sw.ValueKind != JsonValueKind.Object) throw new McpInputException("share_with must be an object like {\"person_id\": 12, \"role\": \"viewer\"} or {\"team\": \"<team key>\", \"role\": \"viewer\"}.");
        var role = Str(sw, "role")?.Trim().ToLowerInvariant() ?? "viewer";
        if (!ShareRoles.Contains(role)) throw new McpInputException("share_with.role must be viewer, commenter or editor.");
        var team = Str(sw, "team")?.Trim();
        var change = new Dictionary<string, string> { ["role"] = role };
        if (!string.IsNullOrEmpty(team)) { change["team"] = team; return change; }
        if (sw.TryGetProperty("person_id", out var p) && (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var id) || p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out id)) && id > 0)
        {
            change["person"] = id.ToString();
            return change;
        }
        throw new McpInputException("share_with needs a person_id or a team.");
    }

    /// <summary>Read-only, single statement: what a dashboard widget may run.</summary>
    public static void CheckSql(string sql, IEnumerable<string>? blockedNames = null, McpWidgetSql.Scope? scope = null)
    {
        var s = sql.Trim().TrimEnd(';').Trim();
        if (s.Length == 0) throw new McpInputException("A widget has no query.");
        if (s.Length > MaxSqlLength) throw new McpInputException($"A widget's SQL is too long (at most {MaxSqlLength} characters).");
        if (!Regex.IsMatch(s, @"^\s*(select|with)\b", RegexOptions.IgnoreCase) || s.Contains(';') || Regex.IsMatch(s, @"--|/\*"))
            throw new McpInputException("A widget's SQL must be one read-only SELECT statement (no comments or semicolons).");
        if (Regex.IsMatch(s, @"\b(insert|update|delete|drop|alter|create|truncate|grant|merge|call|exec(ute)?|copy)\b", RegexOptions.IgnoreCase))
            throw new McpInputException("A widget's SQL must only read data.");
        var hit = FirstBlocked(s, blockedNames);
        if (hit != null) throw new McpInputException($"A widget uses '{hit}', which only the product's owners may see.");
        McpWidgetSql.Check(s, scope);
    }

    /// <summary>The first owners-only name that appears as a whole word in the text (null when none).</summary>
    public static string? FirstBlocked(string text, IEnumerable<string>? blockedNames)
    {
        foreach (var n in blockedNames ?? Array.Empty<string>())
            if (!string.IsNullOrWhiteSpace(n) && Regex.IsMatch(text, $@"(?<![A-Za-z0-9_]){Regex.Escape(n.Trim())}(?![A-Za-z0-9_])", RegexOptions.IgnoreCase)) return n.Trim();
        return null;
    }

    /// <summary>The widgets list: each needs a query. Nothing is created when any is wrong.</summary>
    /// <summary>
    /// The widgets for a "which X have the most Y" answer: a bar chart and a table of the same two columns, the label and
    /// the measure, with the measure named after what was ranked (not the query's internal rank_value). When the label
    /// column is unknown, or the query can't be wrapped (SQL Server's TOP), the ranking query itself is shown as a table.
    /// </summary>
    public static List<AnswerWidgetDto> RankingWidgets(string sql, string? labelColumn, string title)
    {
        var wrap = labelColumn is { Length: > 0 } && !sql.Contains("TOP ", StringComparison.OrdinalIgnoreCase)
                   && labelColumn.All(ch => char.IsLetterOrDigit(ch) || ch == '_');
        if (!wrap) return new() { new() { Title = title, Sql = sql, ChartType = "table" } };
        var quote = sql.Contains('`') ? "`" : "\"";
        var measure = MeasureName(title, labelColumn!);
        var two = $"SELECT {quote}{labelColumn}{quote}, rank_value AS {quote}{measure}{quote} FROM ({sql}) ranked ORDER BY rank_value DESC";
        return new()
        {
            new() { Title = title, Sql = two, ChartType = "bar", X = labelColumn, Y = new() { measure } },
            new() { Title = title + " (table)", Sql = two, ChartType = "table" },
        };
    }

    private static string MeasureName(string title, string labelColumn)
    {
        var words = new string(title.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = string.Join('_', words);
        if (name.Length > 60) name = name[..60].TrimEnd('_');
        return name.Length == 0 || char.IsAsciiDigit(name[0]) || string.Equals(name, labelColumn, StringComparison.OrdinalIgnoreCase) ? "rank_value" : name;
    }

    /// <summary>The bindings the workspace suggests for this template (what the app's Save starts from), or none.</summary>
    public static List<DatasetBinding>? SuggestedBindings(DecisionIqWorkspaceDto workspace, string template) =>
        workspace.Templates.FirstOrDefault(t => t.Spec.ValueKind == JsonValueKind.Object && t.Spec.TryGetProperty("id", out var id) && id.GetString() == template)?.Suggested;

    public static List<AnswerWidgetDto> Widgets(JsonElement args, IEnumerable<string>? blockedNames, McpWidgetSql.Scope? scope = null)
    {
        if (!args.TryGetProperty("widgets", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new McpInputException("widgets must be a list.");
        var items = arr.EnumerateArray().ToList();
        if (items.Count == 0) throw new McpInputException("widgets is empty: add at least one widget with a title and a SQL query.");
        if (items.Count > MaxWidgets) throw new McpInputException($"At most {MaxWidgets} widgets.");
        var list = new List<AnswerWidgetDto>();
        foreach (var w in items)
        {
            var sql = Str(w, "sql") ?? Str(w, "query");
            if (string.IsNullOrWhiteSpace(sql)) throw new McpInputException("Every widget needs a SQL query (sql). Nothing was created.");
            CheckSql(sql, blockedNames, scope);
            var chart = (Str(w, "chart_type") ?? Str(w, "chartType") ?? "table").ToLowerInvariant();
            if (chart is not ("table" or "bar" or "line" or "pie" or "kpi" or "area" or "map" or "scatter"))
                throw new McpInputException("chart_type must be table, bar, line, pie, area, scatter, kpi or map.");
            list.Add(new AnswerWidgetDto
            {
                Title = Str(w, "title")?.Trim() is { Length: > 0 } t ? (t.Length > 120 ? t[..120] : t) : $"Widget {list.Count + 1}",
                Description = Str(w, "description"), Sql = sql.Trim().TrimEnd(';'), ChartType = chart,
                X = Str(w, "x"), Series = Str(w, "series"),
                Y = w.TryGetProperty("y", out var y) && y.ValueKind == JsonValueKind.Array ? y.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList()
                    : Str(w, "y") is { } y1 ? new List<string> { y1 } : new(),
            });
        }
        return list;
    }

    /// <summary>The scenario's saved settings. Only the listed arguments; "publish" and the like are not read.</summary>
    public static (string Template, string Name, string? Description, Dictionary<string, JsonElement>? Parameters) Scenario(JsonElement args)
    {
        var template = Required(args, "template", 80);
        var name = Required(args, "name", 120);
        Dictionary<string, JsonElement>? parameters = null;
        if (args.TryGetProperty("parameters", out var p) && p.ValueKind != JsonValueKind.Null)
        {
            if (p.ValueKind != JsonValueKind.Object) throw new McpInputException("parameters must be an object.");
            parameters = p.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
        }
        return (template, name, Str(args, "description"), parameters);
    }

    // ---- documents ----

    /// <summary>The answer the client passes in, as text and an optional table (an ask result or plain text).</summary>
    public sealed record AnswerParts(string Text, List<string> Bullets, List<string> Columns, List<List<string>> Rows);

    public static AnswerParts Answer(JsonElement args)
    {
        if (!args.TryGetProperty("answer", out var a) || a.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) throw new McpInputException("answer is required (the text, table or ask result to put in the document).");
        var raw = a.GetRawText();
        if (raw.Length > MaxAnswerLength * 2) throw new McpInputException($"The answer is too long (at most {MaxAnswerLength} characters).");
        if (a.ValueKind == JsonValueKind.String)
        {
            var t = a.GetString()?.Trim() ?? "";
            if (t.Length == 0) throw new McpInputException("answer is empty.");
            if (t.Length > MaxAnswerLength) throw new McpInputException($"The answer is too long (at most {MaxAnswerLength} characters).");
            return new AnswerParts(t, new(), new(), new());
        }
        if (a.ValueKind != JsonValueKind.Object) throw new McpInputException("answer must be text or an object (an ask result).");
        string? S(string n) => Str(a, n);
        var text = S("answer") ?? S("headline") ?? S("text") ?? S("summary") ?? "";
        var bullets = new List<string>();
        if (a.TryGetProperty("highlights", out var h) && h.ValueKind == JsonValueKind.Array)
            bullets.AddRange(h.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).Take(20));
        if (S("reading") is { Length: > 0 } reading) bullets.Add("How the question was read: " + reading);
        var cols = new List<string>(); var rows = new List<List<string>>();
        if (a.TryGetProperty("ranking", out var r) && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("top", out var top) && top.ValueKind == JsonValueKind.Array)
        {
            cols.Add(Str(r, "entityName") ?? "Name"); cols.Add(Str(r, "label") ?? "Value");
            foreach (var x in top.EnumerateArray().Take(MaxRows))
                rows.Add(new List<string> { Str(x, "name") ?? "", x.TryGetProperty("value", out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText()) : "" });
        }
        else if (a.TryGetProperty("columns", out var c) && c.ValueKind == JsonValueKind.Array && a.TryGetProperty("rows", out var rr) && rr.ValueKind == JsonValueKind.Array)
        {
            cols.AddRange(c.EnumerateArray().Select(x => x.ToString()));
            foreach (var row in rr.EnumerateArray().Take(MaxRows))
                if (row.ValueKind == JsonValueKind.Array) rows.Add(row.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToList());
        }
        if (string.IsNullOrWhiteSpace(text) && bullets.Count == 0 && rows.Count == 0) throw new McpInputException("answer has no text or table to put in the document.");
        if (text.Length > MaxAnswerLength) throw new McpInputException($"The answer is too long (at most {MaxAnswerLength} characters).");
        return new AnswerParts(text.Trim(), bullets, cols, rows);
    }

    /// <summary>All the answer's words, for checking against owners-only names.</summary>
    public static string AllText(AnswerParts a) => string.Join("\n", new[] { a.Text }.Concat(a.Bullets).Concat(a.Columns).Concat(a.Rows.SelectMany(r => r)));

    private static string Cell(string s) => s.Replace("|", "/").Replace("\n", " ");

    /// <summary>The WorkIQ document the answer becomes (a report, a workbook or a short deck).</summary>
    public static WorkDoc Document(string title, string format, AnswerParts a)
    {
        var doc = new WorkDoc { Kind = format == "pptx" ? "deck" : "document", Format = format, Title = title, Date = DateTime.UtcNow.ToString("d MMM yyyy"), Summary = a.Text };
        var md = new StringBuilder();
        if (a.Text.Length > 0) md.AppendLine(a.Text).AppendLine();
        foreach (var b in a.Bullets) md.Append("- ").AppendLine(b);
        if (a.Rows.Count > 0 && a.Columns.Count > 0)
        {
            md.AppendLine();
            md.AppendLine("| " + string.Join(" | ", a.Columns.Select(Cell)) + " |");
            md.AppendLine("|" + string.Concat(a.Columns.Select(_ => " --- |")));
            foreach (var r in a.Rows) md.AppendLine("| " + string.Join(" | ", a.Columns.Select((_, i) => Cell(i < r.Count ? r[i] : ""))) + " |");
        }
        doc.Sections.Add(new WorkSection { Heading = "Answer", Markdown = md.ToString().TrimEnd() });
        if (format == "xlsx" && a.Rows.Count > 0)
        {
            doc.Sheets.Add(new WorkSheet
            {
                Name = "Answer", Title = title,
                Columns = a.Columns.Select(c => new WorkField { Name = c }).ToList(),
                Rows = a.Rows.Select(r => a.Columns.Select((_, i) => JsonSerializer.SerializeToElement(i < r.Count ? r[i] : "")).ToList()).ToList(),
            });
        }
        if (format == "pptx")
        {
            doc.Slides.Add(new WorkSlide { Layout = "cover", Title = title, Lead = a.Text.Length > 200 ? a.Text[..200] + "…" : a.Text });
            if (a.Bullets.Count > 0 || a.Text.Length > 0) doc.Slides.Add(new WorkSlide { Layout = "bullets", Title = "Answer", Lead = a.Text.Length > 0 ? a.Text : null, Bullets = a.Bullets.Take(8).ToList() });
            if (a.Rows.Count > 0) doc.Slides.Add(new WorkSlide { Layout = "table", Title = "Detail", Table = new WorkTable { Columns = a.Columns, Rows = a.Rows.Take(12).ToList() } });
        }
        return doc;
    }

    /// <summary>
    /// What the per-call audit row keeps of a build tool's arguments: ids, names and listed options only. Never the
    /// question, a widget's SQL, the answer's text or rows, a description or parameters.
    /// </summary>
    public static string AuditArguments(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return "";
        var parts = new List<string>();
        void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) parts.Add($"{key}={(value.Length > 120 ? value[..120] : value)}"); }
        static string? Id(JsonElement from, string key) => from.TryGetProperty(key, out var v)
            && long.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText(), out var id) ? id.ToString() : null;
        string? OneOf(string key, string[] allowed) => Str(args, key)?.Trim().ToLowerInvariant() is { } s && allowed.Contains(s) ? s : null;
        Add("product_id", Id(args, "product_id"));
        Add("name", Str(args, "name"));
        Add("title", Str(args, "title"));
        Add("template", Str(args, "template"));
        Add("format", OneOf("format", DocumentFormats));
        Add("share", OneOf("share", DashboardShareLevels));
        if (args.TryGetProperty("widgets", out var w) && w.ValueKind == JsonValueKind.Array) Add("widgets", w.GetArrayLength().ToString());
        if (args.TryGetProperty("share_with", out var sw) && sw.ValueKind == JsonValueKind.Object)
        {
            Add("share_person", Id(sw, "person_id"));
            Add("share_team", Str(sw, "team"));
        }
        return string.Join("; ", parts);
    }

    /// <summary>Plain text of what an id/name audit entry may carry: never answer text, rows or tokens.</summary>
    public static string AuditDetail(string? productId, string name, string? extra = null) =>
        $"name={(name.Length > 120 ? name[..120] : name)}" + (productId != null ? $"; product={productId}" : "") + (extra != null ? $"; {extra}" : "");
}
