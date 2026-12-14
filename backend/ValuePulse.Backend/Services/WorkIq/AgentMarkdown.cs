using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// The markdown agents write with: headings, paragraphs, lists, bold, italic, links, tables and code blocks. Nothing is
/// interpreted as HTML (raw tags stay visible text) and only http, https, mailto and in-app links are kept.
/// </summary>
public static class AgentMarkdown
{
    public enum Kind { Heading, Paragraph, Bullet, Number, Table, Code }

    public sealed record Block(Kind Kind, string Text = "", int Level = 0, List<List<string>>? Rows = null);

    public sealed record Span(string Text, bool Bold = false, bool Italic = false, bool Code = false, string? Href = null);

    private static readonly Regex InlineRx = new(
        @"`(?<code>[^`]+)`|\[(?<label>[^\]]*)\]\((?<href>(?:[^()\s]|\([^()\s]*\))*)\)|\*\*(?<bold>.+?)\*\*|\*(?<em>[^*\s](?:[^*]*[^*\s])?)\*|(?<![\w])_(?<em2>[^_\s](?:[^_]*[^_\s])?)_(?![\w])",
        RegexOptions.Compiled);

    private static readonly Regex HeadingRx = new(@"^(#{1,6})\s+(.*?)\s*#*$", RegexOptions.Compiled);
    private static readonly Regex BulletRx = new(@"^[-*+•]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex NumberRx = new(@"^\d{1,9}[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex DividerCellRx = new(@"^:?-+:?$", RegexOptions.Compiled);
    // characters XML (and so .docx / .pptx) can't hold
    private static readonly Regex ControlRx = new(@"[\x00-\x08\x0B\x0C\x0E-\x1F￾￿]", RegexOptions.Compiled);

    public static string Normalize(string? markdown) => ControlRx.Replace((markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), "");

    public static bool SafeHref(string href) =>
        href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
        || (href.StartsWith('/') && !href.StartsWith("//") && !href.Contains('\\'));

    /// <summary>The parts of a deck: a line that is only "---" (outside a code block) starts a new slide.</summary>
    public static List<string> SplitSlides(string markdown)
    {
        var parts = new List<string>();
        var part = new StringBuilder();
        var fenced = false;
        foreach (var line in Normalize(markdown).Split('\n'))
        {
            if (line.TrimStart().StartsWith("```")) fenced = !fenced;
            if (!fenced && line.Trim() == "---") { parts.Add(part.ToString()); part.Clear(); }
            else part.Append(line).Append('\n');
        }
        parts.Add(part.ToString());
        // a leading or closing "---" is punctuation, not an empty slide
        if (parts.Count > 1 && string.IsNullOrWhiteSpace(parts[0])) parts.RemoveAt(0);
        if (parts.Count > 1 && string.IsNullOrWhiteSpace(parts[^1])) parts.RemoveAt(parts.Count - 1);
        return parts;
    }

    public static List<Block> Parse(string markdown)
    {
        var blocks = new List<Block>();
        var lines = Normalize(markdown).Split('\n');
        var para = new List<string>();
        void Flush()
        {
            if (para.Count == 0) return;
            blocks.Add(new Block(Kind.Paragraph, string.Join(" ", para)));
            para.Clear();
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith("```"))
            {
                Flush();
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```"); i++) code.Add(lines[i]);
                blocks.Add(new Block(Kind.Code, string.Join("\n", code)));
                continue;
            }
            if (line.Length == 0 || line is "---" or "***") { Flush(); continue; }
            if (line.StartsWith('|'))
            {
                Flush();
                var rows = new List<List<string>>();
                for (; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
                {
                    var row = lines[i].Trim();
                    row = row[1..];
                    if (row.EndsWith('|') && !row.EndsWith("\\|")) row = row[..^1];
                    var cells = Regex.Split(row, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToList();
                    if (!cells.All(c => DividerCellRx.IsMatch(c))) rows.Add(cells);
                }
                i--;
                if (rows.Count > 0) blocks.Add(new Block(Kind.Table, Rows: rows));
                continue;
            }
            var m = HeadingRx.Match(line);
            if (m.Success) { Flush(); blocks.Add(new Block(Kind.Heading, m.Groups[2].Value, m.Groups[1].Length)); continue; }
            m = BulletRx.Match(line);
            if (m.Success) { Flush(); blocks.Add(new Block(Kind.Bullet, m.Groups[1].Value)); continue; }
            m = NumberRx.Match(line);
            if (m.Success) { Flush(); blocks.Add(new Block(Kind.Number, m.Groups[1].Value)); continue; }
            para.Add(line);
        }
        Flush();
        return blocks;
    }

    public static List<Span> Inline(string text, bool bold = false, bool italic = false)
    {
        var spans = new List<Span>();
        var at = 0;
        foreach (Match m in InlineRx.Matches(text))
        {
            if (m.Index > at) spans.Add(new Span(text[at..m.Index], bold, italic));
            at = m.Index + m.Length;
            if (m.Groups["code"].Success) spans.Add(new Span(m.Groups["code"].Value, bold, italic, Code: true));
            else if (m.Groups["label"].Success)
            {
                var href = m.Groups["href"].Value;
                var label = m.Groups["label"].Value.Length > 0 ? m.Groups["label"].Value : href;
                spans.Add(new Span(label, bold, italic, Href: SafeHref(href) ? href : null));
            }
            else if (m.Groups["bold"].Success) spans.AddRange(Inline(m.Groups["bold"].Value, true, italic));
            else spans.AddRange(Inline(m.Groups["em"].Success ? m.Groups["em"].Value : m.Groups["em2"].Value, bold, true));
        }
        if (at < text.Length) spans.Add(new Span(text[at..], bold, italic));
        return spans;
    }

    // ---- wiki page HTML ----

    private static string E(string s) => WebUtility.HtmlEncode(s);

    private static string InlineHtml(string text) => string.Concat(Inline(text).Select(s =>
    {
        var h = E(s.Text);
        if (s.Code) h = $"<code>{h}</code>";
        if (s.Italic) h = $"<em>{h}</em>";
        if (s.Bold) h = $"<strong>{h}</strong>";
        return s.Href == null ? h : $"<a href=\"{E(s.Href)}\">{h}</a>";
    }));

    public static string Html(string markdown)
    {
        var html = new StringBuilder();
        var blocks = Parse(markdown);
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            switch (b.Kind)
            {
                case Kind.Heading:
                    var level = Math.Clamp(b.Level + 1, 2, 4); // the page title is the h1
                    html.Append($"<h{level}>{InlineHtml(b.Text)}</h{level}>");
                    break;
                case Kind.Paragraph: html.Append($"<p>{InlineHtml(b.Text)}</p>"); break;
                case Kind.Code: html.Append($"<pre><code>{E(b.Text)}</code></pre>"); break;
                case Kind.Bullet or Kind.Number:
                    var tag = b.Kind == Kind.Bullet ? "ul" : "ol";
                    html.Append($"<{tag}>");
                    for (; i < blocks.Count && blocks[i].Kind == b.Kind; i++) html.Append($"<li>{InlineHtml(blocks[i].Text)}</li>");
                    i--;
                    html.Append($"</{tag}>");
                    break;
                case Kind.Table:
                    html.Append("<table><tbody>");
                    for (var r = 0; r < b.Rows!.Count; r++)
                    {
                        var cell = r == 0 ? "th" : "td";
                        html.Append("<tr>" + string.Concat(b.Rows[r].Select(c => $"<{cell}>{InlineHtml(c)}</{cell}>")) + "</tr>");
                    }
                    html.Append("</tbody></table>");
                    break;
            }
        }
        return html.ToString();
    }
}
