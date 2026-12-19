using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using ValuePulse.Backend.API.Services.WorkIq;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ValuePulse.Backend.API.Service;

/// <summary>
/// A Work document as a native, editable file: PowerPoint (real text boxes, tables and speaker notes on a 16:9 deck)
/// or Word (Title, headings, lists, tables, citations and a linked Sources list, then the WorkIQ polish). Both start
/// from WorkIQ's blank templates so they open in the WorkIQ editors, PowerPoint, Word, Keynote and Google.
/// </summary>
public static partial class WorkFiles
{
    // one palette for the deck, the Word file (Midnight Executive) and the preview in the chat
    // one palette for the deck, the Word file and the preview: toned (not pure) white and black, one indigo accent,
    // an orange second series (told apart by lightness too), warm hairlines
    private const string Dark = "15193A", Primary = "3B4CCA", Accent = "8E9BFF", Second = "E07A3F", Ink = "1C2333", Muted = "5F6676",
        Light = "FAF9F6", Panel = "F1EFE9", Line = "E2DFD8", Font = "Calibri";

    public static string FileName(WorkDoc d, string ext)
    {
        var n = Regex.Replace(d.Title ?? "PulseIQ", @"[^\w\- ]+", "").Trim();
        n = Regex.Replace(n, @"\s+", "_");
        return (n.Length == 0 ? "PulseIQ" : n.Length > 60 ? n[..60] : n) + "." + ext;
    }

    // ---------------------------------------------------------------- PowerPoint

    private static long E(double inches) => (long)Math.Round(inches * 914400);
    private static string X(string? s) => SecurityElement.Escape(s ?? "") ?? "";
    private static readonly Regex Cite = new(@"\s*(\[\d{1,2}\])+");

    private sealed class Slide
    {
        public readonly StringBuilder Xml = new();
        public int Id = 2;
        public readonly HashSet<int> Cites = new();
        public Func<string, string>? Link;
        public SlidePart? Part;
    }

