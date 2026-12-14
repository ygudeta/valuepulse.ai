using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using ValuePulse.Backend.API.Service;
using W = DocumentFormat.OpenXml.Wordprocessing;
using Kind = ValuePulse.Backend.API.Services.WorkIq.AgentMarkdown.Kind;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>.docx and .pptx from an agent's markdown, on the same blank templates as "New document" / "New presentation".</summary>
public static class AgentOfficeFiles
{
    public const int MaxSlides = 50;

    public static byte[] Docx(string title, string markdown, string author)
    {
        using var ms = new MemoryStream();
        using (var t = WorkIqTemplates.Open(".docx")) t.CopyTo(ms);
        ms.Position = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var main = doc.MainDocumentPart!;
            var body = main.Document.Body ??= new W.Body();
            var sect = body.Elements<W.SectionProperties>().LastOrDefault()?.CloneNode(true);
            body.RemoveAllChildren();

            W.Paragraph P(string? style, IEnumerable<OpenXmlElement> content)
            {
                var p = new W.Paragraph();
                if (style != null) p.Append(new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }));
                foreach (var c in content) p.Append(c);
                return p;
            }
            W.Run Run(string text, bool bold = false, bool italic = false, bool code = false, bool link = false)
            {
                var rp = new W.RunProperties();
                if (code) rp.Append(new W.RunFonts { Ascii = "Consolas", HighAnsi = "Consolas" });
                if (bold) rp.Append(new W.Bold());
                if (italic) rp.Append(new W.Italic());
                if (link) rp.Append(new W.Color { Val = "4F46E5" }, new W.Underline { Val = W.UnderlineValues.Single });
                return new W.Run(rp, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });
            }
            IEnumerable<OpenXmlElement> Runs(string text, bool header = false)
            {
                foreach (var s in AgentMarkdown.Inline(text))
                {
                    // in-app paths have no meaning in a downloaded file: they stay as readable text
                    if (s.Href != null && Uri.TryCreate(s.Href, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
                        yield return new W.Hyperlink(Run(s.Text, s.Bold || header, s.Italic, s.Code, true)) { Id = main.AddHyperlinkRelationship(uri, true).Id };
                    else yield return Run(s.Href == null ? s.Text : $"{s.Text} ({s.Href})", s.Bold || header, s.Italic, s.Code);
                }
            }

            body.Append(P("Title", new[] { Run(title) }));
            foreach (var b in AgentMarkdown.Parse(markdown))
            {
                switch (b.Kind)
                {
                    case Kind.Heading: body.Append(P("Heading" + Math.Clamp(b.Level, 1, 3), Runs(b.Text))); break;
                    case Kind.Paragraph: body.Append(P(null, Runs(b.Text))); break;
                    case Kind.Bullet: body.Append(P("ListBullet", Runs(b.Text))); break;
                    case Kind.Number: body.Append(P("ListNumber", Runs(b.Text))); break;
                    case Kind.Code:
                        foreach (var line in b.Text.Split('\n')) body.Append(P(null, new[] { Run(line, code: true) }));
                        break;
                    case Kind.Table:
                        var cols = b.Rows!.Max(r => r.Count);
                        W.TableBorders Borders() => new(
                            new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                            new W.LeftBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                            new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                            new W.RightBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                            new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                            new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" });
                        var table = new W.Table(new W.TableProperties(new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" }, Borders()));
                        var grid = new W.TableGrid();
                        for (var c = 0; c < cols; c++) grid.Append(new W.GridColumn { Width = (9000 / cols).ToString() });
                        table.Append(grid);
                        for (var r = 0; r < b.Rows.Count; r++)
                        {
                            var row = new W.TableRow();
                            for (var c = 0; c < cols; c++)
                                row.Append(new W.TableCell(P(null, Runs(c < b.Rows[r].Count ? b.Rows[r][c] : "", r == 0))));
                            table.Append(row);
                        }
                        body.Append(table);
                        body.Append(new W.Paragraph());
                        break;
                }
            }
            if (sect != null) body.Append(sect);
            main.Document.Save();
            doc.PackageProperties.Title = title;
            doc.PackageProperties.Creator = author;
        }
        return ms.ToArray();
    }

    /// <summary>One slide per part, in order and with its own words: nothing is rewritten, merged or left out.</summary>
    public static WorkDoc Deck(string title, IReadOnlyList<string> parts)
    {
        var deck = new WorkDoc { Kind = "deck", Format = "pptx", Title = title };
        for (var i = 0; i < parts.Count; i++)
        {
            var blocks = AgentMarkdown.Parse(parts[i]);
            var heading = blocks.FirstOrDefault(b => b.Kind == Kind.Heading);
            var slide = new WorkSlide { Layout = "plain", Title = heading != null ? Plain(heading.Text) : i == 0 ? title : "" };
            var rest = blocks.Where(b => !ReferenceEquals(b, heading)).ToList();
            if (rest.Count == 1 && rest[0].Kind == Kind.Table)
            {
                var rows = rest[0].Rows!;
                slide.Layout = "table";
                slide.Table = new WorkTable { Columns = rows[0].Select(Plain).ToList(), Rows = rows.Skip(1).Select(r => r.Select(Plain).ToList()).ToList() };
            }
            else
            {
                var number = 0;
                slide.Bullets = rest.SelectMany(b =>
                {
                    number = b.Kind == Kind.Number ? number + 1 : 0;
                    return b.Kind switch
                    {
                        Kind.Table => b.Rows!.Select(r => string.Join("  |  ", r.Select(Plain))),
                        Kind.Code => b.Text.Split('\n').AsEnumerable(),
                        Kind.Bullet => new[] { "• " + Plain(b.Text) },
                        Kind.Number => new[] { $"{number}. " + Plain(b.Text) },
                        Kind.Heading => new[] { $"**{Plain(b.Text)}**" },
                        _ => new[] { Plain(b.Text) },
                    };
                }).ToList();
            }
            deck.Slides.Add(slide);
        }
        return deck;
    }

    /// <summary>Slide text: bold stays (the slide writer draws it), links keep their address, other marks go.</summary>
    private static string Plain(string text) => string.Concat(AgentMarkdown.Inline(text).Select(s =>
    {
        var t = s.Href != null && s.Href != s.Text ? $"{s.Text} ({s.Href})" : s.Text;
        // the slide writer reads "[1]" as a citation mark and removes it
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\[(?=\d{1,2}\])", "[​");
        return s.Bold ? $"**{t}**" : t;
    }));

    public static byte[] Pptx(string title, IReadOnlyList<string> parts, string author)
    {
        using var ms = new MemoryStream();
        ms.Write(WorkFiles.Pptx(Deck(title, parts)));
        ms.Position = 0;
        using (var doc = PresentationDocument.Open(ms, true)) doc.PackageProperties.Creator = author;
        return ms.ToArray();
    }
}
