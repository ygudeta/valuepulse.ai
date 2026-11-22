using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace ValuePulse.Backend.API.Service;

/// <summary>
/// Workbooks. Every tab is laid out once, cell by cell (<see cref="Layout"/>); the .xlsx is written from that layout
/// and the chat preview draws the same layout (<see cref="Grid"/>), so what the person sees is what Excel opens.
/// Style (from the spreadsheet guide): one font in two sizes, a plain unfilled title with a thin rule, a dark header
/// row with white text, light gray row rules, no gridlines, frozen headers, text left and numbers right with explicit
/// formats, totals and derived values as formulas, charts bound to the cells, a Summary tab first and Sources last.
/// </summary>
public static partial class WorkFiles
{
    private const string XFont = "Arial", Navy = "1E2761";

    private sealed class XCell
    {
        public object? V;      // string | double
        public string? F;      // formula without "="
        public string Style = "text";
    }

    private sealed class XChart
    {
        public int Col, Row, Cols = 8, Rows = 16;
        public WorkChart Chart = new();
        public string Fmt = "#,##0.0";
        public string CatRef = "";
        public List<string> NameRefs = new(), ValRefs = new();
    }

    private sealed class XSheet
    {
        public string Name = "";
        public string? Color;
        public readonly SortedDictionary<int, SortedDictionary<int, XCell>> Cells = new();
        public readonly Dictionary<int, double> Widths = new();
        public int? Freeze;
        public readonly List<XChart> Charts = new();

        public XCell Set(int r, int c, object? v, string style = "text", string? f = null)
        {
            if (!Cells.TryGetValue(r, out var row)) Cells[r] = row = new();
            return row[c] = new XCell { V = v, F = f, Style = style };
        }
        public XCell? Get(int r, int c) => Cells.TryGetValue(r, out var row) && row.TryGetValue(c, out var x) ? x : null;
    }

    public static string ColName(int c)
    {
        var s = "";
        for (; c > 0; c = (c - 1) / 26) s = (char)('A' + (c - 1) % 26) + s;
        return s;
    }

    private static string SheetRef(string sheet) => "'" + sheet.Replace("'", "''") + "'";

    // ------------------------------------------------------------------ data tables → sheets

    private static readonly Regex NumberText = new(@"^[\s(]*[-+]?[$€£]?\s*[-+]?\d[\d,]*(\.\d+)?\s*(%|[KMBT]|bn|m)?[\s)]*$", RegexOptions.IgnoreCase);

    private static double? ParseNumber(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = Cite.Replace(s, "").Trim();
        var neg = t.StartsWith("(") && t.EndsWith(")") || t.Contains('-') && t.IndexOf('-') < t.IndexOfAny("0123456789".ToCharArray());
        var m = Regex.Match(t.Replace(",", ""), @"\d+(\.\d+)?");
        if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return neg ? -v : v;
    }

    /// <summary>"fromTable" sheets get the data product's rows as they are, with each column's type read from its values; sheet names made unique and valid.</summary>
    public static void Resolve(WorkDoc d, List<WorkDataTable> tables)
    {
        foreach (var s in d.Sheets)
        {
            var t = string.IsNullOrWhiteSpace(s.FromTable) ? null : tables.FirstOrDefault(x => x.Id.Equals(s.FromTable.Trim(), StringComparison.OrdinalIgnoreCase));
            if (t == null) continue;
            var keep = s.Columns.Where(c => !string.IsNullOrWhiteSpace(c.Formula)).ToList();   // formula columns the writer added
            s.Columns = t.Columns.Select((name, i) =>
            {
                var vals = t.Rows.Select(r => i < r.Count ? r[i] : null).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
                var type = "text";
                if (vals.Count > 0 && vals.All(v => Regex.IsMatch(v!.Trim(), @"^\d{4}-\d{2}-\d{2}([ T].*)?$"))) type = "date";
                else if (vals.Count > 0 && vals.All(v => NumberText.IsMatch(v!)))
                    type = vals.Any(v => v!.Contains('%')) ? "percent" : vals.Any(v => v!.Contains('$')) ? "currency"
                        : vals.All(v => !v!.Contains('.')) ? "integer" : "number";
                // "booking_month" -> "Booking month"
                var label = name.Contains('_') || name == name.ToLowerInvariant() ? Regex.Replace(name.Replace('_', ' ').Trim(), @"\s+", " ") : name;
                if (label.Length > 0) label = char.ToUpperInvariant(label[0]) + label[1..];
                return new WorkField { Name = label, Type = type };
            }).ToList();
            s.Rows = t.Rows.Take(500).Select(r => r.Select(v => JsonSerializer.SerializeToElement(v)).ToList()).ToList();
            // the writer named columns as the data product does: point its chart and key figures at the new labels
            var renamed = t.Columns.Zip(s.Columns, (raw, f) => (raw, f.Name)).ToDictionary(x => x.raw, x => x.Name, StringComparer.OrdinalIgnoreCase);
            string Pretty(string? n) => n != null && renamed.TryGetValue(n, out var p) ? p : n ?? "";
            if (s.Chart != null) { s.Chart.Category = Pretty(s.Chart.Category); s.Chart.Values = s.Chart.Values.Select(Pretty).ToList(); }
            foreach (var k in d.KeyFigures ?? new()) if (k.Sheet.Equals(s.Name, StringComparison.OrdinalIgnoreCase)) k.Column = Pretty(k.Column);
            s.Columns.AddRange(keep);
            s.Title ??= t.Title;
        }
        // valid, unique tab names (Summary and Sources are taken)
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Summary", "Sources" };
        foreach (var s in d.Sheets)
        {
            var n = Regex.Replace(s.Name ?? "", @"[\[\]:*?/\\']", " ").Trim();
            if (n.Length == 0) n = "Data";
            if (n.Length > 28) n = n[..28].Trim();
            var name = n;
            for (var k = 2; used.Contains(name); k++) name = $"{n} {k}";
            used.Add(name);
            s.Name = name;
        }
        d.Sheets = d.Sheets.Where(s => s.Columns.Count > 0 && (s.Rows.Count > 0)).Take(6).ToList();
    }