    /// <summary>"**Lead.** text [2]" → runs (bold lead-in), the citations collected for the slide's footer</summary>
    private static string Runs(Slide s, string? text, int size, string color, bool bold = false, bool italic = false, string? font = null, int spc = 0, bool caps = false, string? link = null)
    {
        text ??= "";
        foreach (Match m in Regex.Matches(text, @"\[(\d{1,2})\]")) s.Cites.Add(int.Parse(m.Groups[1].Value));
        text = Cite.Replace(text, "");
        var sb = new StringBuilder();
        var parts = Regex.Split(text, @"(\*\*[^*]+\*\*)");
        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            var b = bold || (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4);
            var t = part.StartsWith("**") && part.EndsWith("**") && part.Length > 4 ? part[2..^2] : part.Replace("**", "");
            sb.Append($"<a:r><a:rPr lang=\"en-US\" sz=\"{size * 100}\"{(b ? " b=\"1\"" : "")}{(italic ? " i=\"1\"" : "")}{(spc != 0 ? $" spc=\"{spc}\"" : "")}{(caps ? " cap=\"all\"" : "")} dirty=\"0\">");
            sb.Append($"<a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill><a:latin typeface=\"{font ?? Font}\"/><a:cs typeface=\"{font ?? Font}\"/>");
            if (link != null && s.Link != null) sb.Append($"<a:hlinkClick r:id=\"{s.Link(link)}\"/>");
            sb.Append($"</a:rPr><a:t>{X(t)}</a:t></a:r>");
        }
        return sb.ToString();
    }

    private static string Para(string runs, string align = "l", int after = 0, string? bullet = null, string? bulletColor = null, double indent = 0, int lineSpacing = 100)
    {
        var ppr = new StringBuilder($"<a:pPr algn=\"{align}\"");
        if (bullet != null) ppr.Append($" marL=\"{E(indent)}\" indent=\"{-E(indent)}\"");
        ppr.Append($"><a:lnSpc><a:spcPct val=\"{lineSpacing * 1000}\"/></a:lnSpc><a:spcAft><a:spcPts val=\"{after * 100}\"/></a:spcAft>");
        if (bullet != null) ppr.Append($"<a:buClr><a:srgbClr val=\"{bulletColor ?? Primary}\"/></a:buClr><a:buSzPct val=\"100000\"/><a:buFont typeface=\"Arial\"/><a:buChar char=\"{X(bullet)}\"/>");
        else ppr.Append("<a:buNone/>");
        ppr.Append("</a:pPr>");
        return $"<a:p>{ppr}{runs}</a:p>";
    }

    private static string Fill(string? color, int alpha = 100) => color == null
        ? "<a:noFill/>"
        : $"<a:solidFill><a:srgbClr val=\"{color}\">{(alpha < 100 ? $"<a:alpha val=\"{alpha * 1000}\"/>" : "")}</a:srgbClr></a:solidFill>";

    private static void Shape(Slide s, double x, double y, double w, double h, string geom = "rect", string? fill = null, string? line = null,
        double lineW = 1, int alpha = 100, int lineAlpha = 100, string? paras = null, string anchor = "t", double inset = 0, double radius = 0.08)
    {
        var id = s.Id++;
        var av = geom == "roundRect" ? $"<a:gd name=\"adj\" fmla=\"val {(int)(radius * 100000)}\"/>" : "";
        s.Xml.Append($"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{(paras != null ? "Text" : "Shape")} {id}\"/><p:cNvSpPr{(paras != null ? " txBox=\"1\"" : "")}/><p:nvPr/></p:nvSpPr>");
        s.Xml.Append($"<p:spPr><a:xfrm><a:off x=\"{E(x)}\" y=\"{E(y)}\"/><a:ext cx=\"{E(w)}\" cy=\"{E(h)}\"/></a:xfrm><a:prstGeom prst=\"{geom}\"><a:avLst>{av}</a:avLst></a:prstGeom>");
        s.Xml.Append(Fill(fill, alpha));
        s.Xml.Append(line == null ? "<a:ln><a:noFill/></a:ln>" : $"<a:ln w=\"{(long)(lineW * 12700)}\">{Fill(line, lineAlpha)}</a:ln>");
        s.Xml.Append("</p:spPr>");
        if (paras != null)
            s.Xml.Append($"<p:txBody><a:bodyPr wrap=\"square\" lIns=\"{E(inset)}\" tIns=\"{E(inset)}\" rIns=\"{E(inset)}\" bIns=\"{E(inset)}\" anchor=\"{anchor}\" rtlCol=\"0\"><a:normAutofit/></a:bodyPr><a:lstStyle/>{paras}</p:txBody>");
        s.Xml.Append("</p:sp>");
    }

    private static void Text(Slide s, double x, double y, double w, double h, string paras, string anchor = "t") =>
        Shape(s, x, y, w, h, paras: paras, anchor: anchor);

    /// <summary>about how tall these paragraphs are at this size in this width (inches)</summary>
    private static double Tall(IEnumerable<string> paras, int size, double width, double after)
    {
        var perLine = Math.Max(10, (width - 0.35) * 150 / size);
        return paras.Sum(p => Math.Ceiling(Math.Max(1, Cite.Replace(p, "").Replace("**", "").Length) / perLine) * size * 1.2 / 72 + after / 72);
    }

    private static int Fit(int total, params (int Below, int Size)[] steps)
    {
        foreach (var (below, size) in steps) if (total < below) return size;
        return steps[^1].Size - 2;
    }

    public static byte[] Pptx(WorkDoc d)
    {
        using var ms = new MemoryStream();
        using (var t = WorkIqTemplates.Open(".pptx")) t.CopyTo(ms);
        ms.Position = 0;
        using (var doc = PresentationDocument.Open(ms, true))
        {
            var pp = doc.PresentationPart!;
            var pres = pp.Presentation;
            var master = pp.SlideMasterParts.First();
            var layout = master.SlideLayoutParts.FirstOrDefault(l => l.SlideLayout.Type?.Value == P.SlideLayoutValues.Blank) ?? master.SlideLayoutParts.First();

            // the blank's own slide goes
            pres.SlideIdList ??= new P.SlideIdList();
            foreach (var sid in pres.SlideIdList.Elements<P.SlideId>().ToList())
            {
                pp.DeletePart(sid.RelationshipId!);
                sid.Remove();
            }
            var notesMaster = NotesMaster(pp, master);

            var slides = d.Slides.ToList();
            if (d.Sources.Count > 0) slides.Add(new WorkSlide { Layout = "sources", Title = "Sources" });
            uint nextId = 256;
            for (var i = 0; i < slides.Count; i++)
            {
                var part = pp.AddNewPart<SlidePart>();
                part.AddPart(layout);
                var s = new Slide { Link = url => part.AddHyperlinkRelationship(new Uri(url), true).Id, Part = part };
                var bg = Render(s, slides[i], d, i + 1);
                part.Slide = new P.Slide(
                    "<p:sld xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\">" +
                    $"<p:cSld><p:bg><p:bgPr>{Fill(bg)}<a:effectLst/></p:bgPr></p:bg><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
                    "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>" +
                    s.Xml + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
                pres.SlideIdList.Append(new P.SlideId { Id = nextId++, RelationshipId = pp.GetIdOfPart(part) });
                var used = s.Cites.OrderBy(n => n).Select(n => d.Sources.FirstOrDefault(x => x.N == n)).Where(x => x != null).ToList();
                var notes = Cite.Replace(slides[i].Notes ?? "", "").Trim();
                if (used.Count > 0) notes += (notes.Length > 0 ? "\n" : "") + "Sources: " + string.Join("; ", used.Select(x => $"{x!.Site}, {x.Title}"));
                if (notes.Length > 0) Notes(part, notesMaster, notes);
            }
            pres.Save();
            doc.PackageProperties.Title = d.Title;
            doc.PackageProperties.Creator = "PulseIQ";
        }
        return ms.ToArray();
    }

    /// <summary>the slide's shapes; returns its background colour</summary>
    private static string Render(Slide s, WorkSlide sl, WorkDoc d, int number)
    {
        // 13.33 x 7.5 in: 0.85 in side margins, the title at the same place on every content slide, a footer row at 6.9 in
        const double L = 0.85, CW = 11.63, TitleY = 0.62, Bottom = 6.6;
        List<string> Bul(IEnumerable<string>? items) => (items ?? Enumerable.Empty<string>()).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();
        double Head(string ink = Ink, string? lead = null)
        {
            var y = TitleY;
            if (!string.IsNullOrWhiteSpace(sl.Kicker))
            {
                Text(s, L, y - 0.05, CW, 0.32, Para(Runs(s, sl.Kicker, 12, ink == Ink ? Primary : Accent, bold: true, spc: 150, caps: true)));
                y += 0.32;
            }
            var size = sl.Title.Length <= 60 ? 32 : 28;
            var h = Tall(new[] { sl.Title }, size, CW, 0);
            Text(s, L, y, CW, h + 0.1, Para(Runs(s, sl.Title, size, ink, bold: true), lineSpacing: 95));
            y += h + 0.15;
            if (!string.IsNullOrWhiteSpace(lead ?? sl.Lead))
            {
                var lh = Tall(new[] { lead ?? sl.Lead! }, 20, 9.6, 0);
                Text(s, L, y, 9.6, lh + 0.1, Para(Runs(s, lead ?? sl.Lead, 20, ink == Ink ? Muted : "C9CDF2")));
                y += lh + 0.1;
            }
            return Math.Max(y + 0.3, 1.85);
        }
        void Footer(bool dark = false)
        {
            var cites = s.Cites.OrderBy(n => n).Select(n => d.Sources.FirstOrDefault(x => x.N == n)).Where(x => x != null).Select(x => x!.Site).Distinct().ToList();
            var color = dark ? "9AA0D6" : Muted;
            if (cites.Count > 0) Text(s, L, 6.92, CW - 1, 0.34, Para(Runs(s, "Source: " + string.Join(", ", cites), 12, color)));
            Text(s, L + CW - 1, 6.92, 1, 0.34, Para(Runs(s, number.ToString(), 12, color), "r"));
        }

        switch (sl.Layout)
        {
            case "cover":
            {
                CoverMotif(s, d.Title);
                Shape(s, L, 2.25, 0.75, 0.06, fill: Accent);
                var t = sl.Title.Length > 0 ? sl.Title : d.Title;
                var size = t.Length <= 40 ? 46 : t.Length <= 70 ? 40 : 34;
                var th = Tall(new[] { t }, size, 8.4, 0);
                Text(s, L, 2.45, 8.4, th + 0.2, Para(Runs(s, t, size, "FFFFFF", bold: true), lineSpacing: 92));
                var lead = sl.Lead ?? d.Subtitle;
                if (!string.IsNullOrWhiteSpace(lead)) Text(s, L, 2.6 + th, 8.2, 1.0, Para(Runs(s, lead, 20, "C9CDF2")));
                Text(s, L, 6.5, 8, 0.4, Para(Runs(s, $"{d.Date} · Prepared with PulseIQ", 13, "9AA0D6")));
                return Dark;
            }
            case "quote":
            {
                // the one statement slide, on the accent colour
                if (!string.IsNullOrWhiteSpace(sl.Title)) Text(s, L, 1.9, 10, 0.4, Para(Runs(s, sl.Title, 14, "D9DDFF", bold: true, spc: 150, caps: true)));
                var q = sl.Quote ?? "";
                var size = q.Length < 90 ? 40 : q.Length < 140 ? 34 : 30;
                Text(s, L, 2.4, 10.6, 3.6, Para(Runs(s, q, size, "FFFFFF", bold: true), lineSpacing: 105));
                Footer(true);
                return Primary;
            }
            case "stats":
            {
                var top = Head();
                var stats = sl.Stats ?? new();
                var rest = Bul(sl.Bullets).Take(2).ToList();
                double gap = 0.5, w = (CW - gap * (stats.Count - 1)) / Math.Max(1, stats.Count), h = 2.6;
                var y = rest.Count == 0 ? top + Math.Max(0, (Bottom - top - h) / 2 - 0.2) : top + 0.15;
                for (var i = 0; i < stats.Count; i++)
                {
                    var x = L + i * (w + gap);
                    Shape(s, x, y, w, 0.035, fill: Line);
                    Shape(s, x, y, 0.8, 0.07, fill: Primary);
                    Text(s, x, y + 0.3, w, 1.2, Para(Runs(s, stats[i].Value, stats.Count <= 3 ? 66 : 54, Dark, bold: true), lineSpacing: 90));
                    // the note sits under however many lines the label takes
                    var labelH = Tall(new[] { stats[i].Label }, 18, w - 0.1, 0);
                    Text(s, x, y + 1.5, w - 0.1, labelH + 0.05, Para(Runs(s, stats[i].Label, 18, Ink, bold: true)));
                    if (!string.IsNullOrWhiteSpace(stats[i].Note)) Text(s, x, y + 1.55 + labelH, w - 0.1, 0.9, Para(Runs(s, stats[i].Note, 15, Muted)));
                }
                if (rest.Count > 0)
                    Text(s, L, Bottom - 0.5 - 0.45 * rest.Count, 9.6, 0.5 + 0.45 * rest.Count, string.Concat(rest.Select(b => Para(Runs(s, b, 18, Ink), after: 6, bullet: "▪", indent: 0.3))), "b");
                Footer();
                return Light;
            }
            case "chart":
            {
                var top = Head();
                var side = Bul(sl.Bullets).Take(3).ToList();
                var cw = side.Count > 0 ? 7.6 : CW;
                var c = sl.Chart!;
                // a title that already names its unit ("Thrombosis rate by diagnosis, %") gets no "(%)" after it
                var label = string.Join(" ", new[] { c.Title, string.IsNullOrWhiteSpace(c.Unit) || (c.Title ?? "").Contains(c.Unit, StringComparison.OrdinalIgnoreCase) ? null : $"({c.Unit})" }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (label.Length > 0) Text(s, L, top, cw, 0.4, Para(Runs(s, label, 15, Muted, bold: true)));
                Chart(s, c, L, top + 0.45, cw, Bottom - top - 0.45);
                if (side.Count > 0)
                {
                    var x = L + cw + 0.5;
                    Shape(s, x, top + 0.1, CW - cw - 0.5, 0.035, fill: Line);
                    Text(s, x, top + 0.3, CW - cw - 0.5, Bottom - top - 0.3,
                        string.Concat(side.Select(b => Para(Runs(s, b, 18, Ink), after: 14))));
                }
                Footer();
                return Light;
            }
            case "columns":
            {
                var top = Head() + 0.1;
                var cols = sl.Columns ?? new();
                double gap = 0.5, w = (CW - gap * (cols.Count - 1)) / Math.Max(1, cols.Count);
                var size = cols.Max(c => c.Bullets.Sum(b => b.Length)) > 260 ? 17 : 18;
                for (var i = 0; i < cols.Count; i++)
                {
                    var x = L + i * (w + gap);
                    Shape(s, x, top, w, 0.035, fill: Line);
                    Shape(s, x, top, 0.8, 0.07, fill: Primary);
                    var hh = Tall(new[] { cols[i].Heading }, 20, w, 0);
                    Text(s, x, top + 0.25, w, hh + 0.1, Para(Runs(s, cols[i].Heading, 20, Ink, bold: true)));
                    Text(s, x, top + 0.45 + hh, w, Bottom - top - 0.5 - hh,
                        string.Concat(Bul(cols[i].Bullets).Select(b => Para(Runs(s, b, size, Ink), after: 10, bullet: "▪", indent: 0.25))));
                }
                Footer();
                return Light;
            }
            case "steps":
            {
                var top = Head();
                var steps = sl.Steps ?? new();
                double w = CW / Math.Max(1, steps.Count);
                top = Math.Max(top, top + (Bottom - top - 3.0) / 2 - 0.1);
                Shape(s, L + w / 2, top + 0.35, CW - w, 0.035, fill: Line);
                for (var i = 0; i < steps.Count; i++)
                {
                    var cx = L + i * w + w / 2;
                    Shape(s, cx - 0.35, top, 0.7, 0.7, "ellipse", fill: Primary,
                        paras: Para(Runs(s, (i + 1).ToString(), 20, "FFFFFF", bold: true), "ctr"), anchor: "ctr");
                    Text(s, L + i * w + 0.1, top + 0.95, w - 0.2, 0.8, Para(Runs(s, steps[i].Title, 19, Ink, bold: true), "ctr"));
                    if (!string.IsNullOrWhiteSpace(steps[i].Text)) Text(s, L + i * w + 0.1, top + 1.7, w - 0.2, 1.5, Para(Runs(s, steps[i].Text, 16, Muted), "ctr"));
                }
                Footer();
                return Light;
            }
            case "table":
            {
                var top = Head() + 0.05;
                var tb = sl.Table!;
                var cols = Math.Max(1, tb.Columns.Count);
                var size = tb.Rows.Count > 5 || cols > 4 ? 15 : 17;
                // the first column (labels) gets more room; numbers sit right-aligned
                var weights = Enumerable.Range(0, cols).Select(c => Math.Clamp(tb.Rows.Select(r => c < r.Count ? r[c].Length : 0).Append(c < tb.Columns.Count ? tb.Columns[c].Length : 0).Max(), 6, 40)).Select(v => (double)v).ToList();
                var total = weights.Sum();
                var colW = weights.Select(v => E(CW * v / total)).ToList();
                bool Numeric(int c) => tb.Rows.Count > 0 && tb.Rows.All(r => c >= r.Count || Regex.IsMatch(Cite.Replace(r[c], "").Trim(), @"^[-+(]?[$€£]?[-+]?[\d.,]+\s*(%|[KMBT]|bn|m|pts?|x)?\)?$|^(n/?a|-)$", RegexOptions.IgnoreCase));
                var rowH = E(size * 2.1 / 72);
                var g = new StringBuilder();
                var id = s.Id++;
                g.Append($"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"{id}\" name=\"Table {id}\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr>");
                g.Append($"<p:xfrm><a:off x=\"{E(L)}\" y=\"{E(top)}\"/><a:ext cx=\"{colW.Sum()}\" cy=\"{rowH * (tb.Rows.Count + 1)}\"/></p:xfrm>");
                g.Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr firstRow=\"1\"/><a:tblGrid>");
                foreach (var w in colW) g.Append($"<a:gridCol w=\"{w}\"/>");
                g.Append("</a:tblGrid>");
                void Row(IList<string> cells, bool head, bool last, IList<string?>? tones = null)
                {
                    g.Append($"<a:tr h=\"{rowH}\">");
                    for (var c = 0; c < cols; c++)
                    {
                        var text = c < cells.Count ? cells[c] : "";
                        var align = c > 0 && Numeric(c) ? "r" : "l";
                        g.Append("<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>");
                        // a colour rule's tone (hex) colours the cell text and tints the cell; the icon and label are in the text
                        var tone = tones != null && c < tones.Count && tones[c] is { Length: 6 } t && Regex.IsMatch(t, "^[0-9A-Fa-f]{6}$") ? t : null;
                        g.Append(Para(Runs(s, text, head ? size - 2 : size, head ? Muted : tone ?? Ink, bold: head || c == 0 || tone != null, caps: head), align));
                        g.Append($"</a:txBody><a:tcPr marL=\"{E(c == 0 ? 0.02 : 0.15)}\" marR=\"{E(0.15)}\" marT=\"{E(0.05)}\" marB=\"{E(0.05)}\" anchor=\"ctr\">");
                        var bottom = head ? $"<a:lnB w=\"19050\"><a:solidFill><a:srgbClr val=\"{Ink}\"/></a:solidFill></a:lnB>"
                            : last ? "<a:lnB><a:noFill/></a:lnB>" : $"<a:lnB w=\"9525\"><a:solidFill><a:srgbClr val=\"{Line}\"/></a:solidFill></a:lnB>";
                        g.Append($"<a:lnL><a:noFill/></a:lnL><a:lnR><a:noFill/></a:lnR><a:lnT><a:noFill/></a:lnT>{bottom}{(tone != null ? $"<a:solidFill><a:srgbClr val=\"{tone}\"><a:alpha val=\"12000\"/></a:srgbClr></a:solidFill>" : "<a:noFill/>")}");
                        g.Append("</a:tcPr></a:tc>");
                    }
                    g.Append("</a:tr>");
                }
                Row(tb.Columns, true, false);
                for (var r = 0; r < tb.Rows.Count; r++) Row(tb.Rows[r], false, r == tb.Rows.Count - 1, tb.CellColors != null && r < tb.CellColors.Count ? tb.CellColors[r] : null);
                g.Append("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>");
                s.Xml.Append(g);
                Footer();
                return Light;
            }
            case "closing":
            {
                var top = Head("FFFFFF");
                var items = Bul(sl.Bullets);
                var size = items.Sum(b => b.Length) > 420 ? 18 : 20;
                var each = Math.Min(1.05, (Bottom - top) / Math.Max(1, items.Count));
                for (var i = 0; i < items.Count; i++)
                {
                    var y = top + i * each;
                    Text(s, L, y, 0.6, 0.6, Para(Runs(s, (i + 1).ToString("00"), 20, Accent, bold: true)));
                    Shape(s, L + 0.75, y + 0.04, 0.02, Math.Max(0.4, each - 0.3), fill: "3A4170");
                    Text(s, L + 0.95, y, 9.4, each, Para(Runs(s, items[i], size, "FFFFFF")));
                }
                Footer(true);
                return Dark;
            }
            case "sources":
            {
                var top = Head();
                var list = d.Sources.Take(18).ToList();
                var two = list.Count > 8;
                var half = two ? (list.Count + 1) / 2 : list.Count;
                for (var c = 0; c < 2; c++)
                {
                    var chunk = list.Skip(c * half).Take(half).ToList();
                    if (chunk.Count == 0) continue;
                    var paras = string.Concat(chunk.Select(x =>
                        Para(Runs(s, $"{x.N}  ", 13, Primary, bold: true) + Runs(s, x.Site ?? "", 13, Ink, bold: true) +
                             Runs(s, ", " + x.Title, 13, Muted, link: x.Url), after: 9)));
                    Text(s, L + c * (CW / 2 + 0.2), top, two ? CW / 2 - 0.2 : CW, Bottom - top, paras);
                }
                Text(s, L + CW - 1, 6.92, 1, 0.34, Para(Runs(s, number.ToString(), 12, Muted), "r"));
                return Light;
            }
            case "plain": // every line as written (agent decks): the type shrinks so all of it stays on the slide
            {
                var top = Head();
                var lines = Bul(sl.Bullets);
                if (lines.Count > 0)
                {
                    var size = 20;
                    while (size > 9 && Tall(lines.ToArray(), size, CW, 0) + lines.Count * 0.1 > Bottom - top) size--;
                    Text(s, L, top, CW, Bottom - top, string.Concat(lines.Select(b => Para(Runs(s, b, size, Ink), after: 6))));
                }
                Footer();
                return Light;
            }
            default: // bullets
            {
                var top = Head();
                var items = Bul(sl.Bullets).Take(5).ToList();
                // parallel bold lead-ins read better as a grid of short blocks
                var leads = items.Select(b => Regex.Match(b, @"^\*\*(.+?)\*\*[\s.:,-]*(.*)$")).ToList();
                if (items.Count is >= 2 and <= 4 && leads.All(m => m.Success && m.Groups[1].Value.Length <= 40))
                {
                    var perRow = items.Count == 3 ? 3 : 2;
                    var rows = (items.Count + perRow - 1) / perRow;
                    double gap = 0.5, w = (CW - gap * (perRow - 1)) / perRow, rh = Math.Min(2.2, (Bottom - top) / rows);
                    for (var i = 0; i < items.Count; i++)
                    {
                        var x = L + (i % perRow) * (w + gap);
                        var y = top + (i / perRow) * rh;
                        Shape(s, x, y, w, 0.035, fill: Line);
                        Shape(s, x, y, 0.8, 0.07, fill: Primary);
                        Text(s, x, y + 0.22, w, 0.5, Para(Runs(s, leads[i].Groups[1].Value.TrimEnd('.', ':'), 20, Ink, bold: true)));
                        Text(s, x, y + 0.72, w, rh - 0.8, Para(Runs(s, leads[i].Groups[2].Value, 18, Muted)));
                    }
                }
                else
                {
                    var size = items.Sum(b => b.Length) > 360 ? 18 : 20;
                    var spacing = (int)Math.Clamp(((Bottom - top) - Tall(items, size, 9.6, 0)) * 72 / Math.Max(1, items.Count) * 0.5, 10, 28);
                    Text(s, L, top, 9.6, Bottom - top, string.Concat(items.Select(b => Para(Runs(s, b, size, Ink), after: spacing, bullet: "▪", indent: 0.32))));
                }
                Footer();
                return Light;
            }
        }
    }

    /// <summary>
    /// A native PowerPoint chart (editable in PowerPoint, Keynote and the WorkIQ editor) with its data in an embedded
    /// workbook: one indigo series (orange and gray for more), values labelled, no gridlines, the value axis from zero.
    /// </summary>
    private static void Chart(Slide s, WorkChart c, double x, double y, double w, double h)
    {
        if (s.Part == null) return;
        var cp = s.Part.AddNewPart<ChartPart>();
        var emb = cp.AddEmbeddedPackagePart(EmbeddedPackagePartType.Xlsx);
        using (var book = ChartBook(c)) emb.FeedData(book);
        var dataId = cp.GetIdOfPart(emb);
        cp.ChartSpace = new DocumentFormat.OpenXml.Drawing.Charts.ChartSpace(ChartXml(c, dataId, 14));
        var chartId = s.Part.GetIdOfPart(cp);
        var id = s.Id++;
        s.Xml.Append($"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"{id}\" name=\"Chart {id}\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>");
        s.Xml.Append($"<p:xfrm><a:off x=\"{E(x)}\" y=\"{E(y)}\"/><a:ext cx=\"{E(w)}\" cy=\"{E(h)}\"/></p:xfrm>");
        s.Xml.Append($"<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" r:id=\"{chartId}\"/></a:graphicData></a:graphic></p:graphicFrame>");
    }


    /// <summary>a native chart's XML (the same for a slide and a Word report), with its data in the embedded workbook dataId; size: label points</summary>
    private static string ChartXml(WorkChart c, string dataId, int size)
    {
        var n = c.Categories.Count;
        var colours = new[] { Primary, Second, "9AA0B5" };
        var fmt = c.Unit?.Trim() switch
        {
            "%" => "0.#\"%\"",
            var u when u != null && u.StartsWith("$") => "\"$\"#,##0.##\"" + X(u[1..]) + "\"",
            _ => "#,##0.##",
        };
        string Txt(int size, string color, bool bold = false) =>
            $"<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz=\"{size * 100}\" b=\"{(bold ? 1 : 0)}\"><a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill><a:latin typeface=\"{Font}\"/></a:defRPr></a:pPr><a:endParaRPr lang=\"en-US\"/></a:p></c:txPr>";
        string Col(int k) => ((char)('B' + k)).ToString();
        var line = c.Type == "line";
        // target and reference lines: dashed lines over a column or line chart (a horizontal bar chart keeps them as bars,
        // a line cannot be drawn across horizontal bars), each in its own colour; never more colours asked for than exist
        var refColours = new[] { "15803D", "475569", "0E7490", "B45309" };
        bool AsLine(WorkSeries se) => se.Reference && c.Type != "bar";
        string Colour(int k) => c.Series[k].Reference
            ? refColours[c.Series.Take(k).Count(x => x.Reference) % refColours.Length]
            : colours[c.Series.Take(k).Count(x => !x.Reference) % colours.Length];
        var sers = new StringBuilder();
        var refs = new StringBuilder();
        for (var k = 0; k < c.Series.Count; k++)
        {
            var se = c.Series[k];
            if (AsLine(se) && !line)
            {
                refs.Append($"<c:ser><c:idx val=\"{k}\"/><c:order val=\"{k}\"/>");
                refs.Append($"<c:tx><c:strRef><c:f>Sheet1!${Col(k)}$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{X(se.Name)}</c:v></c:pt></c:strCache></c:strRef></c:tx>");
                refs.Append(RefLine(Colour(k)));
                Points(refs, se, k);
                refs.Append("<c:smooth val=\"0\"/></c:ser>");
                continue;
            }
            sers.Append($"<c:ser><c:idx val=\"{k}\"/><c:order val=\"{k}\"/>");
            sers.Append($"<c:tx><c:strRef><c:f>Sheet1!${Col(k)}$1</c:f><c:strCache><c:ptCount val=\"1\"/><c:pt idx=\"0\"><c:v>{X(se.Name)}</c:v></c:pt></c:strCache></c:strRef></c:tx>");
            // a colour rule's tone (hex) on a point, when the deck carries one: bars fill with it, line markers take it
            string? Tone(int i) => se.PointColors != null && i < se.PointColors.Count && se.PointColors[i] is { Length: 6 } t && Regex.IsMatch(t, "^[0-9A-Fa-f]{6}$") ? t : null;
            if (AsLine(se))
            {
                sers.Append(RefLine(Colour(k)));
                Points(sers, se, k);
                sers.Append("<c:smooth val=\"0\"/></c:ser>");
                continue;
            }
            sers.Append(line
                ? $"<c:spPr><a:ln w=\"34925\" cap=\"rnd\"><a:solidFill><a:srgbClr val=\"{Colour(k)}\"/></a:solidFill><a:round/></a:ln></c:spPr><c:marker><c:symbol val=\"circle\"/><c:size val=\"7\"/><c:spPr><a:solidFill><a:srgbClr val=\"{Colour(k)}\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr></c:marker>" +
                  string.Concat(se.Values.Select((v, i) => i).Where(i => Tone(i) != null).Select(i => $"<c:dPt><c:idx val=\"{i}\"/><c:marker><c:symbol val=\"diamond\"/><c:size val=\"10\"/><c:spPr><a:solidFill><a:srgbClr val=\"{Tone(i)}\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr></c:marker><c:bubble3D val=\"0\"/></c:dPt>"))
                : (se.Reference
                    // a reference on horizontal bars: a hatched bar in its colour, so it never reads as a data bar
                    ? $"<c:spPr><a:pattFill prst=\"wdDnDiag\"><a:fgClr><a:srgbClr val=\"{Colour(k)}\"/></a:fgClr><a:bgClr><a:srgbClr val=\"FFFFFF\"/></a:bgClr></a:pattFill><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"{Colour(k)}\"/></a:solidFill></a:ln></c:spPr><c:invertIfNegative val=\"0\"/>"
                    : $"<c:spPr><a:solidFill><a:srgbClr val=\"{Colour(k)}\"/></a:solidFill><a:ln><a:noFill/></a:ln></c:spPr><c:invertIfNegative val=\"0\"/>") +
                  string.Concat(se.Values.Select((v, i) => (v, i)).Where(t => t.v < 0 || Tone(t.i) != null).Select(t => $"<c:dPt><c:idx val=\"{t.i}\"/><c:invertIfNegative val=\"0\"/><c:bubble3D val=\"0\"/><c:spPr><a:solidFill><a:srgbClr val=\"{Tone(t.i) ?? "9AA0B5"}\"/></a:solidFill></c:spPr></c:dPt>")));
            // label every value when there are few, else only the last (lines) or none
            var labels = c.Series.Count == 1 && n <= 12 || c.Series.Count > 1 && n <= 5;
            sers.Append(labels
                ? $"<c:dLbls><c:numFmt formatCode=\"{X(fmt)}\" sourceLinked=\"0\"/><c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>{Txt(size, Ink, true)}<c:dLblPos val=\"{(line ? "t" : "outEnd")}\"/><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"0\"/><c:showSerName val=\"0\"/><c:showPercent val=\"0\"/><c:showBubbleSize val=\"0\"/></c:dLbls>"
                : "<c:dLbls><c:delete val=\"1\"/></c:dLbls>");
            Points(sers, se, k);
            if (line) sers.Append("<c:smooth val=\"0\"/>");
            sers.Append("</c:ser>");
        }
        // categories and values of series k (the embedded workbook's column)
        void Points(StringBuilder b, WorkSeries se, int k)
        {
            b.Append($"<c:cat><c:strRef><c:f>Sheet1!$A$2:$A${n + 1}</c:f><c:strCache><c:ptCount val=\"{n}\"/>");
            for (var i = 0; i < n; i++) b.Append($"<c:pt idx=\"{i}\"><c:v>{X(c.Categories[i])}</c:v></c:pt>");
            b.Append($"</c:strCache></c:strRef></c:cat><c:val><c:numRef><c:f>Sheet1!${Col(k)}$2:${Col(k)}${n + 1}</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"{n}\"/>");
            for (var i = 0; i < n && i < se.Values.Count; i++)
                if (se.Values[i] is double v) b.Append($"<c:pt idx=\"{i}\"><c:v>{v.ToString(System.Globalization.CultureInfo.InvariantCulture)}</c:v></c:pt>");
            b.Append("</c:numCache></c:numRef></c:val>");
        }
        // a dashed line without markers or value labels: its name (with its value) is in the legend
        static string RefLine(string colour) =>
            $"<c:spPr><a:ln w=\"22225\" cap=\"rnd\"><a:solidFill><a:srgbClr val=\"{colour}\"/></a:solidFill><a:prstDash val=\"dash\"/><a:round/></a:ln></c:spPr><c:marker><c:symbol val=\"none\"/></c:marker><c:dLbls><c:delete val=\"1\"/></c:dLbls>";
        var bars = c.Series.Count(x => !(AsLine(x) && !line));
        var group = line
            ? $"<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>{sers}<c:marker val=\"1\"/><c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:lineChart>"
            : $"<c:barChart><c:barDir val=\"{(c.Type == "bar" ? "bar" : "col")}\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>{sers}<c:gapWidth val=\"{(n <= 3 ? 220 : bars > 1 ? 80 : 55)}\"/>{(bars > 1 ? "<c:overlap val=\"-10\"/>" : "")}<c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:barChart>" +
              (refs.Length > 0 ? $"<c:lineChart><c:grouping val=\"standard\"/><c:varyColors val=\"0\"/>{refs}<c:marker val=\"1\"/><c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:lineChart>" : "");
        var horizontal = c.Type == "bar";
        var catAx = $"<c:catAx><c:axId val=\"5001\"/><c:scaling><c:orientation val=\"{(horizontal ? "maxMin" : "minMax")}\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"{(horizontal ? "l" : "b")}\"/><c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"low\"/><c:spPr><a:ln w=\"12700\"><a:solidFill><a:srgbClr val=\"{Muted}\"/></a:solidFill></a:ln></c:spPr>{Txt(size, Ink)}<c:crossAx val=\"5002\"/><c:crosses val=\"autoZero\"/><c:auto val=\"1\"/><c:lblAlgn val=\"ctr\"/><c:lblOffset val=\"100\"/><c:noMultiLvlLbl val=\"0\"/></c:catAx>";
        var valAx = $"<c:valAx><c:axId val=\"5002\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"1\"/><c:axPos val=\"{(horizontal ? "b" : "l")}\"/><c:numFmt formatCode=\"{X(fmt)}\" sourceLinked=\"0\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"5001\"/><c:crosses val=\"autoZero\"/><c:crossBetween val=\"between\"/></c:valAx>";
        var legend = c.Series.Count > 1 ? $"<c:legend><c:legendPos val=\"t\"/><c:overlay val=\"0\"/>{Txt(size, Ink)}</c:legend>" : "";
        return (
            "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            "<c:roundedCorners val=\"0\"/><c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea><c:layout/>" + group + catAx + valAx +
            "<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr></c:plotArea>" + legend + "<c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart>" +
            "<c:spPr><a:noFill/><a:ln><a:noFill/></a:ln></c:spPr>" + Txt(size, Ink) +
            $"<c:externalData r:id=\"{dataId}\"><c:autoUpdate val=\"0\"/></c:externalData></c:chartSpace>");
    }

    /// <summary>the chart's data as a one-sheet workbook (categories in A, one column per series), so "Edit data" works</summary>
    private static MemoryStream ChartBook(WorkChart c)
    {
        var ms = new MemoryStream();
        using (var x = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = x.AddWorkbookPart();
            wb.Workbook = new S.Workbook();
            var ws = wb.AddNewPart<WorksheetPart>();
            var data = new S.SheetData();
            S.Cell Str(string r, string v) => new() { CellReference = r, DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text(v)) };
            string Col(int k) => ((char)('A' + k)).ToString();
            var head = new S.Row { RowIndex = 1 };
            head.Append(Str("A1", ""));
            for (var k = 0; k < c.Series.Count; k++) head.Append(Str($"{Col(k + 1)}1", c.Series[k].Name));
            data.Append(head);
            for (var i = 0; i < c.Categories.Count; i++)
            {
                var row = new S.Row { RowIndex = (uint)(i + 2) };
                row.Append(Str($"A{i + 2}", c.Categories[i]));
                for (var k = 0; k < c.Series.Count; k++)
                    if (c.Series[k].Values[i] is double v)
                        row.Append(new S.Cell { CellReference = $"{Col(k + 1)}{i + 2}", CellValue = new S.CellValue(v.ToString(System.Globalization.CultureInfo.InvariantCulture)), DataType = S.CellValues.Number });
                data.Append(row);
            }
            ws.Worksheet = new S.Worksheet(data);
            wb.Workbook.AppendChild(new S.Sheets(new S.Sheet { Id = wb.GetIdOfPart(ws), SheetId = 1, Name = "Sheet1" }));
            wb.Workbook.Save();
        }
        ms.Position = 0;
        return ms;
    }

    /// <summary>which of the three ValuePulse cover motifs a deck gets (the same rule as the preview: the title's character sum)</summary>
    public static int MotifOf(string? title) => (title ?? "").Sum(c => (int)c) % 3;

    // the motifs' geometry, in inches on the 13.33 x 7.5 slide (the preview draws the same numbers at 96 px per inch)
    public static readonly (double X, double Y)[] PulsePoints =
    {
        (6.2, 5.75), (7.8, 5.75), (8.1, 5.45), (8.35, 6.0), (8.6, 5.75), (9.2, 5.75), (9.45, 4.45), (9.7, 6.25), (9.95, 5.15),
        (10.25, 5.75), (11.0, 5.75), (11.4, 5.15), (12.0, 4.8), (12.6, 4.3), (13.33, 4.0),
    };
    public static readonly double[] BarHeights = { 1.1, 1.6, 1.3, 2.2, 1.9, 2.8, 2.4, 3.4, 3.0, 3.9 };
    public static readonly double[] TrendRows = { 5.0, 4.6, 4.8, 3.9, 3.5, 3.7, 2.7, 2.2, 2.4, 1.3, 0.6 };

    private static void CoverMotif(Slide s, string? title)
    {
        switch (MotifOf(title))
        {
            case 0: // a data pulse that becomes a growth curve
                Freeform(s, new[] { (6.2, 5.75), (13.33, 5.75) }, Accent, 0.75, 25);
                Freeform(s, PulsePoints, Accent, 2.25, 90);
                Shape(s, 9.45 - 0.16, 4.45 - 0.16, 0.32, 0.32, "ellipse", fill: Accent, alpha: 25);
                Shape(s, 9.45 - 0.07, 4.45 - 0.07, 0.14, 0.14, "ellipse", fill: "FFFFFF");
                break;
            case 1: // rising bars, the last one solid
                for (var i = 0; i < BarHeights.Length; i++)
                {
                    var h = BarHeights[i];
                    var last = i == BarHeights.Length - 1;
                    Shape(s, 9.3 + i * 0.4, 6.1 - h, 0.26, h, "roundRect", fill: Accent, alpha: last ? 100 : 14 + i * 7, radius: 0.5);
                }
                Shape(s, 9.15, 6.1, 4.0, 0.02, fill: Accent, alpha: 35);
                break;
            default: // a field of dots with a rising trend traced through it
                for (var c = 0; c < TrendRows.Length; c++)
                    for (var r = 0; r < 7; r++)
                        Shape(s, 9.2 + c * 0.38 - 0.03, 1.4 + r * 0.7 - 0.03, 0.06, 0.06, "ellipse", fill: Accent, alpha: 22);
                var pts = TrendRows.Select((v, c) => (9.2 + c * 0.38, 1.4 + v * 0.7)).ToArray();
                Freeform(s, pts, Accent, 2, 85);
                foreach (var (x, y) in pts) Shape(s, x - 0.07, y - 0.07, 0.14, 0.14, "ellipse", fill: Accent);
                Shape(s, pts[^1].Item1 - 0.15, pts[^1].Item2 - 0.15, 0.3, 0.3, "ellipse", fill: "FFFFFF", alpha: 90);
                break;
        }
    }

    /// <summary>an open line through points (inches), as an editable freeform shape</summary>
    private static void Freeform(Slide s, IList<(double X, double Y)> pts, string color, double widthPt, int alpha = 100)
    {
        double x0 = pts.Min(p => p.X), y0 = pts.Min(p => p.Y), x1 = pts.Max(p => p.X), y1 = pts.Max(p => p.Y);
        long w = Math.Max(1, E(x1 - x0)), h = Math.Max(1, E(y1 - y0));
        var path = new StringBuilder();
        for (var i = 0; i < pts.Count; i++)
            path.Append(i == 0 ? "<a:moveTo>" : "<a:lnTo>").Append($"<a:pt x=\"{E(pts[i].X - x0)}\" y=\"{E(pts[i].Y - y0)}\"/>").Append(i == 0 ? "</a:moveTo>" : "</a:lnTo>");
        var id = s.Id++;
        s.Xml.Append($"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Line {id}\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"{E(x0)}\" y=\"{E(y0)}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm>");
        s.Xml.Append($"<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/><a:pathLst><a:path w=\"{w}\" h=\"{h}\">{path}</a:path></a:pathLst></a:custGeom>");
        s.Xml.Append($"<a:noFill/><a:ln w=\"{(long)(widthPt * 12700)}\" cap=\"rnd\">{Fill(color, alpha)}<a:round/></a:ln></p:spPr></p:sp>");
    }

    private static NotesMasterPart NotesMaster(PresentationPart pp, SlideMasterPart master)
    {
        if (pp.NotesMasterPart != null) return pp.NotesMasterPart;
        var nm = pp.AddNewPart<NotesMasterPart>();
        nm.NotesMaster = new P.NotesMaster(
            "<p:notesMaster xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\">" +
            "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>" +
            "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\" idx=\"2\"/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"381000\" y=\"685800\"/><a:ext cx=\"6096000\" cy=\"3429000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:sp>" +
            "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Notes\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" sz=\"quarter\" idx=\"3\"/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"685800\" y=\"4343400\"/><a:ext cx=\"5486400\" cy=\"4114800\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:endParaRPr lang=\"en-US\"/></a:p></p:txBody></p:sp>" +
            "</p:spTree></p:cSld><p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/></p:notesMaster>");
        var theme = nm.AddNewPart<ThemePart>();
        theme.Theme = (A.Theme)master.ThemePart!.Theme.CloneNode(true);
        pp.Presentation.NotesMasterIdList = new P.NotesMasterIdList(new P.NotesMasterId { Id = pp.GetIdOfPart(nm) });
        return nm;
    }

    private static void Notes(SlidePart slide, NotesMasterPart master, string text)
    {
        var ns = slide.AddNewPart<NotesSlidePart>();
        ns.NotesSlide = new P.NotesSlide(
            "<p:notes xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\">" +
            "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>" +
            "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>" +
            "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Notes\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/>" +
            "<p:txBody><a:bodyPr/><a:lstStyle/>" +
            string.Concat(text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => $"<a:p><a:r><a:rPr lang=\"en-US\" dirty=\"0\"/><a:t>{X(line.Trim())}</a:t></a:r></a:p>")) +
            "</p:txBody></p:sp>" +
            "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>");
        ns.AddPart(master);
        ns.AddPart(slide);
    }

    // ---------------------------------------------------------------- Word

    /// <param name="plain">just the content (a Google Doc made on request): no meta line, summary heading or sources</param>
    public static byte[] Docx(WorkDoc d, bool plain = false)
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
            var drawings = 100;

            W.Paragraph P(string? style, string? text = null, bool cite = true)
            {
                var p = new W.Paragraph();
                if (style != null) p.Append(new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }));
                if (text != null) foreach (var r in WRuns(text, cite)) p.Append(r);
                return p;
            }

            body.Append(P("Title", d.Title, false));
            if (!string.IsNullOrWhiteSpace(d.Subtitle)) body.Append(P("Subtitle", d.Subtitle, false));
            var meta = plain ? "" : $"{d.Date} · Prepared with PulseIQ" + (d.Researched.Count > 0 ? " · Researched: " + string.Join(", ", d.Researched) : "");
            var mp = P(null);
            mp.Append(new W.Run(new W.RunProperties(new W.Color { Val = Muted }, new W.FontSize { Val = "18" }), new W.Text(meta) { Space = SpaceProcessingModeValues.Preserve }));
            if (!plain) body.Append(mp);

            if (!string.IsNullOrWhiteSpace(d.Summary))
            {
                body.Append(P("Heading1", "Executive summary", false));
                foreach (var para in d.Summary.Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)) body.Append(P(null, para.Trim()));
            }

            foreach (var sec in d.Sections)
            {
                if (!string.IsNullOrWhiteSpace(sec.Heading)) body.Append(P("Heading1", sec.Heading, false));
                Markdown(body, sec.Markdown, P);
                foreach (var v in sec.Visuals) Visual(main, body, v, P, ref drawings);
            }

            if (d.Sources.Count > 0)
            {
                body.Append(P("Heading1", "Sources", false));
                foreach (var s in d.Sources)
                {
                    var p = P(null);
                    p.Append(new W.Run(new W.RunProperties(new W.Bold(), new W.Color { Val = Primary }), new W.Text($"[{s.N}] ") { Space = SpaceProcessingModeValues.Preserve }));
                    p.Append(new W.Run(new W.RunProperties(new W.Bold()), new W.Text((s.Site ?? "") + ", ") { Space = SpaceProcessingModeValues.Preserve }));
                    if (!string.IsNullOrWhiteSpace(s.Url) && Uri.TryCreate(s.Url, UriKind.Absolute, out var u))
                    {
                        var rel = main.AddHyperlinkRelationship(u, true);
                        p.Append(new W.Hyperlink(new W.Run(new W.RunProperties(new W.Color { Val = Primary }, new W.Underline { Val = W.UnderlineValues.Single }), new W.Text(s.Title))) { Id = rel.Id });
                    }
                    else p.Append(new W.Run(new W.Text(s.Title)));
                    p.ParagraphProperties ??= new W.ParagraphProperties();
                    p.ParagraphProperties.Append(new W.SpacingBetweenLines { After = "80" });
                    body.Append(p);
                }
            }
            if (sect != null) body.Append(sect);
            main.Document.Save();
            doc.PackageProperties.Title = d.Title;
            doc.PackageProperties.Creator = "PulseIQ";
        }
        return WorkIqPolisher.PolishDocx(ms.ToArray(), WorkIqPolisher.Report.Name, d.Title, headings: "000000");
    }

    /// <summary>"**bold** text *italic* [3]" → runs; citations as small raised numbers</summary>
    private static IEnumerable<W.Run> WRuns(string text, bool cite = true)
    {
        text = Regex.Replace(text, @"\](\s*)\[(?=\d{1,2}\])", "],[");
        foreach (var part in Regex.Split(text, @"(\*\*[^*]+\*\*|\*[^*\s][^*]*\*|\[\d{1,2}\],?)"))
        {
            if (part.Length == 0) continue;
            var rp = new W.RunProperties();
            var t = part;
            if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4) { rp.Append(new W.Bold()); t = part[2..^2]; }
            else if (part.StartsWith("*") && part.EndsWith("*") && part.Length > 2) { rp.Append(new W.Italic()); t = part[1..^1]; }
            else if (Regex.IsMatch(part, @"^\[\d{1,2}\],?$"))
            {
                if (!cite) continue;
                rp.Append(new W.Color { Val = Primary }, new W.VerticalTextAlignment { Val = W.VerticalPositionValues.Superscript });
                t = part.EndsWith(",") ? part.TrimEnd(',').Trim('[', ']') + "," : part.Trim('[', ']');
            }
            yield return new W.Run(rp, new W.Text(t) { Space = SpaceProcessingModeValues.Preserve });
        }
    }

    private static void Markdown(W.Body body, string md, Func<string?, string?, bool, W.Paragraph> P)
    {
        var lines = (md ?? "").Replace("\r", "").Split('\n');
        var para = new List<string>();
        void Flush()
        {
            if (para.Count == 0) return;
            body.Append(P(null, string.Join(" ", para), true));
            para.Clear();
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i].TrimEnd();
            var tl = l.TrimStart();
            if (tl.Length == 0) { Flush(); continue; }
            if (tl.StartsWith("|"))
            {
                Flush();
                var rows = new List<List<string>>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith("|"))
                {
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToList();
                    if (!cells.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$"))) rows.Add(cells);
                    i++;
                }
                i--;
                body.Append(Table(rows));
                body.Append(new W.Paragraph());
                continue;
            }
            var h = Regex.Match(tl, @"^(#{1,4})\s+(.*)$");
            if (h.Success) { Flush(); body.Append(P(h.Groups[1].Value.Length <= 2 ? "Heading2" : "Heading3", h.Groups[2].Value.Trim(), false)); continue; }
            var b = Regex.Match(tl, @"^[-*•]\s+(.*)$");
            if (b.Success) { Flush(); body.Append(P("ListBullet", b.Groups[1].Value, true)); continue; }
            var n = Regex.Match(tl, @"^\d+[.)]\s+(.*)$");
            if (n.Success) { Flush(); body.Append(P("ListNumber", n.Groups[1].Value, true)); continue; }
            para.Add(tl);
        }
        Flush();
    }

    private static W.Table Table(List<List<string>> rows)
    {
        var cols = rows.Count == 0 ? 1 : rows.Max(r => r.Count);
        var t = new W.Table(new W.TableProperties(
            new W.TableStyle { Val = "TableGrid" },
            new W.TableWidth { Type = W.TableWidthUnitValues.Pct, Width = "5000" },
            new W.TableBorders(
                new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = "D9D9D9" },
                new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = "D9D9D9" },
                new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = "D9D9D9" },
                new W.LeftBorder { Val = W.BorderValues.Nil }, new W.RightBorder { Val = W.BorderValues.Nil },
                new W.InsideVerticalBorder { Val = W.BorderValues.Nil })));
        // columns sized by what they hold: labels get room, numbers stay narrow (equal widths wrapped labels a syllable a line)
        var weight = Enumerable.Range(0, cols).Select(c =>
        {
            var cells = rows.Skip(1).Select(r => c < r.Count ? r[c] ?? "" : "").ToList();
            var longest = Math.Max(cells.Count == 0 ? 0 : cells.Max(x => x.Length), (rows.Count > 0 && c < rows[0].Count ? rows[0][c]?.Length ?? 0 : 0) * 0.7);
            return Math.Clamp(longest, 6, 40);
        }).ToList();
        var widths = weight.Select(w => (int)Math.Round(9000 * w / weight.Sum())).ToList();
        var grid = new W.TableGrid();
        for (var c = 0; c < cols; c++) grid.Append(new W.GridColumn { Width = widths[c].ToString() });
        t.Append(grid);
        for (var r = 0; r < rows.Count; r++)
        {
            var tr = new W.TableRow();
            if (r == 0) tr.Append(new W.TableRowProperties(new W.TableHeader()));
            for (var c = 0; c < cols; c++)
            {
                var text = c < rows[r].Count ? rows[r][c] : "";
                var p = new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { Before = "40", After = "40" }));
                foreach (var run in WRuns(text))
                {
                    if (r == 0) { run.RunProperties ??= new W.RunProperties(); run.RunProperties.Append(new W.Bold(), new W.Color { Val = "FFFFFF" }); }
                    p.Append(run);
                }
                var tcp = new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = widths[c].ToString() });
                if (r == 0) tcp.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = Primary, Color = "auto" });
                else if (r % 2 == 0) tcp.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = Panel, Color = "auto" });
                tr.Append(new W.TableCell(tcp, p));
            }
            t.Append(tr);
        }
        return t;
    }
}
