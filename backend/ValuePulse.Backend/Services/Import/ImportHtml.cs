using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace ValuePulse.Backend.API.Services.Import;

/// <summary>What the import's cleaning removed, counted per kind (shown in the preview before anything exists).</summary>
public sealed class CleanCounts
{
    public Dictionary<string, int> Items { get; } = new();
    public void Add(string kind, int n = 1) => Items[kind] = Items.GetValueOrDefault(kind) + n;
    public void Merge(CleanCounts o) { foreach (var (k, v) in o.Items) Add(k, v); }
}

public sealed record UnresolvedRef(string From, string Target, string Kind);

/// <summary>How an imported page's links and images find their targets.</summary>
public interface IImportResolver
{
    /// <summary>Page index for a link target relative to the page at <paramref name="fromPath"/>, or null.</summary>
    int? PageFor(string fromPath, string href);
    /// <summary>A data: address for an image in the zip, or null (missing, wrong type or too large; the reason goes to <paramref name="why"/>).</summary>
    string? ImageFor(string fromPath, string src, out string? why);
}

/// <summary>
/// The one cleaning path for imported HTML (Markdown is converted to HTML first). The parse step only rewrites links and
/// images and drops active content so its text does not survive; the allow-list sanitizer after it decides what stays.
/// </summary>
public static class ImportHtml
{
    public const int MaxPageHtml = 1_000_000;
    /// <summary>Elements nest at most this deep inside the body; deeper content is kept as its plain text, so serialising and sanitising (both recursive) cannot exhaust the stack.</summary>
    public const int MaxDepth = 64;
    /// <summary>
    /// A source whose tags nest deeper than this is not handed to the HTML parser at all: the parser's scope checks walk the
    /// open-element stack for every tag, so a file of 100,000 nested tags takes minutes. Such a file is kept as plain text.
    /// </summary>
    public const int MaxSourceDepth = 256;
    private static readonly HashSet<string> NoDepth = new(StringComparer.OrdinalIgnoreCase)
    {
        // void elements, and elements the parser closes on its own when a sibling starts, so a well-formed page never looks deep
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "param",
        "p", "li", "dt", "dd", "td", "th", "tr", "thead", "tbody", "tfoot", "option", "optgroup", "rb", "rt", "rp", "colgroup",
    };
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly string[] Allowed =
    {
        "h1", "h2", "h3", "h4", "h5", "h6", "p", "br", "hr", "ul", "ol", "li", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption",
        "pre", "code", "a", "img", "blockquote", "strong", "b", "em", "i", "u", "s", "del", "sup", "sub", "div", "span",
    };
    private static readonly Regex DataImage = new(@"^data:image/(png|jpeg|jpg|gif|webp);base64,[A-Za-z0-9+/=\s]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] Dropped = { "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "noscript", "template", "svg", "math", "link", "meta", "base" };
    private static readonly string[] FormParts = { "input", "button", "select", "textarea", "option", "optgroup", "datalist", "fieldset" };

    private static string Kind(string tag) => tag switch
    {
        "script" => "scripts", "style" => "styleBlocks", "iframe" or "frame" or "frameset" or "object" or "embed" or "applet" => "embeddedFrames",
        "form" or "input" or "button" or "select" or "textarea" or "option" or "optgroup" or "datalist" or "fieldset" => "forms",
        "link" or "meta" or "base" => "remoteLoads", _ => "otherTags",
    };

    public sealed record Cleaned(string Title, string Html, List<UnresolvedRef> Unresolved, int ImagesStored, List<string> Notes);

