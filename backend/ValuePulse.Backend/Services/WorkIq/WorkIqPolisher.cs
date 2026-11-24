using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// "Polish this document" for Word files, restyled in place so content, images and comments stay: one palette, a title
/// and heading hierarchy (Cambria headings over Calibri body, per the docx skill), tables with a shaded header row and
/// banded rows, and "Page X of Y" in the footer. The result is saved as a new version (undo = version history).
/// </summary>
public static class WorkIqPolisher
{
    public sealed record Palette(string Name, string Primary, string Text, string Muted, string Band, string Border);
    public static readonly Palette[] Palettes =
    {
        new("Midnight Executive", "1E2761", "1F2937", "6B7280", "EEF2FB", "C9D3EE"),
        new("Ocean", "065A82", "1F2937", "6B7280", "EAF4F8", "BFD9E5"),
        new("Forest & Moss", "2C5F2D", "1F2933", "6B7280", "EFF5EA", "C7DBC0"),
        new("Charcoal Minimal", "36454F", "212121", "6B7280", "F2F2F2", "D4D4D4"),
        new("Berry & Cream", "6D2E46", "2B1F24", "7A6A70", "F6EEF1", "E2C9D2"),
    };

    /// <summary>PulseIQ reports: black headings (as the document guides ask), a dark navy table header, light gray rules</summary>
    public static readonly Palette Report = new("Report", "1E2761", "1F1F1F", "595959", "F2F4F8", "D9D9D9");

