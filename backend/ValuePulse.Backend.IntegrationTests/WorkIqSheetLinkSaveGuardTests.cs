using System.Globalization;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>
/// Rule 6 / A9 on the server: a saved spreadsheet's linked ranges always hold the link's stored values. Whatever the browser
/// sends (typed-over cells, cleared cells, formulas, extra rows inside the table), the save writes the stored values back and
/// leaves every cell outside the ranges as it was.
/// </summary>
public sealed class WorkIqSheetLinkSaveGuardTests
{
    private static readonly SheetLinkDoc Link = new() { Key = "k1", Sheet = "Sales", FileId = Guid.Empty.ToString() };

    /// <summary>The stored rows, as the link store hands them back (JSON elements).</summary>
    private static SheetLinkDataDoc Stored() => JsonSerializer.Deserialize<SheetLinkDataDoc>(
        """{"_key":"k1","version":2,"columns":["day","region","revenue"],"rows":[["2026-12-01","North",100],["2026-12-02","South",250.5],["2026-12-03","East",null]]}""")!;

    /// <summary>A workbook as the editor saves it: header text, dates as serials, numbers, the table "vpl_k1" over the range.</summary>
    private static byte[] Workbook(Action<Dictionary<string, Cell>>? tamper = null, string tableRef = "A1:C4", string sheetName = "Sales",
        Action<Worksheet>? sheetExtras = null)
    {
        var cells = new Dictionary<string, Cell>
        {
            ["A1"] = Text("A1", "day"), ["B1"] = Text("B1", "region"), ["C1"] = Text("C1", "revenue"),
            ["A2"] = Num("A2", new DateTime(2026, 12, 1).ToOADate()), ["B2"] = Text("B2", "North"), ["C2"] = Num("C2", 100),
            ["A3"] = Num("A3", new DateTime(2026, 12, 2).ToOADate()), ["B3"] = Text("B3", "South"), ["C3"] = Num("C3", 250.5),
            ["A4"] = Num("A4", new DateTime(2026, 12, 3).ToOADate()), ["B4"] = Text("B4", "East"),
            // the analyst's own formula column beside the range, and a note further away
            ["D1"] = Text("D1", "double"), ["D2"] = Formula("D2", "C2*2"), ["F6"] = Text("F6", "my note"),
        };
        tamper?.Invoke(cells);
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            foreach (var g in cells.Values.GroupBy(c => Row(c.CellReference!.Value!)).OrderBy(g => g.Key))
            {
                var row = new Row { RowIndex = (uint)g.Key };
                foreach (var c in g.OrderBy(c => c.CellReference!.Value!.Length).ThenBy(c => c.CellReference!.Value)) row.Append(c);
                data.Append(row);
            }
            ws.Worksheet = new Worksheet(data);
            sheetExtras?.Invoke(ws.Worksheet);
            var tp = ws.AddNewPart<TableDefinitionPart>("rIdT1");
            tp.Table = new Table(
                new AutoFilter { Reference = tableRef },
                new TableColumns(new TableColumn { Id = 1, Name = "day" }, new TableColumn { Id = 2, Name = "region" }, new TableColumn { Id = 3, Name = "revenue" }) { Count = 3 })
            { Id = 1, Name = "vpl_k1", DisplayName = "vpl_k1", Reference = tableRef, HeaderRowCount = 1 };
            ws.Worksheet.Append(new TableParts(new TablePart { Id = "rIdT1" }) { Count = 1 });
            wb.Workbook.AppendChild(new Sheets(new Sheet { Name = sheetName, SheetId = 1, Id = wb.GetIdOfPart(ws) }));
            wb.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static int Row(string r) => int.Parse(new string(r.SkipWhile(char.IsLetter).ToArray()), CultureInfo.InvariantCulture);
    private static Cell Text(string r, string s) => new() { CellReference = r, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(s)) };
    private static Cell Num(string r, double d) => new() { CellReference = r, CellValue = new CellValue(d.ToString("R", CultureInfo.InvariantCulture)) };
    private static Cell Formula(string r, string f) => new() { CellReference = r, CellFormula = new CellFormula(f) };

