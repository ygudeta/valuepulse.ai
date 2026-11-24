using Apache.Arrow;
using Apache.Arrow.Ipc;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Column = DocumentFormat.OpenXml.Spreadsheet.Column;
using Table = DocumentFormat.OpenXml.Spreadsheet.Table;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Turns an Arrow IPC stream (the canvas grid's rows, from DuckDB-WASM) into an .xlsx workbook: one sheet holding an
/// Excel table (header, filter buttons, banded style). Written with the SAX writer so a million rows never sit in memory
/// as a DOM. Numbers stay numbers, dates and timestamps become real Excel dates, text is inline.
/// </summary>
public static class XlsxFromArrow
{
    /// <summary>Excel's sheet limit (1,048,576 rows including the header).</summary>
    public const int MaxRows = 1_048_575;

    public static async Task<long> WriteAsync(Stream arrow, Stream xlsx, string sheetName, CancellationToken ct)
    {
        using var reader = new ArrowStreamReader(arrow);
        var first = await reader.ReadNextRecordBatchAsync(ct);
        var schema = reader.Schema;
        var names = schema.FieldsList.Select(f => string.IsNullOrWhiteSpace(f.Name) ? "Column" : f.Name).ToList();
        var letters = Enumerable.Range(1, names.Count).Select(Letter).ToArray();

        using var doc = SpreadsheetDocument.Create(xlsx, SpreadsheetDocumentType.Workbook);
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new Workbook();
        var styles = wb.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = new Stylesheet(
            new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "yyyy-mm-dd hh:mm:ss" }) { Count = 1 },
            new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border()) { Count = 1 },
            new CellFormats(
                new CellFormat(),
                new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true },   // 1: date
                new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true })  // 2: date and time
            { Count = 3 });
        var ws = wb.AddNewPart<WorksheetPart>();
        var tablePart = ws.AddNewPart<TableDefinitionPart>();
        long rows = 0;

        using (var w = OpenXmlWriter.Create(ws))
        {
            w.WriteStartElement(new Worksheet());
            w.WriteStartElement(new SheetFormatProperties { DefaultRowHeight = 15 });
            w.WriteEndElement();
            w.WriteStartElement(new Columns());
            for (var c = 0; c < names.Count; c++)
                w.WriteElement(new Column { Min = (uint)c + 1, Max = (uint)c + 1, Width = Math.Clamp(names[c].Length + 4, 10, 40), CustomWidth = true });
            w.WriteEndElement();
            w.WriteStartElement(new SheetData());
            w.WriteStartElement(new Row { RowIndex = 1 });
            for (var c = 0; c < names.Count; c++)
                w.WriteElement(new Cell { CellReference = letters[c] + "1", DataType = CellValues.InlineString, InlineString = new InlineString(new Text(names[c])) });
            w.WriteEndElement();

            for (var batch = first; batch != null && rows < MaxRows; batch = await reader.ReadNextRecordBatchAsync(ct))
            {
                for (var i = 0; i < batch.Length && rows < MaxRows; i++)
                {
                    var r = (uint)(rows + 2);
                    w.WriteStartElement(new Row { RowIndex = r });
                    for (var c = 0; c < names.Count; c++)
                        if (CellOf(batch.Column(c), i, letters[c] + r) is { } cell) w.WriteElement(cell);
                    w.WriteEndElement();
                    rows++;
                }
            }
            w.WriteEndElement(); // SheetData
            w.WriteStartElement(new TableParts { Count = 1 });
            w.WriteElement(new TablePart { Id = ws.GetIdOfPart(tablePart) });
            w.WriteEndElement();
            w.WriteEndElement(); // Worksheet
        }

        var reference = $"A1:{letters[^1]}{Math.Max(rows + 1, 2)}";
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        tablePart.Table = new Table(
            new AutoFilter { Reference = reference },
            new TableColumns(names.Select((n, c) => new TableColumn { Id = (uint)c + 1, Name = Unique(n, unique) })) { Count = (uint)names.Count },
            new TableStyleInfo { Name = "TableStyleMedium2", ShowRowStripes = true, ShowColumnStripes = false, ShowFirstColumn = false, ShowLastColumn = false })
        { Id = 1, Name = "Data", DisplayName = "Data", Reference = reference, TotalsRowShown = false };
        wb.Workbook.AppendChild(new Sheets(new Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = SafeSheet(sheetName) }));
        wb.Workbook.Save();
        return rows;
    }

    private static Cell? CellOf(IArrowArray a, int i, string reference)
    {
        if (a.IsNull(i)) return null;
        Cell Num(double v) => new() { CellReference = reference, CellValue = new CellValue(v) };
        Cell Txt(string? v) => new() { CellReference = reference, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(Clip(v ?? "")) { Space = SpaceProcessingModeValues.Preserve }) };
        Cell When(DateTime d, uint style) => new() { CellReference = reference, StyleIndex = style, CellValue = new CellValue(d.ToOADate()) };
        return a switch
        {
            Int64Array x => Num(x.GetValue(i)!.Value),
            Int32Array x => Num(x.GetValue(i)!.Value),
            Int16Array x => Num(x.GetValue(i)!.Value),
            Int8Array x => Num(x.GetValue(i)!.Value),
            UInt64Array x => Num(x.GetValue(i)!.Value),
            UInt32Array x => Num(x.GetValue(i)!.Value),
            DoubleArray x => double.IsFinite(x.GetValue(i)!.Value) ? Num(x.GetValue(i)!.Value) : Txt(x.GetValue(i)!.Value.ToString()),
            FloatArray x => Num(x.GetValue(i)!.Value),
            Decimal128Array x => x.GetValue(i) is { } d ? Num((double)d) : Txt(x.GetString(i)),
            BooleanArray x => new Cell { CellReference = reference, DataType = CellValues.Boolean, CellValue = new CellValue(x.GetValue(i)!.Value) },
            Date32Array x => When(x.GetDateTime(i)!.Value, 1),
            Date64Array x => When(x.GetDateTime(i)!.Value, 1),
            TimestampArray x => When(x.GetTimestamp(i)!.Value.UtcDateTime, 2),
            StringArray x => Txt(x.GetString(i)),
            LargeStringArray x => Txt(x.GetString(i)),
            _ => Txt(a.ToString()),
        };
    }

    /// <summary>A cell holds at most 32,767 characters.</summary>
    private static string Clip(string s) => s.Length > 32_767 ? s[..32_767] : s;

    private static string SafeSheet(string name)
    {
        var s = new string((name ?? "Data").Select(ch => "[]:*?/\\".Contains(ch) ? ' ' : ch).ToArray()).Trim();
        return string.IsNullOrEmpty(s) ? "Data" : s.Length > 31 ? s[..31] : s;
    }

    private static string Unique(string name, HashSet<string> seen)
    {
        var n = name;
        for (var k = 2; !seen.Add(n); k++) n = $"{name}_{k}";
        return n;
    }

    private static string Letter(int n)
    {
        var s = "";
        for (; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }
}