    public static byte[] PolishDocx(byte[] input, string paletteName, string title, string? headings = null)
    {
        var p = paletteName == Report.Name ? Report : Palettes.FirstOrDefault(x => x.Name.Equals(paletteName, StringComparison.OrdinalIgnoreCase)) ?? Palettes[0];
        var head = headings ?? p.Primary;
        using var ms = new MemoryStream();
        ms.Write(input); ms.Position = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var main = doc.MainDocumentPart!;
            var stylesPart = main.StyleDefinitionsPart ?? main.AddNewPart<StyleDefinitionsPart>();
            stylesPart.Styles ??= new W.Styles();
            var styles = stylesPart.Styles;

            void Style(string id, string name, string font, int halfPoints, bool bold, string color, int before, int after, bool keepNext, string? basedOn = "Normal", int? outline = null, bool italic = false)
            {
                styles.Elements<W.Style>().Where(s => s.StyleId?.Value == id).ToList().ForEach(s => s.Remove());
                var ppr = new W.StyleParagraphProperties(new W.SpacingBetweenLines { Before = before.ToString(), After = after.ToString(), Line = "276", LineRule = W.LineSpacingRuleValues.Auto });
                if (keepNext) ppr.PrependChild(new W.KeepNext());
                if (outline != null) ppr.Append(new W.OutlineLevel { Val = outline });
                var rpr = new W.StyleRunProperties(
                    new W.RunFonts { Ascii = font, HighAnsi = font, ComplexScript = font },
                    new W.Color { Val = color }, new W.FontSize { Val = halfPoints.ToString() }, new W.FontSizeComplexScript { Val = halfPoints.ToString() });
                if (bold) rpr.PrependChild(new W.Bold());
                if (italic) rpr.Append(new W.Italic());
                var st = new W.Style(new W.StyleName { Val = name }, new W.UIPriority { Val = 9 }, new W.PrimaryStyle(), ppr, rpr)
                { Type = W.StyleValues.Paragraph, StyleId = id };
                if (basedOn != null) st.InsertAfter(new W.BasedOn { Val = basedOn }, st.GetFirstChild<W.StyleName>());
                if (id == "Normal") st.Default = true;
                styles.Append(st);
            }
            Style("Normal", "Normal", "Calibri", 22, false, p.Text, 0, 140, false, basedOn: null);
            Style("Title", "Title", "Cambria", 56, true, head, 0, 120, true);
            Style("Subtitle", "Subtitle", "Calibri", 26, false, p.Muted, 0, 360, true, italic: false);
            Style("Heading1", "heading 1", "Cambria", 32, true, head, 400, 120, true, outline: 0);
            Style("Heading2", "heading 2", "Calibri", 26, true, p.Text, 280, 100, true, outline: 1);
            Style("Heading3", "heading 3", "Calibri", 23, true, head, 220, 80, true, outline: 2);

            var body = main.Document!.Body!;
            // a document without a title: its first paragraph becomes one
            var paras = body.Elements<W.Paragraph>().Where(x => !string.IsNullOrWhiteSpace(x.InnerText)).ToList();
            static string? StyleOf(W.Paragraph x) => x.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            if (paras.Count > 0 && !paras.Any(x => StyleOf(x) == "Title"))
            {
                var first = paras[0];
                first.ParagraphProperties ??= new W.ParagraphProperties();
                first.ParagraphProperties.ParagraphStyleId = new W.ParagraphStyleId { Val = "Title" };
            }
            // headings drop direct colour/size so the styles show (bold/italic in body text stays)
            foreach (var para in body.Descendants<W.Paragraph>().Where(x => StyleOf(x) is "Title" or "Subtitle" or "Heading1" or "Heading2" or "Heading3"))
                foreach (var rp in para.Descendants<W.RunProperties>())
                {
                    rp.Color?.Remove(); rp.FontSize?.Remove(); rp.RunFonts?.Remove(); rp.Caps?.Remove();
                }

            // tables: full width, light borders, shaded header row, banded body rows, roomy cells
            foreach (var t in body.Descendants<W.Table>())
            {
                // KPI tiles keep their own look (light tiles, a big value over a small label), not a header row
                if (t.GetFirstChild<W.TableProperties>()?.TableCaption?.Val?.Value == "PulseIQ key figures") continue;
                var tp = t.GetFirstChild<W.TableProperties>() ?? t.PrependChild(new W.TableProperties());
                tp.TableStyle?.Remove();
                tp.TableWidth = new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" };
                tp.TableBorders = new W.TableBorders(
                    new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = p.Border },
                    new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = p.Border },
                    new W.LeftBorder { Val = W.BorderValues.Nil }, new W.RightBorder { Val = W.BorderValues.Nil },
                    new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = p.Border },
                    new W.InsideVerticalBorder { Val = W.BorderValues.Nil });
                tp.TableCellMarginDefault = new W.TableCellMarginDefault(
                    new W.TopMargin { Width = "80", Type = W.TableWidthUnitValues.Dxa }, new W.TableCellLeftMargin { Width = 120, Type = W.TableWidthValues.Dxa },
                    new W.BottomMargin { Width = "80", Type = W.TableWidthUnitValues.Dxa }, new W.TableCellRightMargin { Width = 120, Type = W.TableWidthValues.Dxa });
                var rows = t.Elements<W.TableRow>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    var header = i == 0;
                    if (header)
                    {
                        var trp = rows[i].TableRowProperties ?? rows[i].PrependChild(new W.TableRowProperties());
                        if (trp.GetFirstChild<W.TableHeader>() == null) trp.Append(new W.TableHeader());
                    }
                    foreach (var cell in rows[i].Elements<W.TableCell>())
                    {
                        var cp = cell.TableCellProperties ?? cell.PrependChild(new W.TableCellProperties());
                        cp.Shading = header ? new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = p.Primary, Color = "auto" }
                            : i % 2 == 0 ? new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = p.Band, Color = "auto" } : null;
                        foreach (var run in cell.Descendants<W.Run>())
                        {
                            var rp = run.RunProperties ?? run.PrependChild(new W.RunProperties());
                            rp.Color = header ? new W.Color { Val = "FFFFFF" } : null;
                            if (header && rp.Bold == null) rp.Bold = new W.Bold();
                            rp.FontSize = new W.FontSize { Val = "20" };
                        }
                    }
                }
            }

            // footer: "Page X of Y"; header: the document's name, quiet
            var sect = body.Elements<W.SectionProperties>().LastOrDefault() ?? body.AppendChild(new W.SectionProperties());
            foreach (var r in sect.Elements<W.FooterReference>().ToList()) r.Remove();
            foreach (var r in sect.Elements<W.HeaderReference>().ToList()) r.Remove();
            W.Run Text(string t, string color, int size) => new(new W.RunProperties(new W.Color { Val = color }, new W.FontSize { Val = size.ToString() }), new W.Text(t) { Space = SpaceProcessingModeValues.Preserve });
            W.Run Field(string code, string color) => new(new W.RunProperties(new W.Color { Val = color }, new W.FontSize { Val = "18" }), new W.FieldChar { FieldCharType = W.FieldCharValues.Begin });
            var footerPart = main.AddNewPart<FooterPart>();
            footerPart.Footer = new W.Footer(new W.Paragraph(
                new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }),
                Text("Page ", p.Muted, 18),
                new W.SimpleField(Text("1", p.Muted, 18)) { Instruction = " PAGE " },
                Text(" of ", p.Muted, 18),
                new W.SimpleField(Text("1", p.Muted, 18)) { Instruction = " NUMPAGES " }));
            var headerPart = main.AddNewPart<HeaderPart>();
            headerPart.Header = new W.Header(new W.Paragraph(
                new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Right }), Text(title, p.Muted, 16)));
            sect.PrependChild(new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(footerPart) });
            sect.PrependChild(new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(headerPart) });
            main.Document.Save();
            stylesPart.Styles.Save();
        }
        return ms.ToArray();
    }
}
