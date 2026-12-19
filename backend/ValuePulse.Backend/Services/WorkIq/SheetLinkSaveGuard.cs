using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// The server side of "the linked range is read-only": whatever a browser sends, a saved spreadsheet's linked ranges hold the
/// values the link stored. On every save of an .xlsx that has links, each link's range (its header row and stored rows, and
/// any further rows its table still spans) is compared with the stored values; a cell that differs (typed over, cleared, given
/// a formula) is written back from the stored values. Cells outside the ranges are never touched. The sheet's protection in
/// the browser refuses edits before they land; this is the guarantee when the browser is bypassed.
/// </summary>
public static class SheetLinkSaveGuard
{
    /// <summary>The Excel table that holds a link's range (the editor names it so when it links).</summary>
    public static string TableName(string linkKey) => $"vpl_{linkKey}";

    /// <summary>
    /// Returns the workbook with every linked range restored from its stored values, or the same bytes when nothing differed.
    /// <paramref name="restored"/> counts the cells written back.
    /// </summary>
    public static byte[] Restore(byte[] xlsx, IReadOnlyCollection<(SheetLinkDoc Link, SheetLinkDataDoc? Data)> links, out int restored)
    {
        restored = 0;
        if (links.Count == 0 || xlsx.Length == 0) return xlsx;
        using var ms = new MemoryStream();
        ms.Write(xlsx);
        ms.Position = 0;
        try
        {
            using (var doc = SpreadsheetDocument.Open(ms, true))
            {
                var wb = doc.WorkbookPart;
                if (wb?.Workbook?.Sheets == null) return xlsx;
                var sst = wb.SharedStringTablePart?.SharedStringTable;
                var strings = sst?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? new List<string>();
                foreach (var (link, data) in links)
                {
                    if (data == null || data.Columns.Count == 0) continue;
                    var sheet = wb.Workbook.Sheets.Elements<Sheet>().FirstOrDefault(s => s.Name?.Value == link.Sheet);
                    if (sheet?.Id?.Value == null || wb.GetPartById(sheet.Id.Value) is not WorksheetPart { Worksheet: { } ws } part) continue;
                    var n = RestoreSheet(part, ws, link, data, strings);
                    if (n > 0) { ws.Save(); restored += n; }
                }
            }
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or System.Xml.XmlException or FileFormatException or IOException)
        {
            // not a workbook we can read: the editors only ever send real ones, so nothing a link holds can be in it
            return xlsx;
        }
        return restored > 0 ? ms.ToArray() : xlsx;
    }

    private static int RestoreSheet(WorksheetPart part, Worksheet ws, SheetLinkDoc link, SheetLinkDataDoc data, List<string> strings)
    {
        var sheetData = ws.GetFirstChild<SheetData>();
        if (sheetData == null) return 0; // not a sheet the editor wrote
        int nCols = data.Columns.Count, lastRow = data.Rows.Count + 1, lastCol = nCols;
        // the range's table may still span more (a refresh not yet applied in the browser): those cells are checked too
        var table = part.TableDefinitionParts.Select(t => t.Table).FirstOrDefault(t => t?.Name?.Value == TableName(link.Key) || t?.DisplayName?.Value == TableName(link.Key));
        if (table?.Reference?.Value is { } tref && Parse(tref) is { } r)
        {
            lastRow = Math.Max(lastRow, r.R2);
            lastCol = Math.Max(lastCol, r.C2);
        }
        var rows = new Dictionary<int, Row>();
        foreach (var x in sheetData.Elements<Row>()) if (x.RowIndex != null) rows.TryAdd((int)x.RowIndex.Value, x);
        var changed = 0;
        // The stored range (header + stored rows, stored columns) is checked cell by cell. Past it, the table reference comes
        // from the uploaded file and may claim any size, so only rows and cells that really exist there are visited: the work
        // is bounded by the stored data plus the file's own content, never by the size the file claims.
        int dataRow = data.Rows.Count + 1;
        var visit = Enumerable.Range(1, dataRow).Concat(rows.Keys.Where(k => k > dataRow && k <= lastRow).OrderBy(k => k)).ToList();
        foreach (var ri in visit)
        {
            rows.TryGetValue(ri, out var row);
            var cols = ri <= dataRow ? Enumerable.Range(1, nCols) : Enumerable.Empty<int>();
            if (row != null)
                cols = cols.Concat(row.Elements<Cell>().Select(c => ColOf(c.CellReference?.Value)).Where(c => c > 0 && c <= lastCol && (ri > dataRow || c > nCols)));
            var byRef = new Dictionary<string, Cell>();
            if (row != null) foreach (var c in row.Elements<Cell>()) if (c.CellReference?.Value is { } cr) byRef.TryAdd(cr, c);
            foreach (var ci in cols.Distinct().ToList())
            {
                object? want = ci > nCols ? null : ri == 1 ? data.Columns[ci - 1] : ri - 2 < data.Rows.Count ? At(data.Rows[ri - 2], ci - 1) : null;
                byRef.TryGetValue(Ref(ci, ri), out var cell);
                if (Same(cell, want, strings, header: ri == 1)) continue;
                if (cell == null && want == null) continue;
                row ??= rows[ri] = InsertRow(sheetData, ri);
                cell ??= InsertCell(row, ci, ri);
                Write(cell, want, header: ri == 1);
                changed++;
            }
        }
        if (!string.IsNullOrEmpty(link.LockKey)) changed += KeepLocked(ws, link.LockKey, (1, 1, lastCol, lastRow));
        return changed;
    }