    /// <summary>Cleans one document. <paramref name="path"/> is its place in the zip, used to find relative links and images.</summary>
    public static Cleaned Clean(string html, string path, IImportResolver resolver, CleanCounts counts)
    {
        html ??= "";
        var notes = new List<string>();
        if (SourceDepth(html) > MaxSourceDepth)
        {
            counts.Add("deepNesting");
            return new Cleaned("", PlainText(html), new List<UnresolvedRef>(),  0,
                new List<string> { $"Its tags nest more than {MaxSourceDepth} levels deep, so it was imported as plain text without formatting, links or images." });
        }
        var doc = new HtmlParser().ParseDocument(html);
        // before anything else walks the tree: flatten whatever nests too deep (head and body both)
        if (doc.DocumentElement is { } root && FlattenDeep(root) is var flat and > 0)
        {
            counts.Add("deepNesting", flat);
            notes.Add($"Content nested more than {MaxDepth} levels deep was kept as plain text.");
        }
        var title = doc.QuerySelector("head > title")?.TextContent?.Trim() ?? "";
        var unresolved = new List<UnresolvedRef>();
        var images = 0;

        // active content goes first, with its text: a script's source must not turn into page text
        foreach (var tag in Dropped.Concat(new[] { "form" }).Concat(FormParts))
            foreach (var el in doc.QuerySelectorAll(tag).ToList())
            {
                counts.Add(Kind(tag));
                if (tag == "form") el.Replace(el.ChildNodes.ToArray()); else el.Remove();
            }

        var body = doc.Body ?? doc.CreateElement("body");
        foreach (var img in body.QuerySelectorAll("img").ToList())
        {
            var src = (img.GetAttribute("src") ?? "").Trim();
            var alt = img.GetAttribute("alt") ?? "";
            string? replacement = null;
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                if (DataImage.IsMatch(src) && src.Length <= ZipLimits.Default.MaxImageBytes * 4 / 3 + 64) { images++; continue; }
                counts.Add("dataUrls"); replacement = alt;
            }
            else if (Regex.IsMatch(src, @"^(https?:)?//", RegexOptions.IgnoreCase))
            {
                counts.Add("remoteImages");
                var a = doc.CreateElement("a");
                a.SetAttribute("href", src.StartsWith("//") ? "https:" + src : src);
                a.TextContent = alt.Length > 0 ? alt : src;
                img.Replace(a);
                continue;
            }
            else if (Regex.IsMatch(src, @"^[a-zA-Z][a-zA-Z0-9+.-]*:")) { counts.Add("javascriptLinks"); replacement = alt; }
            else
            {
                var data = resolver.ImageFor(path, src, out var why);
                if (data != null) { img.SetAttribute("src", data); images++; continue; }
                unresolved.Add(new UnresolvedRef(path, src, "image"));
                notes.Add($"Image {src}: {why ?? "not found in the zip"}");
                replacement = alt.Length > 0 ? alt : $"[image: {System.IO.Path.GetFileName(src)}]";
            }
            img.Replace(doc.CreateTextNode(replacement ?? ""));
        }

        foreach (var a in body.QuerySelectorAll("a[href]").ToList())
        {
            var href = (a.GetAttribute("href") ?? "").Trim();
            if (href.Length == 0 || href.StartsWith('#')) continue;
            if (Regex.IsMatch(href, @"^[a-zA-Z][a-zA-Z0-9+.-]*:") || href.StartsWith("//")) continue; // http(s), mailto kept; others removed by the sanitizer and counted
            var page = resolver.PageFor(path, href);
            if (page != null) { a.SetAttribute("href", $"#vpimp-{page}"); continue; }
            unresolved.Add(new UnresolvedRef(path, href, "link"));
            a.Replace(a.ChildNodes.ToArray()); // stays as text
        }

