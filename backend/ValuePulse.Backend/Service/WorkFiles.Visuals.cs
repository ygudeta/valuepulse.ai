using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ValuePulse.Backend.API.Service;

/// <summary>
/// Data visuals in documents and decks: charts and tables built from the data product's query results (never from
/// numbers the writer typed), KPI tiles, and how they are drawn in Word.
/// </summary>
public static partial class WorkFiles
{
    /// <summary>Charts (report visuals and chart slides) and tables that name a data table get its real values; the rest are dropped.</summary>
    public static void ResolveVisuals(WorkDoc doc, List<WorkDataTable> tables)
    {
        Console.Error.WriteLine($"Work visuals: {tables.Count} data tables ({string.Join("; ", tables.Select(t => $"{t.Id} {t.Title} [{string.Join(", ", t.Columns)}] {t.Rows.Count} rows"))}); " +
            $"{doc.Slides.Count(s => s.Chart != null)} chart slides ({doc.Slides.Count(s => s.Chart?.FromTable != null)} from tables), {doc.Sections.Sum(x => x.Visuals.Count)} section visuals");
        foreach (var s in doc.Slides)
            if (s.Chart?.FromTable != null && !FillChart(s.Chart, tables))
            {
                // the table or columns didn't match: a slide of its takeaways, not an empty chart
                s.Chart = null;
                if (s.Layout == "chart") s.Layout = "bullets";
            }
        // a chart only renders on a chart slide; the writer sometimes puts one on a bullets slide (its bullets sit beside the chart)
        foreach (var sl in doc.Slides)
            if (sl.Chart != null && sl.Chart.Categories.Count > 1 && sl.Chart.Series.Count > 0 && sl.Layout is not ("chart" or "cover" or "closing" or "section" or "stats"))
                sl.Layout = "chart";
        foreach (var sec in doc.Sections)
            sec.Visuals = sec.Visuals.Where(v => v.Kind switch
            {
                "figures" => v.Figures.Count > 0,
                "chart" => v.Chart != null && (v.Chart.FromTable == null ? v.Chart.Categories.Count > 1 && v.Chart.Series.Count > 0 : FillChart(v.Chart, tables)),
                "table" => FillTable(v, tables),
                "media" => !string.IsNullOrWhiteSpace(v.MediaName) && IsFileLink(v.MediaUrl, out _),
                _ => false,
            }).ToList();
        EnsureCharts(doc, tables);
    }