    /// <summary>Column number of a cell reference such as "C12" (0 if it can't be read).</summary>
    private static int ColOf(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return 0;
        var c = 0;
        foreach (var ch in cellRef) { if (ch is >= 'A' and <= 'Z') c = c * 26 + (ch - 'A' + 1); else break; if (c > 16384) return 0; }
        return c;
    }

    /// <summary>
    /// The sheet stays protected with the file's lock key: a save without the protection, or with another password, gets the
    /// key's protection back (every edit option off, as the browser sets it), and an "allow edit range" over the linked range
    /// is dropped. Returns how many things it had to put back.
    /// </summary>
    private static int KeepLocked(Worksheet ws, string key, (int C1, int R1, int C2, int R2) range)
    {
        var changed = 0;
        var p = ws.GetFirstChild<SheetProtection>();
        if (p?.Sheet?.Value != true || !Matches(p, key))
        {
            var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
            var fresh = new SheetProtection
            {
                Sheet = true, Objects = true, Scenarios = true,
                AlgorithmName = "SHA-512", SpinCount = SpinCount,
                SaltValue = Convert.ToBase64String(salt), HashValue = Convert.ToBase64String(Hash(key, salt, SpinCount)),
                // the browser's PROTECT_OPTIONS: formatting, inserting, deleting, sorting and filtering refused; pivots allowed
                FormatCells = true, FormatColumns = true, FormatRows = true, InsertColumns = true, InsertRows = true,
                InsertHyperlinks = true, DeleteColumns = true, DeleteRows = true, Sort = true, AutoFilter = true, PivotTables = false,
            };
            if (p != null) p.InsertAfterSelf(fresh);
            else if (ws.GetFirstChild<SheetCalculationProperties>() is { } calc) calc.InsertAfterSelf(fresh);
            else if (ws.GetFirstChild<SheetData>() is { } data) data.InsertAfterSelf(fresh);
            else ws.AppendChild(fresh);
            p?.Remove();
            changed++;
        }
        if (ws.GetFirstChild<ProtectedRanges>() is { } ranges)
        {
            foreach (var pr in ranges.Elements<ProtectedRange>().ToList())
            {
                var hits = (pr.SequenceOfReferences?.Items ?? Enumerable.Empty<StringValue>())
                    .Select(r => Parse(r.Value ?? ""))
                    .Any(r => r is { } x && x.C1 <= range.C2 && x.C2 >= range.C1 && x.R1 <= range.R2 && x.R2 >= range.R1);
                if (hits) { pr.Remove(); changed++; }
            }
            if (!ranges.HasChildren) ranges.Remove();
        }
        return changed;
    }

    private const int SpinCount = 100_000;

    /// <summary>The sheet protection hash (ISO/IEC 29500 agile: SHA-512 over salt + UTF-16LE password, then spun with the round number).</summary>
    public static byte[] Hash(string password, byte[] salt, int spin)
    {
        using var sha = System.Security.Cryptography.SHA512.Create();
        var h = sha.ComputeHash(salt.Concat(System.Text.Encoding.Unicode.GetBytes(password)).ToArray());
        var buf = new byte[h.Length + 4];
        for (var i = 0; i < spin; i++)
        {
            Buffer.BlockCopy(h, 0, buf, 0, h.Length);
            BitConverter.TryWriteBytes(buf.AsSpan(h.Length), i); // little-endian on every platform .NET runs on
            h = sha.ComputeHash(buf);
        }
        return h;
    }

    /// <summary>Is the sheet protected with this key (and not with no password, or another one)?</summary>
    private static bool Matches(SheetProtection p, string key)
    {
        if (p.AlgorithmName?.Value != "SHA-512" || p.SaltValue?.Value is not { } s || p.HashValue?.Value is not { } h) return false;
        var spin = (int)(p.SpinCount?.Value ?? 0);
        if (spin is < 1 or > 10_000_000) return false;
        try { return Convert.ToBase64String(Hash(key, Convert.FromBase64String(s), spin)) == h; }
        catch (FormatException) { return false; }
    }

    private static object? At(List<object?> row, int i) => i < row.Count ? Plain(row[i]) : null;