        // a leading <h1> is the page's title
        if (title.Length == 0 && body.QuerySelector("h1") is { } h1) title = h1.TextContent.Trim();
        var cleanedHtml = Sanitize(body.InnerHtml, counts);
        return new Cleaned(title, cleanedHtml, unresolved, images, notes);
    }

    /// <summary>A cheap, linear estimate of how deep the tags of a source nest (never parses it).</summary>
    public static int SourceDepth(string html)
    {
        int depth = 0, max = 0, i = 0, n = html.Length;
        while (i < n)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0 || lt + 1 >= n) break;
            if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                if (end < 0) break;
                i = end + 3; continue;
            }
            var closing = html[lt + 1] == '/';
            var start = lt + (closing ? 2 : 1);
            if (start >= n || !char.IsAsciiLetter(html[start])) { i = lt + 1; continue; }
            var j = start;
            while (j < n && (char.IsAsciiLetterOrDigit(html[j]) || html[j] is '-' or ':')) j++;
            var name = html[start..j];
            var gt = html.IndexOf('>', j);
            if (gt < 0) break;
            if (closing) { if (!NoDepth.Contains(name)) depth = Math.Max(0, depth - 1); }
            else if (!NoDepth.Contains(name) && html[gt - 1] != '/') { depth++; if (depth > max) max = depth; }
            i = gt + 1;
        }
        return max;
    }

    /// <summary>The text of a source without parsing it: active blocks and their content dropped, tags removed, the rest encoded.</summary>
    private static string PlainText(string html)
    {
        try
        {
            var t = Regex.Replace(html, @"<(script|style|noscript|template|iframe|object|svg|math)\b.*?</\1\s*>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout);
            t = Regex.Replace(t, @"<!--.*?-->", " ", RegexOptions.Singleline, RegexTimeout);
            t = Regex.Replace(t, @"<[^>]*>", " ", RegexOptions.None, RegexTimeout);
            t = Regex.Replace(System.Net.WebUtility.HtmlDecode(t), @"\s+", " ", RegexOptions.None, RegexTimeout).Trim();
            if (t.Length > MaxPageHtml / 2) t = t[..(MaxPageHtml / 2)];
            return t.Length == 0 ? "<p></p>" : "<p>" + System.Net.WebUtility.HtmlEncode(t) + "</p>";
        }
        catch (RegexMatchTimeoutException) { return "<p></p>"; }
    }

    /// <summary>Replaces every element deeper than MaxDepth with a text node of its text. Iterative: no recursion over the tree. Returns how many were replaced.</summary>
    private static int FlattenDeep(IElement root)
    {
        var deep = new List<IElement>();
        var stack = new Stack<(IElement El, int Depth)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (el, depth) = stack.Pop();
            if (depth > MaxDepth) { deep.Add(el); continue; } // its children go with it
            foreach (var child in el.Children) stack.Push((child, depth + 1));
        }
        foreach (var el in deep)
        {
            var text = new System.Text.StringBuilder();
            var nodes = new Stack<INode>();
            nodes.Push(el);
            while (nodes.Count > 0)
            {
                var n = nodes.Pop();
                if (n is IText t) { text.Append(t.Data); continue; }
                if (n is IElement e && e.LocalName is "script" or "style" or "noscript" or "template") continue; // active content's source never becomes text
                for (var k = n.ChildNodes.Length - 1; k >= 0; k--) nodes.Push(n.ChildNodes[k]);
            }
            el.Replace(el.Owner!.CreateTextNode(text.ToString()));
        }
        return deep.Count;
    }

    /// <summary>The allow-list pass (also the backstop for anything the parse step missed). Counts what it removes.</summary>
    public static string Sanitize(string html, CleanCounts counts)
    {
        var s = new HtmlSanitizer { KeepChildNodes = true };
        s.AllowedTags.Clear(); foreach (var t in Allowed) s.AllowedTags.Add(t);
        s.AllowedAttributes.Clear(); foreach (var a in new[] { "href", "src", "alt", "title", "colspan", "rowspan", "class" }) s.AllowedAttributes.Add(a);
        s.AllowedSchemes.Clear(); foreach (var a in new[] { "http", "https", "mailto", "data" }) s.AllowedSchemes.Add(a);
        s.AllowedCssProperties.Clear(); s.AllowedAtRules.Clear();
        s.AllowedClasses.Clear();
        s.RemovingTag += (_, e) =>
        {
            var name = e.Tag.LocalName;
            counts.Add(Kind(name));
        };
        s.RemovingAttribute += (_, e) =>
        {
            var name = e.Attribute.Name.ToLowerInvariant();
            if (name.StartsWith("on")) counts.Add("eventHandlers");
            else if (name == "style") counts.Add("styleAttributes");
            else if (e.Reason == RemoveReason.NotAllowedUrlValue)
                counts.Add(e.Attribute.Value.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "dataUrls" : "javascriptLinks");
            else if (name is "srcset" or "background" or "poster" or "action" or "formaction") counts.Add("remoteLoads");
        };
        s.FilterUrl += (_, e) =>
        {
            if (!e.OriginalUrl.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            if (e.Tag.LocalName == "img" && DataImage.IsMatch(e.OriginalUrl.Trim())) return;
            counts.Add("dataUrls");
            e.SanitizedUrl = null;
        };
        // the sanitizer only sees what is left once the parse step has removed active content, but a hand-written or
        // Markdown-made document can still carry script text inside an allowed tag's attribute value; those are dropped above
        var cleaned = s.Sanitize(html ?? "");
        return cleaned;
    }
}