    // ------------------------------------------------------------------ layout

    private static string NumStyle(string type, IEnumerable<double> values)
    {
        var big = values.Select(Math.Abs).DefaultIfEmpty(0).Max() >= 10000;
        if (big && type == "currency") return "cur0";
        if (big && type is "number" or "integer") return "int";
        var dec = values.Select(v => { var s = Math.Abs(v).ToString("0.##", CultureInfo.InvariantCulture); var i = s.IndexOf('.'); return i < 0 ? 0 : s.Length - i - 1; }).DefaultIfEmpty(0).Max();
        return type switch
        {
            "percent" => "pct",
            "currency" => dec == 0 ? "cur0" : dec == 1 ? "cur1" : "cur2",
            "date" => "date",
            "integer" => "int",
            _ => dec == 0 ? "int" : dec == 1 ? "num1" : "num2",
        };
    }

    private static readonly Dictionary<string, string> ExcelFormats = new()
    {
        ["int"] = "#,##0", ["num1"] = "#,##0.0", ["num2"] = "#,##0.00", ["pct"] = "0.0%",
        ["cur0"] = "\"$\"#,##0", ["cur1"] = "\"$\"#,##0.0", ["cur2"] = "\"$\"#,##0.00", ["date"] = "yyyy-mm-dd", ["month"] = "mmm yyyy",
    };