    /// <summary>A media link is a WorkIQ file page on the web: a document can carry what an agent wrote, so no other scheme or page is made clickable.</summary>
    private static bool IsFileLink(string? url, out Uri? link) =>
        Uri.TryCreate(url, UriKind.Absolute, out link)
        && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp)
        && link.AbsolutePath.StartsWith("/workiq/file/", StringComparison.Ordinal);

    /// <summary>
    /// A report shows at least two charts when its data allows (data-rich-work: 2–4). The writer sometimes asks for one;
    /// the rest come from data tables no chart uses yet: a label column that tells the rows apart, the measure that matters
    /// most (shares, rates, averages, totals), placed in the section that shows or names the table. Values come from the
    /// query results, like every other visual.
    /// </summary>
    private static void EnsureCharts(WorkDoc doc, List<WorkDataTable> tables)
    {
        if (doc.Sections.Count == 0 || tables.Count == 0) return;
        int Charts() => doc.Sections.Sum(x => x.Visuals.Count(v => v.Kind == "chart"));
        var used = doc.Sections.SelectMany(x => x.Visuals).Where(v => v.Kind == "chart").Select(v => v.Chart?.FromTable)
            .Where(x => x != null).Select(x => TableOf(x, tables)?.Id).ToHashSet();
        foreach (var t in tables)
        {
            if (Charts() >= 2) break;
            if (used.Contains(t.Id) || t.Rows.Count < 2) continue;
            bool Numeric(int c) => t.Rows.Count(r => c < r.Count && Number(r[c]) != null && !Regex.IsMatch(r[c] ?? "", @"^\d{4}-\d{2}")) >= t.Rows.Count * 0.8;
            int Distinct(int c) => t.Rows.Select(r => c < r.Count ? r[c] : "").Distinct().Count();
            var cols = Enumerable.Range(0, t.Columns.Count).ToList();
            var labels = cols.Where(c => !Numeric(c) && Distinct(c) > 1).OrderByDescending(Distinct).ToList();
            var x = labels.FirstOrDefault(c => Distinct(c) == t.Rows.Count, labels.Count > 0 ? labels[0] : -1);
            if (x < 0) continue;
            var measures = cols.Where(c => c != x && Numeric(c) && Distinct(c) > 1 && !Regex.IsMatch(t.Columns[c], @"(^|_)(id|key|corr)", RegexOptions.IgnoreCase)).ToList();
            if (measures.Count == 0) continue;
            var y = measures.OrderBy(c =>
            {
                var n = t.Columns[c].ToLowerInvariant();
                return Regex.IsMatch(n, "share|pct|percent|rate|%") ? 0 : Regex.IsMatch(n, "avg|average|mean") ? 1 : Regex.IsMatch(n, "total|sum|amount|count") ? 2 : 3;
            }).First();
            var overTime = Regex.IsMatch(t.Columns[x], "date|month|year|quarter|week|period", RegexOptions.IgnoreCase)
                           || t.Rows.All(r => Regex.IsMatch(x < r.Count ? r[x] ?? "" : "", @"^\d{4}"));
            var chart = new WorkChart
            {
                FromTable = t.Id, X = t.Columns[x], Y = new() { t.Columns[y] },
                Type = overTime ? "line" : t.Rows.Count > 6 ? "bar" : "column",
                Top = overTime || t.Rows.Count <= 10 ? null : 10,
                Title = $"{Readable(t.Columns[y])} by {Regex.Replace(Readable(t.Columns[x]).ToLowerInvariant(), @"\s+(name|label|desc)$", "")}",
            };
            if (!FillChart(chart, tables)) continue;
            // where the table is shown, else where its title is talked about, else the middle of the report
            var words = Regex.Matches(t.Title.ToLowerInvariant(), "[a-z]{4,}").Select(m => m.Value).ToList();
            var home = doc.Sections.FirstOrDefault(sx => sx.Visuals.Any(v => v.Kind == "table" && TableOf(v.FromTable, tables)?.Id == t.Id))
                       ?? doc.Sections.Skip(1).OrderByDescending(sx => words.Count(w => (sx.Heading + " " + sx.Markdown).ToLowerInvariant().Contains(w))).FirstOrDefault()
                       ?? doc.Sections[doc.Sections.Count / 2];
            var at = home.Visuals.FindIndex(v => v.Kind == "table");
            var visual = new WorkVisual
            {
                Kind = "chart", Title = chart.Title, Chart = chart,
                Note = $"Based on: {t.Title}, {t.Rows.Count} rows of the data product's query results.",
            };
            if (at >= 0) home.Visuals.Insert(at, visual); else home.Visuals.Add(visual);
            used.Add(t.Id);
            Console.Error.WriteLine($"Work visuals: added chart \"{chart.Title}\" from {t.Id} (the writer asked for {Charts() - 1})");
        }
    }

    private static WorkDataTable? TableOf(string? id, List<WorkDataTable> tables) =>
        tables.FirstOrDefault(t => string.Equals(t.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? tables.FirstOrDefault(t => string.Equals(t.Title, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>a column by name (as listed, any case, or ignoring spaces and underscores)</summary>
    private static int ColumnOf(WorkDataTable t, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        string Key(string x) => Regex.Replace(x.ToLowerInvariant(), "[^a-z0-9%]", "");
        var i = t.Columns.FindIndex(c => string.Equals(c, name.Trim(), StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : t.Columns.FindIndex(c => Key(c) == Key(name));
    }

    /// <summary>a query column as people read it: "thrombosis_rate_with_marker" → "Thrombosis rate with marker" (names already written for people stay)</summary>
    private static string Readable(string name)
    {
        if (!(name.Contains('_') || name == name.ToLowerInvariant())) return name;
        var s = Regex.Replace(name.Replace('_', ' ').Trim(), @"\s+", " ");
        s = Regex.Replace(s, @"\b(pct|percent)\b", "%", RegexOptions.IgnoreCase);
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    /// <summary>"$1,234.5M", "12.5%", "(3.2)" → the number in it</summary>
    private static double? Number(string? cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return null;
        var neg = cell.Trim().StartsWith("(") && cell.Trim().EndsWith(")");
        var m = Regex.Match(cell.Replace(",", ""), @"-?\d+(\.\d+)?");
        if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return neg ? -Math.Abs(v) : v;
    }

    /// <summary>a category as people read it: 1989-01-01 → 1989 (whole years) or Jan 1989 (months)</summary>
    private static List<string> Labels(List<string> raw)
    {
        var dates = raw.Select(r => Regex.Match(r ?? "", @"^(\d{4})-(\d{2})-(\d{2})")).ToList();
        if (raw.Count == 0 || dates.Any(d => !d.Success)) return raw.Select(r => (r ?? "").Length > 28 ? r![..27] + "…" : r ?? "").ToList();
        var yearly = dates.All(d => d.Groups[2].Value == "01" && d.Groups[3].Value == "01");
        return dates.Select(d => yearly ? d.Groups[1].Value
            : new DateTime(int.Parse(d.Groups[1].Value), int.Parse(d.Groups[2].Value), 1).ToString("MMM yyyy", CultureInfo.InvariantCulture)).ToList();
    }

    /// <summary>a column holding an amount (avg_pt, total_revenue, thrombosis_rate), not a category to plot along</summary>
    private static readonly Regex MeasureName = new(@"(^|[_\s])(avg|average|mean|median|sum|total|count|cnt|num|rate|ratio|share|pct|percent|min|max|stddev|std)([_\s]|$)", RegexOptions.IgnoreCase);

    private static bool FillChart(WorkChart c, List<WorkDataTable> tables)
    {
        var t = TableOf(c.FromTable, tables);
        if (t == null) { Console.Error.WriteLine($"Work visuals: chart \"{c.Title}\" names table {c.FromTable}, which isn't one of the data tables"); return false; }
        var x = ColumnOf(t, c.X);
        var ys = c.Y.Select(y => (Name: y, I: ColumnOf(t, y))).Where(y => y.I >= 0 && y.I != x).Take(3).ToList();
        if (x < 0 || ys.Count == 0)
        {
            Console.Error.WriteLine($"Work visuals: chart \"{c.Title}\" asks {t.Id} for x={c.X} y=[{string.Join(", ", c.Y)}]; the table has [{string.Join(", ", t.Columns)}]");
            return false;
        }
        // the x axis is a category, a period or a level; never another measure ("Avg PT by avg TAT2" plotted one average
        // against another as if it were a category, which says nothing)
        if (MeasureName.IsMatch(t.Columns[x]) && t.Rows.All(r => r.Count <= x || string.IsNullOrWhiteSpace(r[x]) || Number(r[x]) != null))
        {
            Console.Error.WriteLine($"Work visuals: chart \"{c.Title}\" puts the measure {t.Columns[x]} on the x axis; dropped");
            return false;
        }
        // a row without a category label draws an unnamed bar
        var rows = t.Rows.Where(r => r.Count > Math.Max(x, ys.Max(y => y.I)) && !string.IsNullOrWhiteSpace(r[x]) && ys.Any(y => Number(r[y.I]) != null)).ToList();
        if (c.Top is int top && top > 0) rows = rows.OrderByDescending(r => Number(r[ys[0].I]) ?? double.MinValue).Take(Math.Min(top, 20)).ToList();
        else if (rows.Count > 24) rows = rows.TakeLast(24).ToList();
        if (rows.Count < 2) return false;
        c.Categories = Labels(rows.Select(r => r[x]).ToList());
        c.Series = ys.Select(y => new WorkSeries { Name = Readable(t.Columns[y.I]), Values = rows.Select(r => Number(r[y.I])).ToList() }).ToList();
        if (c.Unit == null && rows.Any(r => (r[ys[0].I] ?? "").Contains('%'))) c.Unit = "%";
        if (c.Type is not ("column" or "bar" or "line")) c.Type = rows.Count > 8 && c.Top == null ? "line" : "column";
        return true;
    }

    private static bool FillTable(WorkVisual v, List<WorkDataTable> tables)
    {
        var t = TableOf(v.FromTable, tables);
        if (t == null) return v.Rows.Count > 0 && v.Columns.Count > 0;
        var cols = v.Columns.Select(c => ColumnOf(t, c)).Where(i => i >= 0).Distinct().Take(6).ToList();
        if (cols.Count == 0) cols = Enumerable.Range(0, Math.Min(6, t.Columns.Count)).ToList();
        v.Columns = cols.Select(i => Readable(t.Columns[i])).ToList();
        v.Rows = t.Rows.Take(Math.Clamp(v.Top ?? 12, 3, 20)).Select(r => cols.Select(i => i < r.Count ? r[i] : "").ToList()).ToList();
        return v.Rows.Count > 0;
    }

    // ---- Word

    /// <summary>a visual after a section's text: KPI tiles, a native (editable) chart, or a table; title above, "Based on" under</summary>
    private static void Visual(MainDocumentPart main, W.Body body, WorkVisual v, Func<string?, string?, bool, W.Paragraph> P, ref int drawings)
    {
        W.Paragraph Caption(string text, bool bold, string color, string size)
        {
            var p = new W.Paragraph(new W.ParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = bold ? "200" : "40", After = bold ? "80" : "200" }));
            var rp = new W.RunProperties(new W.Color { Val = color }, new W.FontSize { Val = size });
            if (bold) rp.Append(new W.Bold()); else rp.Append(new W.Italic());
            p.Append(new W.Run(rp, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
            return p;
        }
        if (!string.IsNullOrWhiteSpace(v.Title)) body.Append(Caption(v.Title, true, Ink, "20"));
        switch (v.Kind)
        {
            case "figures":
                {
                    var table = new W.Table(new W.TableProperties(
                        new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
                        new W.TableBorders(new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 18, Color = "FFFFFF" }),
                        new W.TableCellMarginDefault(new W.TopMargin { Width = "120", Type = W.TableWidthUnitValues.Dxa }, new W.BottomMargin { Width = "120", Type = W.TableWidthUnitValues.Dxa },
                            new W.StartMargin { Width = "160", Type = W.TableWidthUnitValues.Dxa }, new W.EndMargin { Width = "160", Type = W.TableWidthUnitValues.Dxa })));
                    // a caption marks the tiles for the polisher (it would restyle them as a header row); the typed setter keeps schema order
                    table.GetFirstChild<W.TableProperties>()!.TableCaption = new W.TableCaption { Val = "PulseIQ key figures" };
                    var row = new W.TableRow();
                    foreach (var f in v.Figures.Take(4))
                    {
                        var cell = new W.TableCell(new W.TableCellProperties(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = "F1F3FB", Color = "auto" }));
                        cell.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }),
                            new W.Run(new W.RunProperties(new W.Bold(), new W.Color { Val = Primary }, new W.FontSize { Val = "36" }), new W.Text(f.Value))));
                        cell.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }),
                            new W.Run(new W.RunProperties(new W.Bold(), new W.Color { Val = Ink }, new W.FontSize { Val = "18" }), new W.Text(f.Label))));
                        if (!string.IsNullOrWhiteSpace(f.Note))
                            cell.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }),
                                new W.Run(new W.RunProperties(new W.Color { Val = Muted }, new W.FontSize { Val = "16" }), new W.Text(Regex.Replace(f.Note, @"\s*\[\d+\]", "")))));
                        row.Append(cell);
                    }
                    table.Append(row);
                    body.Append(table);
                    body.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "120" })));
                    break;
                }
            case "chart" when v.Chart != null:
                {
                    var cp = main.AddNewPart<ChartPart>();
                    var emb = cp.AddEmbeddedPackagePart(EmbeddedPackagePartType.Xlsx);
                    using (var book = ChartBook(v.Chart)) emb.FeedData(book);
                    cp.ChartSpace = new DocumentFormat.OpenXml.Drawing.Charts.ChartSpace(ChartXml(v.Chart, cp.GetIdOfPart(emb), 9));
                    var rid = main.GetIdOfPart(cp);
                    var id = ++drawings;
                    long cx = 5943600, cy = v.Chart.Type == "bar" ? Math.Clamp(500000L + v.Chart.Categories.Count * 260000L, 2000000L, 4200000L) : 2900000L;
                    body.Append(new W.Paragraph(
                        "<w:p xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                        "<w:pPr><w:keepNext/><w:spacing w:before=\"0\" w:after=\"0\"/></w:pPr><w:r><w:drawing>" +
                        $"<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/>" +
                        $"<wp:docPr id=\"{id}\" name=\"Chart {id}\"/><wp:cNvGraphicFramePr/>" +
                        $"<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart r:id=\"{rid}\"/></a:graphicData></a:graphic></wp:inline>" +
                        "</w:drawing></w:r></w:p>"));
                    break;
                }
            case "table" when v.Rows.Count > 0:
                {
                    // the report's own table style (the markdown table builder)
                    string Cell(string x) => (x ?? "").Replace("|", "/").Replace("\n", " ").Trim();
                    var md = new StringBuilder();
                    md.AppendLine("| " + string.Join(" | ", v.Columns.Select(Cell)) + " |");
                    md.AppendLine("|" + string.Join("|", v.Columns.Select(_ => "---")) + "|");
                    foreach (var r in v.Rows) md.AppendLine("| " + string.Join(" | ", r.Select(Cell)) + " |");
                    Markdown(body, md.ToString(), P);
                    // the table and its "Based on" line stay on one page
                    if (body.LastChild is W.Table dt)
                        foreach (var para in dt.Descendants<W.Paragraph>())
                            (para.ParagraphProperties ??= new W.ParagraphProperties()).KeepNext = new W.KeepNext();
                    break;
                }
            case "media" when !string.IsNullOrWhiteSpace(v.MediaName) && IsFileLink(v.MediaUrl, out var mediaUri):
                {
                    // Word cannot play WorkIQ media: it keeps a poster picture (video) and a link, named after the file, to the viewer
                    if (!string.IsNullOrWhiteSpace(v.Poster))
                    {
                        byte[]? png = null;
                        try { png = Convert.FromBase64String(v.Poster); } catch (FormatException) { }
                        if (png is { Length: > 0 })
                        {
                            var img = main.AddImagePart(ImagePartType.Png);
                            using (var ps = new MemoryStream(png)) img.FeedData(ps);
                            var rid = main.GetIdOfPart(img);
                            var id = ++drawings;
                            long cx = 4572000, cy = 2571750; // 16:9, 5 x 2.8125 in
                            var alt = System.Security.SecurityElement.Escape(v.MediaName);
                            body.Append(new W.Paragraph(
                                "<w:p xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                                "<w:pPr><w:keepNext/><w:spacing w:before=\"0\" w:after=\"40\"/></w:pPr><w:r><w:drawing>" +
                                $"<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/>" +
                                $"<wp:docPr id=\"{id}\" name=\"Poster {id}\" descr=\"{alt}\"/><wp:cNvGraphicFramePr/>" +
                                "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">" +
                                $"<pic:pic><pic:nvPicPr><pic:cNvPr id=\"{id}\" name=\"Poster {id}\"/><pic:cNvPicPr/></pic:nvPicPr>" +
                                $"<pic:blipFill><a:blip r:embed=\"{rid}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>" +
                                $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic>" +
                                "</a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>"));
                        }
                    }
                    var rel = main.AddHyperlinkRelationship(mediaUri!, true);
                    body.Append(new W.Paragraph(
                        new W.ParagraphProperties(new W.SpacingBetweenLines { After = "120" }),
                        new W.Hyperlink(new W.Run(new W.RunProperties(new W.Color { Val = Primary }, new W.Underline { Val = W.UnderlineValues.Single }),
                            new W.Text("Watch: " + v.MediaName) { Space = SpaceProcessingModeValues.Preserve })) { Id = rel.Id }));
                    break;
                }
        }
        if (!string.IsNullOrWhiteSpace(v.Note)) body.Append(Caption(Regex.Replace(v.Note.Trim(), @"\s*\[\d+\]", ""), false, Muted, "16"));
    }
}