    /// <summary>What a cell holds after the save: its text, number or formula ("=..."), or null when empty.</summary>
    private static string? Value(byte[] xlsx, string sheet, string cellRef)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var wb = doc.WorkbookPart!;
        var s = wb.Workbook.Sheets!.Elements<Sheet>().First(x => x.Name == sheet);
        var c = ((WorksheetPart)wb.GetPartById(s.Id!)).Worksheet.Descendants<Cell>().FirstOrDefault(x => x.CellReference == cellRef);
        if (c == null) return null;
        if (c.CellFormula != null) return "=" + c.CellFormula.Text;
        if (c.DataType?.Value == CellValues.InlineString) return c.InlineString?.InnerText;
        if (c.DataType?.Value == CellValues.SharedString)
            return wb.SharedStringTablePart!.SharedStringTable.Elements<SharedStringItem>().ElementAt(int.Parse(c.CellValue!.Text, CultureInfo.InvariantCulture)).InnerText;
        return c.CellValue?.Text;
    }

    [Fact]
    public void An_untouched_range_is_saved_as_sent()
    {
        var bytes = Workbook();
        var after = SheetLinkSaveGuard.Restore(bytes, new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var restored);
        Assert.Equal(0, restored);
        Assert.Same(bytes, after); // dates as serials, numbers as numbers, the header as text: all match the stored values
    }

    [Fact]
    public void A_table_reference_claiming_the_whole_sheet_costs_only_the_cells_that_exist()
    {
        // a crafted upload: the linked table claims every row and column the format allows
        var bytes = Workbook(c =>
        {
            c["B3"] = Text("B3", "typed over");
            c["B5"] = Text("B5", "stale row");        // past the stored rows, inside what the table claims
            c["C900000"] = Num("C900000", 7);         // far down, still "inside" the claimed table
        }, tableRef: "A1:XFD1048576");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var after = SheetLinkSaveGuard.Restore(bytes, new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var restored);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal("South", Value(after, "Sales", "B3"));
        Assert.Null(Value(after, "Sales", "B5"));
        Assert.Null(Value(after, "Sales", "C900000"));
        Assert.True(restored >= 3);
    }

    [Fact]
    public void Typed_over_cleared_and_formula_cells_in_the_range_are_written_back_from_the_stored_values()
    {
        var bytes = Workbook(c =>
        {
            c["B3"] = Text("B3", "999 typed over");
            c["C2"] = Num("C2", 1_000_000);
            c.Remove("B2");                       // cleared
            c["A4"] = Formula("A4", "1+1");       // a formula typed into the range
            c["C1"] = Text("C1", "renamed");      // the header
        });
        var after = SheetLinkSaveGuard.Restore(bytes, new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var restored);
        Assert.Equal(5, restored);
        Assert.Equal("South", Value(after, "Sales", "B3"));
        Assert.Equal("100", Value(after, "Sales", "C2"));
        Assert.Equal("North", Value(after, "Sales", "B2"));
        Assert.Equal(new DateTime(2026, 12, 3).ToOADate().ToString("R", CultureInfo.InvariantCulture), Value(after, "Sales", "A4"));
        Assert.Equal("revenue", Value(after, "Sales", "C1"));
    }

    [Fact]
    public void A_value_typed_into_a_stored_empty_cell_is_cleared()
    {
        var after = SheetLinkSaveGuard.Restore(Workbook(c => c["C4"] = Num("C4", 42)), new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var restored);
        Assert.Equal(1, restored);
        Assert.Null(Value(after, "Sales", "C4"));
    }

    [Fact]
    public void Cells_outside_the_range_keep_what_the_person_wrote()
    {
        var after = SheetLinkSaveGuard.Restore(Workbook(c =>
        {
            c["B3"] = Text("B3", "tampered");
            c["F6"] = Text("F6", "my edited note");
            c["E2"] = Num("E2", 7);
        }), new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out _);
        Assert.Equal("South", Value(after, "Sales", "B3"));
        Assert.Equal("my edited note", Value(after, "Sales", "F6"));
        Assert.Equal("7", Value(after, "Sales", "E2"));
        Assert.Equal("=C2*2", Value(after, "Sales", "D2")); // the formula column beside the range stays the analyst's
    }

    [Fact]
    public void Rows_the_table_still_spans_beyond_the_stored_rows_are_cleared()
    {
        // a refresh to fewer rows not yet applied in the browser, or rows added by hand inside the table
        var after = SheetLinkSaveGuard.Restore(Workbook(c => { c["A5"] = Text("A5", "extra"); c["C5"] = Num("C5", 9); }, tableRef: "A1:C5"),
            new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var restored);
        Assert.Equal(2, restored);
        Assert.Null(Value(after, "Sales", "A5"));
        Assert.Null(Value(after, "Sales", "C5"));
    }

    // ---- the sheet's protection: the file's lock key, nothing weaker ----

    private const string Key = "file-lock-key";
    private static readonly SheetLinkDoc Locked = new() { Key = "k1", Sheet = "Sales", FileId = Guid.Empty.ToString(), LockKey = Key };

    private static SheetProtection ProtectedWith(string password)
    {
        var salt = Convert.FromBase64String("ok5ga+nD1u/fDYjkvubFVQ==");
        return new SheetProtection
        {
            Sheet = true, Objects = true, Scenarios = true, AlgorithmName = "SHA-512", SpinCount = 100_000,
            SaltValue = Convert.ToBase64String(salt), HashValue = Convert.ToBase64String(SheetLinkSaveGuard.Hash(password, salt, 100_000)),
        };
    }

    private static SheetProtection? Protection(byte[] xlsx)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var wb = doc.WorkbookPart!;
        var s = wb.Workbook.Sheets!.Elements<Sheet>().First(x => x.Name == "Sales");
        return (SheetProtection?)((WorksheetPart)wb.GetPartById(s.Id!)).Worksheet.GetFirstChild<SheetProtection>()?.CloneNode(true);
    }

    [Fact]
    public void The_hash_is_the_one_the_spreadsheet_editor_writes()
    {
        // GridCraft 0.19.1 protecting a sheet with the password "s3cret" wrote this salt and hash
        var h = SheetLinkSaveGuard.Hash("s3cret", Convert.FromBase64String("ok5ga+nD1u/fDYjkvubFVQ=="), 100_000);
        Assert.Equal("9CMdWYdjz5W66FiUVQOZVgSJta92ZVxYIrk+wAjf0VagUPTEunYndIA3kRwyrcXBl69M2gL9okrkBU1bktgP7A==", Convert.ToBase64String(h));
    }

    [Fact]
    public void A_sheet_locked_with_the_key_is_saved_as_sent()
    {
        var bytes = Workbook(sheetExtras: ws => ws.InsertAfter(ProtectedWith(Key), ws.GetFirstChild<SheetData>()));
        Assert.Same(bytes, SheetLinkSaveGuard.Restore(bytes, new[] { (Locked, (SheetLinkDataDoc?)Stored()) }, out var n));
        Assert.Equal(0, n);
    }

    [Theory]
    [InlineData(null)]          // the protection taken off
    [InlineData("")]            // protected without a password: Unprotect would need nothing
    [InlineData("other")]       // another password the person chose
    public void A_save_without_the_keys_protection_gets_it_back(string? password)
    {
        var bytes = Workbook(sheetExtras: ws =>
        {
            if (password == null) return;
            ws.InsertAfter(password == "" ? new SheetProtection { Sheet = true } : ProtectedWith(password), ws.GetFirstChild<SheetData>());
        });
        var after = SheetLinkSaveGuard.Restore(bytes, new[] { (Locked, (SheetLinkDataDoc?)Stored()) }, out var n);
        Assert.Equal(1, n);
        var p = Protection(after)!;
        Assert.True(p.Sheet!.Value);
        Assert.Equal("SHA-512", p.AlgorithmName!.Value);
        Assert.Equal(Convert.ToBase64String(SheetLinkSaveGuard.Hash(Key, Convert.FromBase64String(p.SaltValue!.Value!), (int)p.SpinCount!.Value)), p.HashValue!.Value);
        // every edit option stays refused (true = protected), pivots stay usable
        Assert.True(p.FormatCells!.Value && p.InsertRows!.Value && p.DeleteColumns!.Value && p.Sort!.Value);
        Assert.False(p.PivotTables!.Value);
    }

    [Fact]
    public void An_edit_range_over_the_linked_range_is_dropped_and_one_elsewhere_kept()
    {
        var bytes = Workbook(sheetExtras: ws =>
        {
            var prot = ProtectedWith(Key);
            ws.InsertAfter(prot, ws.GetFirstChild<SheetData>());
            ws.InsertAfter(new ProtectedRanges(
                new ProtectedRange { Name = "sneaky", SequenceOfReferences = new ListValue<StringValue> { InnerText = "B2:B3" } },
                new ProtectedRange { Name = "mine", SequenceOfReferences = new ListValue<StringValue> { InnerText = "F1:F10" } }), prot);
        });
        var after = SheetLinkSaveGuard.Restore(bytes, new[] { (Locked, (SheetLinkDataDoc?)Stored()) }, out var n);
        Assert.Equal(1, n);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(after), false);
        var names = doc.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<ProtectedRange>().Select(r => r.Name!.Value).ToList();
        Assert.Equal(new[] { "mine" }, names);
    }

    [Fact]
    public void Files_without_links_or_without_the_linked_sheet_are_saved_as_sent()
    {
        var bytes = Workbook(c => c["B3"] = Text("B3", "anything"));
        Assert.Same(bytes, SheetLinkSaveGuard.Restore(bytes, Array.Empty<(SheetLinkDoc, SheetLinkDataDoc?)>(), out _));
        var other = Workbook(c => c["B3"] = Text("B3", "anything"), sheetName: "Other");
        Assert.Same(other, SheetLinkSaveGuard.Restore(other, new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out var n));
        Assert.Equal(0, n);
        var junk = new byte[] { 1, 2, 3 };
        Assert.Same(junk, SheetLinkSaveGuard.Restore(junk, new[] { (Link, (SheetLinkDataDoc?)Stored()) }, out _));
    }
}