    /// <summary>A stored value as a plain .NET value (the store hands back JSON elements).</summary>
    private static object? Plain(object? v) => v switch
    {
        JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.False } => false,
        JsonElement { ValueKind: JsonValueKind.Number } e => e.GetDouble(),
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
        JsonElement e => e.GetRawText(),
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => v,
    };

    private static readonly string[] DateFormats = { "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-M-d" };

    private static bool AsDate(string s, out double serial)
    {
        serial = 0;
        if (!DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        serial = d.ToOADate();
        return true;
    }

    private static bool AsNumber(string s, out double x) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && !double.IsNaN(x) && !double.IsInfinity(x);

    private static bool Close(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

    /// <summary>Does the cell show the stored value (as the editor writes it: dates and numbers parsed, the header as text)?</summary>
    private static bool Same(Cell? cell, object? want, List<string> strings, bool header)
    {
        if (cell?.CellFormula != null) return false; // a formula in the range is never the stored value
        var (kind, text) = Read(cell, strings);
        if (want == null) return kind == "empty" || (kind == "text" && text.Length == 0);
        if (kind == "empty") return want is string { Length: 0 };
        switch (want)
        {
            case bool b:
                return kind == "bool" && (text == "1") == b;
            case double d:
                return kind == "number" && AsNumber(text, out var x) && Close(x, d);
            case string s:
                if (kind == "text") return text == s;
                if (header) return false;
                if (kind == "number" && AsNumber(text, out var v))
                    return (AsNumber(s, out var sn) && Close(v, sn)) || (AsDate(s, out var serial) && Close(v, serial));
                if (kind == "bool") return bool.TryParse(s, out var sb) && sb == (text == "1");
                return false;
            default:
                return kind == "text" && text == Convert.ToString(want, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>empty | text | number | bool | error, and the cell's text.</summary>
    private static (string Kind, string Text) Read(Cell? cell, List<string> strings)
    {
        if (cell == null) return ("empty", "");
        var t = cell.DataType?.Value;
        if (t == CellValues.InlineString) return ("text", cell.InlineString?.InnerText ?? "");
        var raw = cell.CellValue?.Text;
        if (raw == null) return ("empty", "");
        if (t == CellValues.SharedString)
            return ("text", int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < strings.Count ? strings[i] : "");
        if (t == CellValues.String) return ("text", raw);
        if (t == CellValues.Boolean) return ("bool", raw);
        if (t == CellValues.Error) return ("error", raw);
        return ("number", raw);
    }

    /// <summary>Writes the stored value into the cell, keeping its style (a date keeps its date format).</summary>
    private static void Write(Cell cell, object? want, bool header)
    {
        cell.CellFormula = null;
        cell.InlineString = null;
        cell.CellValue = null;
        cell.DataType = null;
        switch (want)
        {
            case null:
                return;
            case bool b:
                cell.DataType = CellValues.Boolean;
                cell.CellValue = new CellValue(b ? "1" : "0");
                return;
            case double d:
                cell.CellValue = new CellValue(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            case string s when !header && AsDate(s, out var serial):
                cell.CellValue = new CellValue(serial.ToString("R", CultureInfo.InvariantCulture));
                return;
            case string s when !header && AsNumber(s, out var x) && Regex.IsMatch(s, @"^\s*-?\d"):
                cell.CellValue = new CellValue(x.ToString("R", CultureInfo.InvariantCulture));
                return;
            default:
                cell.DataType = CellValues.InlineString;
                cell.InlineString = new InlineString(new Text(Convert.ToString(want, CultureInfo.InvariantCulture) ?? "") { Space = SpaceProcessingModeValues.Preserve });
                return;
        }
    }

    private static Row InsertRow(SheetData sheetData, int ri)
    {
        var row = new Row { RowIndex = (uint)ri };
        var after = sheetData.Elements<Row>().LastOrDefault(r => r.RowIndex != null && r.RowIndex.Value < ri);
        if (after == null) sheetData.PrependChild(row);
        else after.InsertAfterSelf(row);
        return row;
    }

    private static Cell InsertCell(Row row, int ci, int ri)
    {
        var cell = new Cell { CellReference = Ref(ci, ri) };
        var before = row.Elements<Cell>().FirstOrDefault(c => c.CellReference?.Value is { } r && Parse(r + ":" + r) is { } p && p.C1 > ci);
        if (before != null) before.InsertBeforeSelf(cell);
        else row.AppendChild(cell);
        // the row's span hint would now be wrong: the readers work it out themselves
        row.Spans = null;
        return cell;
    }

    public static string Col(int c)
    {
        var s = "";
        for (; c > 0; c = (c - 1) / 26) s = (char)('A' + (c - 1) % 26) + s;
        return s;
    }

    private static string Ref(int c, int r) => $"{Col(c)}{r}";

    private static int ColIndex(string letters) => letters.Aggregate(0, (n, ch) => n * 26 + (ch - 'A' + 1));

    private static (int C1, int R1, int C2, int R2)? Parse(string range)
    {
        var m = Regex.Match(range.Replace("$", ""), @"^([A-Z]+)(\d+)(?::([A-Z]+)(\d+))?$");
        if (!m.Success) return null;
        int c1 = ColIndex(m.Groups[1].Value), r1 = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return m.Groups[3].Success ? (c1, r1, ColIndex(m.Groups[3].Value), int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture)) : (c1, r1, c1, r1);
    }
}
