using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>Column type inferred from a sheet's values.</summary>
public enum SheetType { Text, Integer, Number, Timestamp, Boolean }

public sealed record SheetTable(string Sheet, List<string> Columns, List<SheetType> Types, List<object?[]> Rows);

/// <summary>
/// Reads one sheet of a saved .xlsx as a table: the first row is the header (columns without a header are skipped),
/// every following row is data. Formula cells use the value the editor saved with them; shared strings, inline strings,
/// booleans and date-formatted numbers are resolved. Read with the SAX reader, row by row.
/// </summary>
public static class SheetReader
{
    private static readonly HashSet<uint> DateFormats = new() { 14, 15, 16, 17, 18, 19, 20, 21, 22, 45, 46, 47 };

    public static SheetTable Read(Stream xlsx, string? sheetName)
    {
        using var doc = SpreadsheetDocument.Open(xlsx, false);
        var wb = doc.WorkbookPart ?? throw new InvalidOperationException("The file is not a workbook.");
        var sheets = wb.Workbook.Sheets?.Elements<Sheet>().ToList() ?? new();
        var sheet = (string.IsNullOrWhiteSpace(sheetName) ? null : sheets.FirstOrDefault(s => string.Equals(s.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase)))
            ?? sheets.FirstOrDefault() ?? throw new InvalidOperationException("The workbook has no sheets.");
        var part = (WorksheetPart)wb.GetPartById(sheet.Id!);
        var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? new List<string>();
        var dateStyles = DateStyleIndexes(wb);

        var header = new SortedDictionary<int, string>();
        var raw = new List<Dictionary<int, object?>>();
        using (var reader = DocumentFormat.OpenXml.OpenXmlReader.Create(part))
        {
            while (reader.Read())
            {
                if (reader.ElementType != typeof(Row) || !reader.IsStartElement) continue;
                var row = (Row)reader.LoadCurrentElement()!;
                var values = new Dictionary<int, object?>();
                foreach (var c in row.Elements<Cell>())
                {
                    var col = ColumnIndex(c.CellReference?.Value);
                    if (col < 0) continue;
                    values[col] = ValueOf(c, shared, dateStyles);
                }
                if (header.Count == 0)
                {
                    foreach (var (col, v) in values) if (v != null && v.ToString()!.Trim().Length > 0) header[col] = v.ToString()!.Trim();
                    continue;
                }
                if (values.Values.Any(v => v != null)) raw.Add(values);
            }
        }
        if (header.Count == 0) throw new InvalidOperationException("The sheet has no header row.");

        var cols = header.Keys.ToList();
        var rows = raw.Select(r => cols.Select(c => r.TryGetValue(c, out var v) ? v : null).ToArray()).ToList();
        var types = cols.Select((_, i) => Infer(rows.Select(r => r[i]))).ToList();
        for (var i = 0; i < cols.Count; i++)
            foreach (var r in rows) r[i] = Coerce(r[i], types[i]);
        return new SheetTable(sheet.Name?.Value ?? "Sheet", header.Values.ToList(), types, rows);
    }

    private static HashSet<uint> DateStyleIndexes(WorkbookPart wb)
    {
        var set = new HashSet<uint>();
        var ss = wb.WorkbookStylesPart?.Stylesheet;
        if (ss?.CellFormats == null) return set;
        var custom = ss.NumberingFormats?.Elements<NumberingFormat>()
            .Where(n => n.NumberFormatId?.Value is uint && IsDateCode(n.FormatCode?.Value))
            .Select(n => n.NumberFormatId!.Value).ToHashSet() ?? new HashSet<uint>();
        uint i = 0;
        foreach (var cf in ss.CellFormats.Elements<CellFormat>())
        {
            var id = cf.NumberFormatId?.Value ?? 0;
            if (DateFormats.Contains(id) || custom.Contains(id)) set.Add(i);
            i++;
        }
        return set;
    }

    private static bool IsDateCode(string? code)
    {
        if (string.IsNullOrEmpty(code)) return false;
        var s = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]", "").ToLowerInvariant();
        return s.Contains('y') || s.Contains('d') || (s.Contains('h') && s.Contains('m'));
    }

    private static object? ValueOf(Cell c, List<string> shared, HashSet<uint> dateStyles)
    {
        var t = c.DataType?.Value;
        var v = c.CellValue?.Text;
        if (t == CellValues.InlineString) return c.InlineString?.InnerText;
        if (v == null) return null;
        if (t == CellValues.SharedString) return int.TryParse(v, out var k) && k < shared.Count ? shared[k] : null;
        if (t == CellValues.Boolean) return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (t == CellValues.Error) return null;
        if (t == CellValues.String) return v;
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return v;
        if (c.StyleIndex?.Value is uint s && dateStyles.Contains(s) && d is > -657435 and < 2958466) return DateTime.FromOADate(d);
        return d;
    }

    private static SheetType Infer(IEnumerable<object?> values)
    {
        bool any = false, allBool = true, allDate = true, allNum = true, allInt = true;
        foreach (var v in values)
        {
            if (v == null || v is string s0 && s0.Length == 0) continue;
            any = true;
            if (v is not bool) allBool = false;
            if (v is not DateTime) allDate = false;
            if (v is double d) { if (d != Math.Floor(d) || Math.Abs(d) > 9e15) allInt = false; }
            else { allNum = false; allInt = false; }
        }
        if (!any) return SheetType.Text;
        return allBool ? SheetType.Boolean : allDate ? SheetType.Timestamp : allInt ? SheetType.Integer : allNum ? SheetType.Number : SheetType.Text;
    }

    private static object? Coerce(object? v, SheetType t) => v switch
    {
        null => null,
        string s when s.Length == 0 => null,
        _ => t switch
        {
            SheetType.Integer => Convert.ToInt64(v, CultureInfo.InvariantCulture),
            SheetType.Number => Convert.ToDouble(v, CultureInfo.InvariantCulture),
            SheetType.Text => v is DateTime dt ? dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : v is double d ? d.ToString(CultureInfo.InvariantCulture) : v is bool b ? (b ? "true" : "false") : v.ToString(),
            _ => v,
        },
    };

    private static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return -1;
        var n = 0;
        foreach (var ch in reference) { if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1); else break; }
        return n - 1;
    }
}