    private static string Display(object? v, string style)
    {
        if (v is not double d) return v?.ToString() ?? "";
        var fmt = style.Contains('-') ? style[(style.LastIndexOf('-') + 1)..] : style;
        string Money(string f) => (d < 0 ? "-$" : "$") + Math.Abs(d).ToString(f, CultureInfo.InvariantCulture);
        return fmt switch
        {
            "pct" => d.ToString("0.0%", CultureInfo.InvariantCulture),
            "cur0" => Money("#,##0"), "cur1" => Money("#,##0.0"), "cur2" => Money("#,##0.00"),
            "date" => DateTime.FromOADate(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "month" => DateTime.FromOADate(d).ToString("MMM yyyy", CultureInfo.InvariantCulture),
            "num1" => d.ToString("#,##0.0", CultureInfo.InvariantCulture),
            "num2" => d.ToString("#,##0.00", CultureInfo.InvariantCulture),
            "int" => d.ToString("#,##0", CultureInfo.InvariantCulture),
            _ => d.ToString("#,##0.##", CultureInfo.InvariantCulture),
        };
    }

    private static readonly Regex SafeFormula = new(@"^=?[A-Z0-9{}r+\-*/().,:$ ""<>=&%]+$");
    private static readonly HashSet<string> Functions = new() { "ROUND", "IFERROR", "ABS", "MIN", "MAX", "SUM", "AVERAGE", "IF" };

    /// <summary>"=D{r}/C{r}" on row 7 → "IFERROR(D7/C7,\"\")"; null when it uses anything but cells, numbers, operators and a few functions</summary>
    private static string? RowFormula(string? template, int row, int first = 0, int last = 0)
    {
        if (string.IsNullOrWhiteSpace(template)) return null;
        // {first} and {last}: the table's first and last data rows (a share of the total: =C{r}/SUM(C{first}:C{last}))
        var t = template.Trim().Replace("{first}", first.ToString()).Replace("{last}", last.ToString());
        if (!SafeFormula.IsMatch(t)) return null;
        if (Regex.Matches(t, @"[A-Z]{2,}(?=\()").Any(m => !Functions.Contains(m.Value))) return null;
        var f = t.TrimStart('=').Replace("{r}", row.ToString());
        if (Regex.IsMatch(f, @"\{|\}")) return null;
        return f.Contains('/') && !f.StartsWith("IFERROR(") ? $"IFERROR({f},\"\")" : f;
    }

    /// <summary>the formula's value from the row's cells (arithmetic only), so the file shows numbers before Excel recalculates</summary>
    private static double? Evaluate(string formula, XSheet sh)
    {
        var f = formula;
        var m = Regex.Match(f, "^IFERROR\\((.*),\"\"\\)$");
        if (m.Success) f = m.Groups[1].Value;
        if (Regex.IsMatch(f, @"[A-Z]{2,}\(")) return null;
        var missing = false;
        var expr = Regex.Replace(f, @"\$?([A-Z]{1,2})\$?(\d+)", x =>
        {
            var col = 0;
            foreach (var ch in x.Groups[1].Value) col = col * 26 + (ch - 'A' + 1);
            var cell = sh.Get(int.Parse(x.Groups[2].Value), col);
            if (cell?.V is double v) return "(" + v.ToString("R", CultureInfo.InvariantCulture) + ")";
            missing = true;
            return "0";
        });
        if (missing || !Regex.IsMatch(expr, @"^[0-9.+\-*/() E]+$")) return null;
        try
        {
            var r = Convert.ToDouble(new System.Data.DataTable().Compute(expr, null), CultureInfo.InvariantCulture);
            return double.IsFinite(r) ? r : null;
        }
        catch { return null; }
    }

    private static string SourcesOf(string? text, WorkDoc d)
    {
        var names = Regex.Matches(text ?? "", @"\[(\d{1,2})\]").Select(m => d.Sources.FirstOrDefault(s => s.N == int.Parse(m.Groups[1].Value))?.Site)
            .Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        var plain = Cite.Replace(text ?? "", "").Trim();
        return names.Count == 0 ? plain : $"{plain.TrimEnd('.')}. Source: {string.Join(", ", names)}";
    }

    private static List<XSheet> Layout(WorkDoc d)
    {
        var data = new List<(WorkSheet Spec, XSheet Sheet, int Header, int First, int Last, Dictionary<string, int> Cols, Dictionary<int, string> Styles)>();

        foreach (var spec in d.Sheets)
        {
            var sh = new XSheet { Name = spec.Name };
            sh.Widths[1] = 2;
            sh.Set(2, 2, WorkStyle.Title(spec.Title ?? spec.Name), "title");
            if (!string.IsNullOrWhiteSpace(spec.Note)) sh.Set(3, 2, SourcesOf(spec.Note, d), "note");
            const int header = 5, first = 6;
            var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var styles = new Dictionary<int, string>();
            for (var i = 0; i < spec.Columns.Count; i++)
            {
                var c = spec.Columns[i];
                var plainUnit = string.IsNullOrWhiteSpace(c.Unit) || c.Type == "percent" || c.Name.Contains(c.Unit!, StringComparison.OrdinalIgnoreCase)
                    || c.Unit!.Trim().ToLowerInvariant() is "text" or "date" or "count" or "number" or "integer" or "percent" or "string" or "month" or "year";
                var unit = plainUnit ? "" : $" ({c.Unit})";
                sh.Set(header, 2 + i, c.Name + unit, "head");
                cols[c.Name] = 2 + i;
            }
            // values
            for (var i = 0; i < spec.Columns.Count; i++)
            {
                var c = spec.Columns[i];
                var col = 2 + i;
                if (!string.IsNullOrWhiteSpace(c.Formula)) continue;
                var nums = new List<double>();
                for (var r = 0; r < spec.Rows.Count; r++)
                {
                    var raw = i < spec.Rows[r].Count ? spec.Rows[r][i] : default;
                    object? v = null;
                    if (raw.ValueKind == JsonValueKind.Number) v = raw.GetDouble();
                    else if (raw.ValueKind == JsonValueKind.String) v = raw.GetString();
                    else if (raw.ValueKind is JsonValueKind.True or JsonValueKind.False) v = raw.GetBoolean() ? "Yes" : "No";
                    if (v == null || v is string s0 && string.IsNullOrWhiteSpace(s0)) continue;
                    if (c.Type is "integer" or "number" or "currency" or "percent")
                    {
                        var n = v as double? ?? ParseNumber(v as string);
                        if (n == null) { sh.Set(first + r, col, Cite.Replace(v.ToString()!, ""), "text"); continue; }
                        var value = c.Type == "percent" ? n.Value / 100 : n.Value;
                        nums.Add(c.Type == "percent" ? n.Value : n.Value);
                        sh.Set(first + r, col, value, "num");
                    }
                    // the calendar date as written ("2025-01-01T00:00:00Z" is January 1, whatever the server's time zone)
                    else if (c.Type == "date" && Regex.Match(v.ToString()!, @"^(\d{4})-(\d{2})-(\d{2})") is { Success: true } dm)
                        sh.Set(first + r, col, new DateTime(int.Parse(dm.Groups[1].Value), int.Parse(dm.Groups[2].Value), int.Parse(dm.Groups[3].Value)).ToOADate(), "date");
                    else sh.Set(first + r, col, WorkStyle.Clean(Cite.Replace(v.ToString()!, "")), "text");
                }
                var st = NumStyle(c.Type, nums);
                // dates that are all the first of a month are months ("Jan 2025")
                var dates = sh.Cells.Values.Select(r => r.TryGetValue(col, out var x) && x.Style == "date" && x.V is double dv ? DateTime.FromOADate(dv) : (DateTime?)null).Where(x => x != null).ToList();
                if (c.Type == "date") st = dates.Count > 0 && dates.All(x => x!.Value.Day == 1) ? "month" : "date";
                foreach (var monthRow in sh.Cells.Values) if (monthRow.TryGetValue(col, out var x) && x.Style == "date") x.Style = st;
                styles[col] = st;
                foreach (var cellsOfRow in sh.Cells.Values) if (cellsOfRow.TryGetValue(col, out var x) && x.Style == "num") x.Style = st;
            }
            // formula columns (computed after the values they use)
            for (var i = 0; i < spec.Columns.Count; i++)
            {
                var c = spec.Columns[i];
                if (string.IsNullOrWhiteSpace(c.Formula)) continue;
                var col = 2 + i;
                var st = c.Type switch { "percent" => "pct", "currency" => "cur1", "integer" => "int", _ => "num1" };
                styles[col] = st;
                for (var r = 0; r < spec.Rows.Count; r++)
                {
                    var f = RowFormula(c.Formula, first + r, first, first + spec.Rows.Count - 1);
                    if (f == null) break;
                    sh.Set(first + r, col, Evaluate(f, sh), st, f);
                }
            }
            var last = first + spec.Rows.Count - 1;
            // a Total row: SUM for amounts; a ratio column repeats its formula on the totals
            if (spec.Total && spec.Rows.Count > 1)
            {
                var tr = last + 1;
                sh.Set(tr, 2, "Total", "totalLabel");
                for (var i = 1; i < spec.Columns.Count; i++)
                {
                    var c = spec.Columns[i];
                    var col = 2 + i;
                    var st = styles.GetValueOrDefault(col, "text");
                    if (!string.IsNullOrWhiteSpace(c.Formula) && st == "pct" && RowFormula(c.Formula, tr, first, last) is { } rf)
                        sh.Set(tr, col, null, "total-" + st, rf);
                    else if (st is "int" or "num1" or "num2" or "cur0" or "cur1" or "cur2")
                    {
                        var f = $"SUM({ColName(col)}{first}:{ColName(col)}{last})";
                        var total = Enumerable.Range(first, spec.Rows.Count).Select(r => sh.Get(r, col)?.V as double?).Where(v => v != null).Sum(v => v!.Value);
                        sh.Set(tr, col, total, "total-" + st, f);
                    }
                    else sh.Set(tr, col, null, "totalBlank");
                }
                foreach (var x in sh.Cells[tr].Values) if (x.F != null && x.V == null) x.V = Evaluate(x.F, sh);
            }
            sh.Freeze = header;
            // widths from the longest shown value
            for (var i = 0; i < spec.Columns.Count; i++)
            {
                var col = 2 + i;
                var longest = sh.Cells.Where(kv => kv.Key >= header).Select(kv => kv.Value.TryGetValue(col, out var x) ? Display(x.V, x.Style).Length : 0).DefaultIfEmpty(0).Max();
                sh.Widths[col] = Math.Clamp(longest * 1.15 + 3, 9, 48);
            }
            // a chart bound to the table's cells, to the right of it
            if (spec.Chart != null && cols.TryGetValue(spec.Chart.Category ?? "", out var catCol))
            {
                var valCols = spec.Chart.Values.Select(v => cols.TryGetValue(v, out var vc) ? vc : 0).Where(vc => vc > 0 && styles.ContainsKey(vc) && styles[vc] != "date").Take(3).ToList();
                var n = Math.Min(spec.Rows.Count, 24);
                if (valCols.Count > 0 && n >= 2)
                {
                    var end = first + n - 1;
                    var pct = valCols.All(vc => styles[vc] == "pct");
                    var cur = valCols.All(vc => styles[vc].StartsWith("cur"));
                    var chart = new WorkChart
                    {
                        Type = spec.Chart.Type?.ToLowerInvariant() is "bar" or "line" ? spec.Chart.Type.ToLowerInvariant() : "column",
                        Title = spec.Chart.Title,
                        Unit = pct ? "pct" : cur ? "$" : null,
                        Categories = Enumerable.Range(first, n).Select(r => Display(sh.Get(r, catCol)?.V, sh.Get(r, catCol)?.Style ?? "text")).ToList(),
                        Series = valCols.Select(vc => new WorkSeries
                        {
                            Name = Display(sh.Get(header, vc)?.V, "text"),
                            Values = Enumerable.Range(first, n).Select(r => sh.Get(r, vc)?.V as double?).ToList(),
                        }).ToList(),
                    };
                    var below = (spec.Total && spec.Rows.Count > 1 ? last + 1 : last) + 3;
                    var span = 0.0; var cols2 = 0;
                    for (var cc = 2; span < 78 && cols2 < 10; cc++, cols2++) span += sh.Widths.GetValueOrDefault(cc, 9);
                    var x = new XChart
                    {
                        Col = 2, Row = below + 1, Cols = Math.Max(4, cols2), Rows = 16, Chart = chart,
                        Fmt = pct ? "0%" : cur ? "\"$\"#,##0.0" : ExcelFormats.GetValueOrDefault(styles[valCols[0]], "#,##0.0"),
                        CatRef = $"{SheetRef(sh.Name)}!${ColName(catCol)}${first}:${ColName(catCol)}${end}",
                        NameRefs = valCols.Select(vc => $"{SheetRef(sh.Name)}!${ColName(vc)}${header}").ToList(),
                        ValRefs = valCols.Select(vc => $"{SheetRef(sh.Name)}!${ColName(vc)}${first}:${ColName(vc)}${end}").ToList(),
                    };
                    if (!string.IsNullOrWhiteSpace(chart.Title)) sh.Set(below, 2, chart.Title, "section");
                    sh.Charts.Add(x);
                }
            }
            data.Add((spec, sh, header, first, last, cols, styles));
        }

        // ---- Summary: title, what it shows, key figures as formulas over the tabs, findings
        var sum = new XSheet { Name = "Summary", Color = Navy };
        sum.Widths[1] = 2; sum.Widths[2] = 44; sum.Widths[3] = 22; sum.Widths[4] = 64;
        sum.Set(2, 2, d.Title, "title");
        if (!string.IsNullOrWhiteSpace(d.Subtitle)) sum.Set(3, 2, Cite.Replace(d.Subtitle, ""), "note");
        for (var c = 2; c <= 4; c++) sum.Set(4, c, null, "rule");
        var row = 6;
        foreach (var sentence in Regex.Split(Cite.Replace(d.Summary ?? "", "").Trim(), @"(?<=[.!?])\s+").Where(x => x.Length > 0))
            sum.Set(row++, 2, sentence, "body");
        var figures = (d.KeyFigures ?? new()).Select(k =>
        {
            // names are matched loosely: the writer refers to raw columns (total_revenue) and sheets by name or title, the sheet shows them prettified
            static string Key(string? x) => Regex.Replace((x ?? "").ToLowerInvariant(), "[^a-z0-9%]", "");
            var t = data.FirstOrDefault(x => Key(x.Spec.Name) == Key(k.Sheet) || Key(x.Spec.Title) == Key(k.Sheet));
            if (t.Sheet == null && data.Count(x => x.Cols.Keys.Any(c => Key(c) == Key(k.Column))) == 1)
                t = data.First(x => x.Cols.Keys.Any(c => Key(c) == Key(k.Column)));
            var colName = t.Sheet == null ? null : t.Cols.Keys.FirstOrDefault(c => Key(c) == Key(k.Column));
            if (t.Sheet == null || colName == null || !t.Cols.TryGetValue(colName, out var col) || !t.Styles.TryGetValue(col, out var st) || st == "date")
            {
                Console.Error.WriteLine($"Work workbook: key figure \"{k.Label}\" ({k.Sheet}.{k.Column}) matches no number column; sheets: {string.Join("; ", data.Select(x => $"{x.Spec.Name} [{string.Join(", ", x.Cols.Keys)}]"))}");
                return default;
            }
            var range = $"{SheetRef(t.Sheet.Name)}!${ColName(col)}${t.First}:${ColName(col)}${t.Last}";
            var vals = Enumerable.Range(t.First, t.Last - t.First + 1).Select(r => t.Sheet.Get(r, col)?.V as double?).Where(v => v != null).Select(v => v!.Value).ToList();
            var (f, v) = k.Agg?.ToLowerInvariant() switch
            {
                "average" or "avg" or "mean" => ($"AVERAGE({range})", vals.Count > 0 ? vals.Average() : (double?)null),
                "max" => ($"MAX({range})", vals.Count > 0 ? vals.Max() : null),
                "min" => ($"MIN({range})", vals.Count > 0 ? vals.Min() : null),
                "count" => ($"COUNT({range})", vals.Count),
                "last" => ($"LOOKUP(2,1/({range}<>\"\"),{range})", vals.Count > 0 ? vals[^1] : null),
                _ => ($"SUM({range})", (double?)vals.Sum()),
            };
            return (Label: k.Label, Note: k.Note, F: f, V: v, Style: k.Agg?.ToLowerInvariant() == "count" ? "int" : st == "pct" && k.Agg?.ToLowerInvariant() is "sum" or null ? "num2" : st);
        }).Where(x => x.F != null).Take(6).ToList();
        if (figures.Count > 0)
        {
            row++;
            sum.Set(row, 2, "Key figure", "head"); sum.Set(row, 3, "Value", "head"); sum.Set(row, 4, "What it covers", "head");
            row++;
            foreach (var k in figures)
            {
                sum.Set(row, 2, k.Label, "text");
                sum.Set(row, 3, k.V, "kf-" + k.Style, k.F);
                sum.Set(row, 4, k.Note ?? "", "noteCell");
                row++;
            }
        }
        if (d.Findings?.Count > 0)
        {
            row++;
            sum.Set(row++, 2, "Findings", "section");
            foreach (var f in d.Findings) sum.Set(row++, 2, SourcesOf(f, d), "body");
        }
        row++;
        sum.Set(row++, 2, $"Prepared with PulseIQ on {d.Date}" + (d.Researched.Count > 0 ? $". Researched: {string.Join(", ", d.Researched)}" : "") + (d.Sources.Count > 0 ? ". Sources are on the Sources tab." : "."), "note");

        var all = new List<XSheet> { sum };
        all.AddRange(data.Select(x => x.Sheet));

        // ---- Sources
        if (d.Sources.Count > 0)
        {
            var src = new XSheet { Name = "Sources", Color = "BFBFBF" };
            src.Widths[1] = 2; src.Widths[2] = 6; src.Widths[3] = 24; src.Widths[4] = 90;
            src.Set(2, 2, "Sources", "title");
            src.Set(4, 2, "#", "head"); src.Set(4, 3, "Source", "head"); src.Set(4, 4, "Title and link", "head");
            var r = 5;
            foreach (var s in d.Sources)
            {
                src.Set(r, 2, (double)s.N, "int");
                src.Set(r, 3, s.Site ?? "", "text");
                if (!string.IsNullOrWhiteSpace(s.Url) && Uri.TryCreate(s.Url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                    src.Set(r, 4, s.Title, "link", $"HYPERLINK(\"{u.AbsoluteUri.Replace("\"", "%22")}\",\"{s.Title.Replace("\"", "'")}\")");
                else src.Set(r, 4, s.Title, "text");
                r++;
            }
            src.Freeze = 4;
            all.Add(src);
        }
        return all;
    }

    /// <summary>the layout as the preview draws it</summary>
    public static List<WorkGridSheet> Grid(WorkDoc d) => Layout(d).Select(sh =>
    {
        var maxCol = Math.Max(sh.Widths.Keys.DefaultIfEmpty(1).Max(), sh.Cells.Values.SelectMany(r => r.Keys).DefaultIfEmpty(1).Max());
        maxCol = Math.Max(maxCol, sh.Charts.Select(c => c.Col + c.Cols).DefaultIfEmpty(0).Max());
        var g = new WorkGridSheet
        {
            Name = sh.Name, Color = sh.Color, Freeze = sh.Freeze,
            Rows = Math.Max(sh.Cells.Keys.DefaultIfEmpty(1).Max(), sh.Charts.Select(c => c.Row + c.Rows).DefaultIfEmpty(0).Max()) + 2,
            Widths = Enumerable.Range(1, maxCol + 1).Select(c => sh.Widths.GetValueOrDefault(c, 9)).ToList(),
            Charts = sh.Charts.Select(c => new WorkGridChart { Col = c.Col, Row = c.Row, Cols = c.Cols, Rows = c.Rows, Chart = c.Chart }).ToList(),
        };
        foreach (var (r, cells) in sh.Cells)
            foreach (var (c, x) in cells)
                g.Cells[$"{r},{c}"] = new[] { Display(x.V, x.Style), x.Style, x.F == null ? null : "=" + x.F };
        return g;
    }).ToList();

    // ------------------------------------------------------------------ .xlsx

    /// <summary>style key → (font, fill, border, number format, horizontal alignment)</summary>
    private static readonly string[] StyleKeys =
    {
        "default", "text", "title", "note", "rule", "body", "section", "head", "totalLabel", "totalBlank", "link", "noteCell",
        "int", "num1", "num2", "pct", "cur0", "cur1", "cur2", "date", "month",
        "total-int", "total-num1", "total-num2", "total-pct", "total-cur0", "total-cur1", "total-cur2",
        "kf-int", "kf-num1", "kf-num2", "kf-pct", "kf-cur0", "kf-cur1", "kf-cur2",
    };

    private static S.Stylesheet Styles()
    {
        S.Font Font(int size, string color, bool bold = false, bool italic = false, bool underline = false)
        {
            var f = new S.Font();
            if (bold) f.Append(new S.Bold());
            if (italic) f.Append(new S.Italic());
            if (underline) f.Append(new S.Underline());
            f.Append(new S.FontSize { Val = size }, new S.Color { Rgb = "FF" + color }, new S.FontName { Val = XFont }, new S.FontFamilyNumbering { Val = 2 });
            return f;
        }
        var fonts = new S.Fonts(
            Font(10, "1F1F1F"),                          // 0 body
            Font(14, "000000", bold: true),              // 1 title
            Font(10, "595959", italic: true),            // 2 note
            Font(10, "FFFFFF", bold: true),              // 3 header
            Font(10, "1F1F1F", bold: true),              // 4 bold
            Font(10, "3B4CCA", underline: true),         // 5 link
            Font(14, Navy, bold: true));                 // 6 key figure
        var fills = new S.Fills(
            new S.Fill(new S.PatternFill { PatternType = S.PatternValues.None }),
            new S.Fill(new S.PatternFill { PatternType = S.PatternValues.Gray125 }),
            new S.Fill(new S.PatternFill(new S.ForegroundColor { Rgb = "FF" + Navy }, new S.BackgroundColor { Indexed = 64 }) { PatternType = S.PatternValues.Solid }));
        S.Border Border(string? left = null, string? right = null, string? top = null, string? bottom = null)
        {
            S.Color C(string c) => new() { Rgb = "FF" + c };
            return new S.Border(
                left == null ? new S.LeftBorder() : new S.LeftBorder(C(left)) { Style = S.BorderStyleValues.Thin },
                right == null ? new S.RightBorder() : new S.RightBorder(C(right)) { Style = S.BorderStyleValues.Thin },
                top == null ? new S.TopBorder() : new S.TopBorder(C(top)) { Style = S.BorderStyleValues.Thin },
                bottom == null ? new S.BottomBorder() : new S.BottomBorder(C(bottom)) { Style = S.BorderStyleValues.Thin },
                new S.DiagonalBorder());
        }
        var borders = new S.Borders(
            Border(),                                   // 0 none
            Border(bottom: "D9D9D9"),                   // 1 row rule
            Border(left: "FFFFFF", right: "FFFFFF"),    // 2 header separators
            Border(top: "1F1F1F", bottom: "1F1F1F"),    // 3 total
            Border(bottom: Navy));                      // 4 title rule
        var formats = new Dictionary<string, uint> { ["int"] = 3 };
        var numFmts = new S.NumberingFormats();
        uint next = 164;
        foreach (var (key, code) in ExcelFormats.Where(x => x.Key != "int"))
        {
            formats[key] = next;
            numFmts.Append(new S.NumberingFormat { NumberFormatId = next, FormatCode = code });
            next++;
        }
        numFmts.Count = (uint)numFmts.ChildElements.Count;
        S.CellFormat Xf(uint font, uint fill, uint border, uint fmt, S.HorizontalAlignmentValues align) => new S.CellFormat(
            new S.Alignment { Horizontal = align, Vertical = S.VerticalAlignmentValues.Center })
        { FontId = font, FillId = fill, BorderId = border, NumberFormatId = fmt, ApplyFont = true, ApplyFill = fill > 0, ApplyBorder = border > 0, ApplyNumberFormat = fmt > 0, ApplyAlignment = true };
        var L = S.HorizontalAlignmentValues.Left; var R = S.HorizontalAlignmentValues.Right; var Cn = S.HorizontalAlignmentValues.Center;
        var xfs = new S.CellFormats();
        foreach (var key in StyleKeys)
        {
            var fmt = key.Contains('-') ? key[(key.IndexOf('-') + 1)..] : key;
            var n = formats.GetValueOrDefault(fmt, 0u);
            xfs.Append(key switch
            {
                "default" => Xf(0, 0, 0, 0, L),
                "text" => Xf(0, 0, 1, 0, L),
                "title" => Xf(1, 0, 0, 0, L),
                "note" => Xf(2, 0, 0, 0, L),
                "noteCell" => Xf(2, 0, 1, 0, L),
                "rule" => Xf(0, 0, 4, 0, L),
                "body" => Xf(0, 0, 0, 0, L),
                "section" => Xf(4, 0, 0, 0, L),
                "head" => Xf(3, 2, 2, 0, Cn),
                "totalLabel" => Xf(4, 0, 3, 0, L),
                "totalBlank" => Xf(4, 0, 3, 0, R),
                "link" => Xf(5, 0, 1, 0, L),
                _ when key.StartsWith("total-") => Xf(4, 0, 3, n, R),
                _ when key.StartsWith("kf-") => Xf(6, 0, 1, n, R),
                _ => Xf(0, 0, 1, n, R),
            });
        }
        xfs.Count = (uint)xfs.ChildElements.Count;
        return new S.Stylesheet(numFmts, fonts, fills, borders,
            new S.CellStyleFormats(new S.CellFormat { FontId = 0, FillId = 0, BorderId = 0, NumberFormatId = 0 }),
            xfs,
            new S.CellStyles(new S.CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }));
    }

    public static byte[] Xlsx(WorkDoc d)
    {
        var sheets = Layout(d);
        var index = StyleKeys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => (uint)x.i);
        using var ms = new MemoryStream();
        using (var x = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = x.AddWorkbookPart();
            wb.Workbook = new S.Workbook();
            wb.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();
            var list = new S.Sheets();
            uint id = 1;
            foreach (var sh in sheets)
            {
                var part = wb.AddNewPart<WorksheetPart>();
                var ws = new S.Worksheet();
                if (sh.Color != null) ws.Append(new S.SheetProperties(new S.TabColor { Rgb = "FF" + sh.Color }));
                var view = new S.SheetView { ShowGridLines = false, WorkbookViewId = 0, TabSelected = id == 1 };
                if (sh.Freeze is int fr)
                {
                    view.Append(new S.Pane { VerticalSplit = fr, TopLeftCell = $"A{fr + 1}", ActivePane = S.PaneValues.BottomLeft, State = S.PaneStateValues.Frozen });
                    view.Append(new S.Selection { Pane = S.PaneValues.BottomLeft, ActiveCell = $"B{fr + 1}", SequenceOfReferences = new ListValue<StringValue> { InnerText = $"B{fr + 1}" } });
                }
                ws.Append(new S.SheetViews(view));
                ws.Append(new S.SheetFormatProperties { DefaultRowHeight = 18, CustomHeight = true });
                var cols = new S.Columns();
                foreach (var (c, w) in sh.Widths.OrderBy(k => k.Key))
                    cols.Append(new S.Column { Min = (uint)c, Max = (uint)c, Width = Math.Round(w, 1), CustomWidth = true });
                if (cols.HasChildren) ws.Append(cols);
                var data = new S.SheetData();
                foreach (var (r, cells) in sh.Cells)
                {
                    var row = new S.Row { RowIndex = (uint)r };
                    if (cells.Values.Any(c => c.Style == "title")) { row.Height = 24; row.CustomHeight = true; }
                    foreach (var (c, cell) in cells)
                    {
                        var xc = new S.Cell { CellReference = $"{ColName(c)}{r}", StyleIndex = index.GetValueOrDefault(cell.Style, 1u) };
                        if (cell.F != null)
                        {
                            xc.CellFormula = new S.CellFormula(cell.F);
                            if (cell.V is double dv) xc.CellValue = new S.CellValue(dv.ToString("R", CultureInfo.InvariantCulture));
                            else if (cell.V is string sv) { xc.DataType = S.CellValues.String; xc.CellValue = new S.CellValue(sv); }
                        }
                        else if (cell.V is double v) xc.CellValue = new S.CellValue(v.ToString("R", CultureInfo.InvariantCulture));
                        else if (cell.V is string s && s.Length > 0) { xc.DataType = S.CellValues.InlineString; xc.InlineString = new S.InlineString(new S.Text(s) { Space = SpaceProcessingModeValues.Preserve }); }
                        row.Append(xc);
                    }
                    data.Append(row);
                }
                ws.Append(data);
                part.Worksheet = ws;
                if (sh.Charts.Count > 0) XlsxCharts(part, sh);
                list.Append(new S.Sheet { Id = wb.GetIdOfPart(part), SheetId = id++, Name = sh.Name });
            }
            wb.Workbook.Append(new S.BookViews(new S.WorkbookView { ActiveTab = 0 }), list, new S.CalculationProperties { CalculationId = 191029, FullCalculationOnLoad = true });
            wb.Workbook.Save();
            x.PackageProperties.Title = d.Title;
            x.PackageProperties.Creator = "PulseIQ";
        }
        return ms.ToArray();
    }

    private static void XlsxCharts(WorksheetPart part, XSheet sh)
    {
        var dp = part.AddNewPart<DrawingsPart>();
        var anchors = new StringBuilder();
        var n = 2;
        foreach (var c in sh.Charts)
        {
            var cp = dp.AddNewPart<ChartPart>();
            cp.ChartSpace = new DocumentFormat.OpenXml.Drawing.Charts.ChartSpace(ChartSpaceXml(c.Chart, c.Fmt, c.CatRef, c.NameRefs, c.ValRefs, XFont, null));
            var rid = dp.GetIdOfPart(cp);
            anchors.Append($"<xdr:twoCellAnchor editAs=\"oneCell\"><xdr:from><xdr:col>{c.Col - 1}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{c.Row - 1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>");
            anchors.Append($"<xdr:to><xdr:col>{c.Col - 1 + c.Cols}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{c.Row - 1 + c.Rows}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>");
            anchors.Append($"<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"{n}\" name=\"Chart {n - 1}\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm>");
            anchors.Append($"<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" r:id=\"{rid}\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>");
            n++;
        }
        dp.WorksheetDrawing = new DocumentFormat.OpenXml.Drawing.Spreadsheet.WorksheetDrawing(
            "<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" + anchors + "</xdr:wsDr>");
        part.Worksheet.Append(new S.Drawing { Id = part.GetIdOfPart(dp) });
    }

    /// <summary>a native chart's XML, its series read from the given cell ranges (with cached values)</summary>
    private static string ChartSpaceXml(WorkChart c, string fmt, string catRef, List<string> nameRefs, List<string> valRefs, string font, string? externalId)
    {
        var n = c.Categories.Count;
        var colours = new[] { Primary, Second, "9AA0B5" };
        string Txt(int size, string color, bool bold = false) =>
            $"<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"{size * 100}\" b=\"{(bold ? 1 : 0)}\"><a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill><a:latin typeface=\"{font}\"/></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>";
        var line = c.Type == "line";
        var sers = new StringBuilder();
        for (var k = 0; k < c.Series.Count; k++)
        {
            var se = c.Series[k];
            sers.Append($"<c:ser><c:idx val=\"{k}\"/><c:order val=\"{k}\"/>");
            sers.Append($"<c:tx><c:strRef><c:f>{X(nameRefs[k])}</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{X(se.Name)}</c:v></c:pt></c:strCache></c:strRef></c:tx>");
            sers.Append(line
                ? $"<c:spPr><a:ln w=\"28575\" cap=\"rnd\"><a:solidFill><a:srgbClr val=\"{colours[k]}\"/></a:solidFill><a:round/></a:ln></c:spPr><c:marker><c:symbol val=\"circle\"/><c:size val=\"5\"/><c:spPr><a:solidFill><a:srgbClr val=\"{colours[k]}\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr></c:marker>"
                : $"<c:spPr><a:solidFill><a:srgbClr val=\"{colours[k]}\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr><c:invertIfNegative val=\"0\"/>");
            var labels = c.Series.Count == 1 && n <= 12 || c.Series.Count > 1 && n <= 5;
            sers.Append(labels
                ? $"<c:dLbls><c:numFmt formatCode=\"{X(fmt)}\" sourceLinked=\"0\"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>{Txt(9, "1F1F1F")}<c:dLblPos val=\"{(line ? "t" : "outEnd")}\"/><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"0\"/><c:showSerName val=\"0\"/><c:showPercent val=\"0\"/><c:showBubbleSize val=\"0\"/></c:dLbls>"
                : "<c:dLbls><c:delete val=\"1\"/></c:dLbls>");
            sers.Append($"<c:cat><c:strRef><c:f>{X(catRef)}</c:f><c:strCache><c:ptCount val=\"{n}\"/>");
            for (var i = 0; i < n; i++) sers.Append($"<c:pt idx=\"{i}\"><c:v>{X(c.Categories[i])}</c:v></c:pt>");
            sers.Append($"</c:strCache></c:strRef></c:cat><c:val><c:numRef><c:f>{X(valRefs[k])}</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"{n}\"/>");
            for (var i = 0; i < n; i++)
                if (i < se.Values.Count && se.Values[i] is double v) sers.Append($"<c:pt idx=\"{i}\"><c:v>{v.ToString("R", CultureInfo.InvariantCulture)}</c:v></c:pt>");
            sers.Append("</c:numCache></c:numRef></c:val>");
            if (line) sers.Append("<c:smooth val=\"0\"/>");
            sers.Append("</c:ser>");
        }
        var group = line
            ? $"<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>{sers}<c:marker val=\"1\"/><c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:lineChart>"
            : $"<c:barChart><c:barDir val=\"{(c.Type == "bar" ? "bar" : "col")}\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>{sers}<c:gapWidth val=\"{(n <= 3 ? 220 : 60)}\"/><c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:barChart>";
        var horizontal = c.Type == "bar";
        var catAx = $"<c:catAx><c:axId val=\"5001\"/><c:scaling><c:orientation val=\"{(horizontal ? "maxMin" : "minMax")}\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"{(horizontal ? "l" : "b")}\"/><c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"low\"/><c:spPr><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"{Muted}\"/></a:solidFill></a:ln></c:spPr>{Txt(9, "1F1F1F")}<c:crossAx val=\"5002\"/><c:crosses val=\"autoZero\"/><c:auto val=\"1\"/><c:lblAlgn val=\"ctr\"/><c:lblOffset val=\"100\"/><c:noMultiLvlLbl val=\"0\"/></c:catAx>";
        var valAx = $"<c:valAx><c:axId val=\"5002\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"1\"/><c:axPos val=\"{(horizontal ? "b" : "l")}\"/><c:numFmt formatCode=\"{X(fmt)}\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"5001\"/><c:crosses val=\"autoZero\"/><c:crossBetween val=\"between\"/></c:valAx>";
        var legend = c.Series.Count > 1 ? $"<c:legend><c:legendPos val=\"t\"/><c:overlay val=\"0\"/>{Txt(9, "1F1F1F")}</c:legend>" : "";
        return "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
               "<c:roundedCorners val=\"0\"/><c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea><c:layout/>" + group + catAx + valAx +
               "<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr></c:plotArea>" + legend + "<c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart>" +
               "<c:spPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr>" + Txt(9, "1F1F1F") +
               (externalId != null ? $"<c:externalData r:id=\"{externalId}\"><c:autoUpdate val=\"0\"/></c:externalData>" : "") + "</c:chartSpace>";
    }
}
