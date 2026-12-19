using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Import;

/// <summary>
/// A small Markdown to HTML converter for imported files: headings, paragraphs, bullet / numbered / nested lists, tables,
/// fenced code, block quotes, rules, links, images, bold, italic, strike-through and inline code. Raw HTML blocks pass
/// through untouched: the import's one sanitizer decides what survives, so nothing here is trusted.
/// </summary>
public static class ImportMarkdown
{
    public static string ToHtml(string markdown)
    {
        var lines = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder();
        Blocks(lines, 0, lines.Length, sb);
        return sb.ToString();
    }

    private static readonly Regex Heading = new(@"^ {0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
    private static readonly Regex Fence = new(@"^ {0,3}(```+|~~~+)\s*([\w+#.-]*)", RegexOptions.Compiled);
    private static readonly Regex Rule = new(@"^ {0,3}([-*_])( *\1){2,} *$", RegexOptions.Compiled);
    private static readonly Regex Bullet = new(@"^(\s*)([-*+])\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Numbered = new(@"^(\s*)(\d{1,9})[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TableSep = new(@"^\s*\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?\s*$", RegexOptions.Compiled);

    private static bool IsBlank(string l) => string.IsNullOrWhiteSpace(l);
    private static bool IsRawHtml(string l) => Regex.IsMatch(l, @"^\s{0,3}</?[a-zA-Z][\w:-]*(\s|/?>|$)");

    private static void Blocks(string[] lines, int from, int to, StringBuilder sb)
    {
        var i = from;
        while (i < to)
        {
            var line = lines[i];
            if (IsBlank(line)) { i++; continue; }
            var fence = Fence.Match(line);
            if (fence.Success)
            {
                var marker = fence.Groups[1].Value;
                var code = new StringBuilder();
                i++;
                while (i < to && !lines[i].TrimStart().StartsWith(marker[0].ToString() + marker[0] + marker[0])) { code.Append(lines[i]).Append('\n'); i++; }
                i++; // closing fence
                var lang = fence.Groups[2].Value;
                sb.Append("<pre><code").Append(lang.Length > 0 ? $" class=\"language-{WebUtility.HtmlEncode(lang)}\"" : "").Append('>').Append(WebUtility.HtmlEncode(code.ToString())).Append("</code></pre>");
                continue;
            }
            var h = Heading.Match(line);
            if (h.Success) { var n = h.Groups[1].Length; sb.Append($"<h{n}>").Append(Inline(h.Groups[2].Value)).Append($"</h{n}>"); i++; continue; }
            if (Rule.IsMatch(line)) { sb.Append("<hr>"); i++; continue; }
            if (IsRawHtml(line))
            {
                while (i < to && !IsBlank(lines[i])) { sb.Append(lines[i]).Append('\n'); i++; }
                continue;
            }
            if (line.TrimStart().StartsWith('>'))
            {
                var inner = new List<string>();
                while (i < to && lines[i].TrimStart().StartsWith('>')) { inner.Add(Regex.Replace(lines[i], @"^\s*>\s?", "")); i++; }
                var arr = inner.ToArray();
                sb.Append("<blockquote>"); Blocks(arr, 0, arr.Length, sb); sb.Append("</blockquote>");
                continue;
            }
            if (line.Contains('|') && i + 1 < to && TableSep.IsMatch(lines[i + 1]) && lines[i + 1].Contains('-'))
            {
                var head = Cells(line);
                sb.Append("<table><thead><tr>");
                foreach (var c in head) sb.Append("<th>").Append(Inline(c)).Append("</th>");
                sb.Append("</tr></thead><tbody>");
                i += 2;
                while (i < to && !IsBlank(lines[i]) && lines[i].Contains('|'))
                {
                    sb.Append("<tr>");
                    foreach (var c in Cells(lines[i])) sb.Append("<td>").Append(Inline(c)).Append("</td>");
                    sb.Append("</tr>"); i++;
                }
                sb.Append("</tbody></table>");
                continue;
            }
            if (Bullet.IsMatch(line) || Numbered.IsMatch(line)) { i = List(lines, i, to, sb); continue; }
            // paragraph: until a blank line or the start of another block
            var para = new List<string>();
            while (i < to && !IsBlank(lines[i]) && !(para.Count > 0 && (Heading.IsMatch(lines[i]) || Fence.IsMatch(lines[i]) || Bullet.IsMatch(lines[i]) || Numbered.IsMatch(lines[i]) || Rule.IsMatch(lines[i]))))
            { para.Add(lines[i].Trim()); i++; }
            sb.Append("<p>").Append(Inline(string.Join(" ", para))).Append("</p>");
        }
    }

    private static List<string> Cells(string row)
    {
        var t = row.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|')) t = t[..^1];
        return t.Split('|').Select(c => c.Trim()).ToList();
    }

    private static int Indent(string l) => l.Length - l.TrimStart().Length;

    /// <summary>A list starting at line i (nesting by indentation); returns the next line.</summary>
    private static int List(string[] lines, int i, int to, StringBuilder sb)
    {
        var first = Bullet.Match(lines[i]);
        var ordered = !first.Success;
        var baseIndent = Indent(lines[i]);
        sb.Append(ordered ? "<ol>" : "<ul>");
        while (i < to)
        {
            var b = Bullet.Match(lines[i]); var nmatch = Numbered.Match(lines[i]);
            var m = b.Success ? b : nmatch;
            if (!m.Success || Indent(lines[i]) != baseIndent || (b.Success == ordered)) break;
            sb.Append("<li>").Append(Inline(m.Groups[3].Value));
            i++;
            // deeper lines belong to this item (a nested list)
            var start = i;
            while (i < to && !IsBlank(lines[i]) && Indent(lines[i]) > baseIndent) i++;
            if (i > start)
            {
                var inner = new StringBuilder();
                var sub = lines[start..i];
                Blocks(sub, 0, sub.Length, inner);
                sb.Append(inner);
            }
            sb.Append("</li>");
            if (i < to && IsBlank(lines[i]) && i + 1 < to && (Bullet.IsMatch(lines[i + 1]) || Numbered.IsMatch(lines[i + 1])) && Indent(lines[i + 1]) == baseIndent) i++;
        }
        sb.Append(ordered ? "</ol>" : "</ul>");
        return i;
    }

    private static string Inline(string text)
    {
        // protect code spans first
        var codes = new List<string>();
        var s = Regex.Replace(text, @"(`+)(.+?)\1", m => { codes.Add(WebUtility.HtmlEncode(m.Groups[2].Value.Trim())); return $"\u0001{codes.Count - 1}\u0002"; });
        s = WebUtility.HtmlEncode(s);
        s = Regex.Replace(s, @"!\[([^\]]*)\]\(([^)\s]+)(?:\s+&quot;([^&]*)&quot;)?\)", m => $"<img src=\"{m.Groups[2].Value}\" alt=\"{m.Groups[1].Value}\">");
        s = Regex.Replace(s, @"\[([^\]]+)\]\(([^)\s]+)(?:\s+&quot;[^&]*&quot;)?\)", m => $"<a href=\"{m.Groups[2].Value}\">{m.Groups[1].Value}</a>");
        s = Regex.Replace(s, @"\*\*(.+?)\*\*|__(.+?)__", m => $"<strong>{m.Groups[1].Value}{m.Groups[2].Value}</strong>");
        s = Regex.Replace(s, @"(?<![*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])|(?<![_\w])_(?!\s)(.+?)(?<!\s)_(?![_\w])", m => $"<em>{m.Groups[1].Value}{m.Groups[2].Value}</em>");
        s = Regex.Replace(s, @"~~(.+?)~~", "<s>$1</s>");
        return Regex.Replace(s, "\u0001(\\d+)\u0002", m => $"<code>{codes[int.Parse(m.Groups[1].Value)]}</code>");
    }
}
