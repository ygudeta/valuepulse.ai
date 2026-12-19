using System.Globalization;
using System.Text;

namespace ValuePulse.Backend.API.Services.Import;

/// <summary>A small RFC 4180 reader: quotes, commas, semicolons or tabs, and line breaks inside quoted fields.</summary>
public static class ImportCsv
{
    public const int MaxBytes = 5 << 20, MaxRows = 5000, MaxColumns = 100;

    public static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[3..] : bytes);

    public static char Detect(string text)
    {
        var first = text.Split('\n', 2)[0];
        var best = ',';
        var most = first.Count(c => c == ',');
        foreach (var d in new[] { ';', '\t' }) { var n = first.Count(c => c == d); if (n > most) { most = n; best = d; } }
        return best;
    }

    public static List<List<string>> Parse(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false; var wasQuoted = false;
        void EndCell() { row.Add(cell.ToString()); cell.Clear(); wasQuoted = false; if (row.Count > MaxColumns) throw new ImportRefusedException($"The file has more than {MaxColumns} columns."); }
        void EndRow()
        {
            EndCell();
            if (row.Count > 1 || row[0].Length > 0 || wasQuoted) rows.Add(row);
            row = new List<string>();
            if (rows.Count > MaxRows + 1) throw new ImportRefusedException($"The file has more than {MaxRows} rows. Split it into smaller files.");
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) { quoted = true; wasQuoted = true; }
            else if (c == delimiter) EndCell();
            else if (c == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') i++; EndRow(); }
            else if (c == '\n') EndRow();
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    /// <summary>A cell a spreadsheet would run as a formula (or that hides something) when opened: starts with = + - @ tab or carriage return.</summary>
    public static bool FormulaLike(string? s) => !string.IsNullOrEmpty(s) && "=+-@\t\r".Contains(s[0]);

    /// <summary>For a cell written into a downloaded report: formula-like text gets a leading apostrophe so it stays text.</summary>
    public static string Neutralise(string? s) => FormulaLike(s) ? "'" + s : s ?? "";

    public static string Quote(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

public sealed class WorkMapping
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Type { get; set; }
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public string? Assignee { get; set; }
    public string? Due { get; set; }
    public string? Labels { get; set; }
}

public sealed class WorkRow
{
    public int Row { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string Type { get; set; } = "Task";
    public string Status { get; set; } = "Backlog";
    public string Priority { get; set; } = "Medium";
    public long? AssigneeId { get; set; }
    public string? Due { get; set; }
    public List<string> Labels { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public bool Skip { get; set; }
    /// <summary>After the import: the key of the item made (or why none was).</summary>
    public string? Result { get; set; }
}

public sealed class WorkPlan
{
    public string Csv { get; set; } = "";
    public char Delimiter { get; set; } = ',';
    public List<string> Headers { get; set; } = new();
    public WorkMapping? Mapping { get; set; }
    public List<WorkRow> Rows { get; set; } = new();
}

public sealed class WorkImportReport
{
    public int Total { get; set; }
    public int Create { get; set; }
    public int Skipped { get; set; }
    public int WithNotes { get; set; }
    public int KeptAsText { get; set; }
    public List<WorkRow> Rows { get; set; } = new();
}

public static class WorkImportPlanner
{
    private static readonly string[] Types = { "Task", "Bug", "Feature", "Chore", "Epic" };
    private static readonly string[] Statuses = { "Backlog", "InProgress", "InReview", "Done" };
    private static readonly string[] Priorities = { "Low", "Medium", "High", "Urgent" };
    private static readonly string[] DateFormats = { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "M/d/yyyy", "d MMM yyyy", "d-MMM-yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d/MMM/yy", "yyyy/MM/dd", "dd.MM.yyyy" };

    private static string Norm(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static WorkMapping Suggest(List<string> headers)
    {
        string? Find(params string[] names) => headers.FirstOrDefault(h => names.Contains(Norm(h)));
        return new WorkMapping
        {
            Title = Find("title", "summary", "name", "subject"), Description = Find("description", "body", "details", "notes"),
            Type = Find("type", "issuetype", "workitemtype"), Status = Find("status", "state"), Priority = Find("priority"),
            Assignee = Find("assigneeemail", "assignee", "assignedto", "owner", "email"), Due = Find("due", "duedate", "deadline", "targetdate"),
            Labels = Find("labels", "label", "tags"),
        };
    }

    private static string? OneOf(string? v, string[] allowed, Dictionary<string, string> synonyms)
    {
        var n = Norm(v ?? "");
        if (n.Length == 0) return null;
        return allowed.FirstOrDefault(a => Norm(a) == n) ?? synonyms.GetValueOrDefault(n);
    }

    private static readonly Dictionary<string, string> TypeWords = new()
    {
        ["story"] = "Feature", ["userstory"] = "Feature", ["newfeature"] = "Feature", ["improvement"] = "Feature", ["enhancement"] = "Feature",
        ["defect"] = "Bug", ["issue"] = "Bug", ["subtask"] = "Task", ["todo"] = "Task", ["maintenance"] = "Chore",
    };
    private static readonly Dictionary<string, string> StatusWords = new()
    {
        ["todo"] = "Backlog", ["open"] = "Backlog", ["new"] = "Backlog", ["tobedone"] = "Backlog", ["selectedfordevelopment"] = "Backlog",
        ["doing"] = "InProgress", ["started"] = "InProgress", ["wip"] = "InProgress", ["review"] = "InReview", ["codereview"] = "InReview",
        ["closed"] = "Done", ["resolved"] = "Done", ["complete"] = "Done", ["completed"] = "Done", ["finished"] = "Done",
    };
    private static readonly Dictionary<string, string> PriorityWords = new()
    {
        ["lowest"] = "Low", ["minor"] = "Low", ["normal"] = "Medium", ["med"] = "Medium", ["major"] = "High", ["critical"] = "Urgent", ["highest"] = "Urgent", ["blocker"] = "Urgent",
    };

    /// <param name="people">Active people by lower-case email.</param>
    public static WorkImportReport Build(WorkPlan plan, WorkMapping map, Dictionary<string, long> people)
    {
        string Col(string? name, List<string> cells) { var i = name == null ? -1 : plan.Headers.IndexOf(name); return i >= 0 && i < cells.Count ? cells[i] : ""; }
        var all = ImportCsv.Parse(plan.Csv, plan.Delimiter);
        var report = new WorkImportReport();
        for (var r = 1; r < all.Count; r++)
        {
            var cells = all[r];
            var row = new WorkRow { Row = r + 1 };
            // a formula-like cell is never touched: it is stored as the exact text the file holds
            void Text(string field, string value) { if (ImportCsv.FormulaLike(value)) { row.Notes.Add($"{field} starts with '{(value[0] == '\t' ? "tab" : value[0] == '\r' ? "return" : value[0].ToString())}': kept as text, never run as a formula."); report.KeptAsText++; } }

            var title = Col(map.Title, cells).Replace("\0", "");
            if (title.Trim().Length == 0) { row.Skip = true; row.Notes.Add("No title: row skipped."); }
            else if (title.Trim().Length > 200) { row.Skip = true; row.Notes.Add("Title is longer than 200 characters: row skipped."); }
            else { row.Title = title.Trim(); Text("Title", title); }

            var desc = Col(map.Description, cells).Replace("\0", "");
            if (desc.Trim().Length > 8000) row.Notes.Add("Description is longer than 8000 characters: left empty.");
            else if (desc.Trim().Length > 0) { row.Description = desc.Trim(); Text("Description", desc); }

            var rawType = Col(map.Type, cells);
            if (rawType.Trim().Length > 0)
            {
                var t = OneOf(rawType, Types, TypeWords);
                if (t == null) row.Notes.Add($"Type '{Cut(rawType)}' is not known: used Task.");
                else row.Type = t;
            }
            var rawStatus = Col(map.Status, cells);
            if (rawStatus.Trim().Length > 0)
            {
                var s = OneOf(rawStatus, Statuses, StatusWords);
                if (s == null) row.Notes.Add($"Status '{Cut(rawStatus)}' is not known: used Backlog.");
                else row.Status = s;
            }
            var rawPriority = Col(map.Priority, cells);
            if (rawPriority.Trim().Length > 0)
            {
                var p = OneOf(rawPriority, Priorities, PriorityWords);
                if (p == null) row.Notes.Add($"Priority '{Cut(rawPriority)}' is not known: used Medium.");
                else row.Priority = p;
            }
            var rawAssignee = Col(map.Assignee, cells).Trim();
            if (rawAssignee.Length > 0)
            {
                if (people.TryGetValue(rawAssignee.ToLowerInvariant(), out var id)) row.AssigneeId = id;
                else row.Notes.Add($"Assignee '{Cut(rawAssignee)}' matches nobody in the company: left empty.");
            }
            var rawDue = Col(map.Due, cells).Trim();
            if (rawDue.Length > 0)
            {
                if (DateTime.TryParseExact(rawDue, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                    || DateTime.TryParse(rawDue, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d))
                    row.Due = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                else row.Notes.Add($"Due date '{Cut(rawDue)}' is not a date: left empty.");
            }
            var rawLabels = Col(map.Labels, cells);
            if (rawLabels.Trim().Length > 0)
            {
                var parts = rawLabels.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().Replace("\0", "")).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var tooLong = parts.Where(x => x.Length > 40).ToList();
                if (tooLong.Count > 0) row.Notes.Add($"{tooLong.Count} label(s) longer than 40 characters: skipped.");
                parts = parts.Where(x => x.Length <= 40).ToList();
                if (parts.Count > 10) { row.Notes.Add("More than 10 labels: kept the first 10."); parts = parts.Take(10).ToList(); }
                foreach (var l in parts) Text("Label", l);
                row.Labels = parts;
            }
            report.Rows.Add(row);
        }
        report.Total = report.Rows.Count;
        report.Skipped = report.Rows.Count(x => x.Skip);
        report.Create = report.Total - report.Skipped;
        report.WithNotes = report.Rows.Count(x => x.Notes.Count > 0);
        return report;
    }

    private static string Cut(string s) => s.Length > 40 ? s[..40] + "…" : s;

    /// <summary>The downloadable report: one line per row, every cell neutralised so a spreadsheet never runs it.</summary>
    public static string ReportCsv(IEnumerable<WorkRow> rows)
    {
        var sb = new StringBuilder("row,title,result,notes\r\n");
        foreach (var r in rows)
        {
            var result = r.Result ?? (r.Skip ? "skipped" : "will be created");
            sb.Append(r.Row).Append(',').Append(ImportCsv.Quote(ImportCsv.Neutralise(r.Title ?? ""))).Append(',')
              .Append(ImportCsv.Quote(ImportCsv.Neutralise(result))).Append(',').Append(ImportCsv.Quote(ImportCsv.Neutralise(string.Join(" ", r.Notes)))).Append("\r\n");
        }
        return sb.ToString();
    }
}
