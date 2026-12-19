using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>One stretch of text in a change: unchanged (eq), inserted (ins) or deleted (del).</summary>
public sealed record WikiDiffSegment(string Op, string Text);

/// <summary>Where an added block goes on a page that has moved on: the neighbours it had (nearest first) as the page was then.</summary>
public sealed record WikiAnchors(List<string> Prev, List<string> Next, bool AtStart, bool AtEnd);

/// <summary>One change between two versions: a block, list item, table row or data block that was added, removed or changed.</summary>
public sealed class WikiDiffChange
{
    public int Index { get; set; }
    /// <summary>added | removed | changed</summary>
    public string Kind { get; set; } = "changed";
    /// <summary>heading | paragraph | list item | table row | data block | list | table | quote | code | other</summary>
    public string Label { get; set; } = "";
    public string OriginalHtml { get; set; } = "";
    public string ProposedHtml { get; set; } = "";
    public WikiAnchors? Anchors { get; set; }
}

/// <summary>An entry of the comparison, in page order: a change (by index) or a run of unchanged sections.</summary>
public sealed record WikiDiffItem(string Type, int Count, int ChangeIndex);

public sealed class WikiDiffResult
{
    public List<WikiDiffChange> Changes { get; set; } = new();
    public List<WikiDiffItem> Items { get; set; } = new();
    public int Added => Changes.Count(c => c.Kind == "added");
    public int Removed => Changes.Count(c => c.Kind == "removed");
    public int Changed => Changes.Count(c => c.Kind == "changed");
}

/// <summary>
/// Compares two pages block by block (heading, paragraph, quote, data block; the items of a list and the rows of a table
/// one by one), then word by word inside a changed block. A data block is one unit, compared by its settings, never by
/// its numbers. Pure: no database, so the same two inputs always give the same answer.
/// </summary>
public static class WikiDiff
{
    public const int MaxChanges = 300;
    private const int MaxTokens = 3000;

    private sealed record Unit(string Html, string Tag, string Text);
    private sealed record Info(string Tag, bool Data, string Text);

    // ---------------------------------------------------------------- public

    public static WikiDiffResult Compare(string? oldHtml, string? newHtml)
    {
        var a = WikiMerge.Blocks(oldHtml); var b = WikiMerge.Blocks(newHtml);
        var ia = a.Select(Describe).ToList(); var ib = b.Select(Describe).ToList();
        var res = new WikiDiffResult();
        var oldOf = new string?[b.Count]; // the old html a new block corresponds to (equal or changed): an anchor alias
        // pass 1: line the blocks up: equal blocks, and the steps of each changed stretch, in page order
        var entries = new List<(string Kind, int A, int B)>();
        var ops = Align(a.Select(Canon).ToList(), b.Select(Canon).ToList());
        for (var k = 0; k < ops.Count;)
        {
            if (ops[k].Equal) { oldOf[ops[k].B] = a[ops[k].A]; entries.Add(("same", ops[k].A, ops[k].B)); k++; continue; }
            var d = new List<int>(); var ins = new List<int>();
            while (k < ops.Count && !ops[k].Equal) { if (ops[k].A >= 0) d.Add(ops[k].A); else ins.Add(ops[k].B); k++; }
            foreach (var s in Steps(d, ins, ia, ib)) { if (s.Kind == "changed") oldOf[s.B] = a[s.A]; entries.Add(s); }
        }
        // pass 2: the changes (an anchor needs every block's old twin, so these come last)
        var same = 0;
        void Same() { if (same > 0) { res.Items.Add(new WikiDiffItem("same", same, -1)); same = 0; } }
        void Emit(WikiDiffChange c) { Same(); c.Index = res.Changes.Count; res.Changes.Add(c); res.Items.Add(new WikiDiffItem("change", 1, c.Index)); }
        foreach (var (kind, ai, bi) in entries)
        {
            if (kind == "same") { same++; continue; }
            if (kind == "changed")
            {
                if (SubUnits(a[ai], b[bi], out var ua, out var ub)) { foreach (var c in CompareUnits(ua, ub)) Emit(c); }
                else Emit(new WikiDiffChange { Kind = "changed", Label = LabelOf(ib[bi]), OriginalHtml = a[ai], ProposedHtml = b[bi] });
            }
            else if (kind == "removed") Emit(new WikiDiffChange { Kind = "removed", Label = LabelOf(ia[ai]), OriginalHtml = a[ai] });
            else Emit(new WikiDiffChange { Kind = "added", Label = LabelOf(ib[bi]), ProposedHtml = b[bi], Anchors = AnchorsFor(b, oldOf, bi) });
        }
        Same();
        return res;
    }

    /// <summary>The words of a change for display: unchanged, inserted and deleted stretches, in reading order.</summary>
    public static List<WikiDiffSegment> Segments(WikiDiffChange c)
    {
        if (c.Kind == "added") return new() { new("ins", TextFor(c.ProposedHtml, c.Label)) };
        if (c.Kind == "removed") return new() { new("del", TextFor(c.OriginalHtml, c.Label)) };
        if (c.Label == "data block")
        {
            var o = DataSummary(c.OriginalHtml); var n = DataSummary(c.ProposedHtml);
            return o == n ? new() { new("eq", n) } : new() { new("del", o), new("ins", n) };
        }
        return Words(TextFor(c.OriginalHtml, c.Label), TextFor(c.ProposedHtml, c.Label));
    }

    /// <summary>The same words, with only the formatting changed (bold, a link and so on).</summary>
    public static bool FormatOnly(WikiDiffChange c) =>
        c.Kind == "changed" && c.Label != "data block" && c.OriginalHtml != c.ProposedHtml && TextFor(c.OriginalHtml, c.Label) == TextFor(c.ProposedHtml, c.Label);

    public static string Json(WikiAnchors? a) => a == null ? "" : JsonSerializer.Serialize(a);
    public static WikiAnchors? ParseAnchors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<WikiAnchors>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch (JsonException) { return null; }
    }

    /// <summary>The block (or list item, or table row) as an element, parsed in the context it needs.</summary>
    public static IElement? Root(string html)
    {
        var t = html.TrimStart();
        var tr = t.StartsWith("<tr", StringComparison.Ordinal); var li = t.StartsWith("<li", StringComparison.Ordinal);
        var doc = new HtmlParser().ParseDocument("<body>" + (tr ? "<table><tbody>" + html + "</tbody></table>" : li ? "<ul>" + html + "</ul>" : html) + "</body>");
        var first = doc.Body!.Children.FirstOrDefault();
        return tr ? first?.QuerySelector("tr") : li ? first?.QuerySelector("li") : first;
    }

    /// <summary>
    /// A block in a form that ignores how the editor happens to write the same content: a paragraph wrapped around the
    /// text of a list item or table cell, table column groups and style attributes. Two blocks with the same canonical
    /// form are the same block; so a page that was stored in another shape than the editor writes it shows no false changes.
    /// </summary>
    public static string Canon(string html)
    {
        var root = Root(html);
        if (root == null) return (html ?? "").Trim();
        // a data block is its settings, whatever else the editor writes into the element
        var data = root.HasAttribute("data-live-block") ? root : root.QuerySelector("[data-live-block]");
        if (data != null)
            return "<data-block " + string.Join(" ", new[] { "data-table", "data-product", "data-display", "data-title" }.Select(a => $"{a}=\"{data.GetAttribute(a) ?? ""}\"")) + ">";
        foreach (var c in root.QuerySelectorAll("colgroup").ToList()) c.Remove();
        foreach (var e in root.QuerySelectorAll("[style]").Concat(root.HasAttribute("style") ? new[] { root } : Array.Empty<IElement>()).ToList()) e.RemoveAttribute("style");
        foreach (var e in root.QuerySelectorAll("li, td, th").Concat(root.LocalName is "li" or "td" or "th" ? new[] { root } : Array.Empty<IElement>()).ToList())
        {
            var ps = e.Children.Where(x => x.LocalName == "p").ToList();
            if (ps.Count != 1 || e.ChildNodes.OfType<IText>().Any(t => !string.IsNullOrWhiteSpace(t.Data))) continue;
            foreach (var n in ps[0].ChildNodes.ToList()) e.InsertBefore(n, ps[0]);
            ps[0].Remove();
        }
        return root.OuterHtml;
    }

    /// <summary>A data block in words: what it shows, from where, as what. Its numbers are never part of the page.</summary>
    public static string DataSummary(string html)
    {
        var e = Root(html);
        var d = e == null ? null : e.HasAttribute("data-live-block") ? e : e.QuerySelector("[data-live-block]");
        if (d == null) return "Data block";
        string A(string n) => d.GetAttribute(n) ?? "";
        var parts = new List<string>();
        if (A("data-title") != "") parts.Add($"\"{A("data-title")}\"");
        var src = A("data-table") != "" ? $"table {A("data-table")}" : A("data-product") != "" ? $"product {A("data-product")}" : "";
        if (src != "") parts.Add(src);
        if (A("data-display") != "") parts.Add($"shown as {A("data-display")}");
        return "Data block" + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "");
    }

    // ---------------------------------------------------------------- units (list items, table rows)

    private static bool SubUnits(string oldBlock, string newBlock, out List<Unit> a, out List<Unit> b)
    {
        var (ta, ua) = Rows(oldBlock); var (tb, ub) = Rows(newBlock);
        a = ua; b = ub;
        return ta != null && ta == tb;
    }

    /// <summary>The items of a list, or the rows of a table (null tag for any other block).</summary>
    private static (string? Tag, List<Unit> Units) Rows(string html)
    {
        var root = Root(html);
        if (root == null) return (null, new());
        var tag = root.LocalName;
        if (tag is "ul" or "ol") return (tag, root.Children.Where(c => c.LocalName == "li").Select(r => new Unit(r.OuterHtml, "li", UnitText(r))).ToList());
        if (tag == "table") return (tag, root.QuerySelectorAll("tr").Select(r => new Unit(r.OuterHtml, "tr", UnitText(r))).ToList());
        return (null, new());
    }

    private static string UnitText(IElement e)
    {
        if (e.LocalName == "tr") return string.Join(" | ", e.Children.Select(c => Norm(c.TextContent)));
        // a list item's own text: a nested list is made of items of its own
        var sb = new StringBuilder();
        foreach (var n in e.ChildNodes)
        {
            if (n is IElement ce && ce.LocalName is "ul" or "ol") continue;
            sb.Append(n.TextContent).Append(' ');
        }
        return Norm(sb.ToString());
    }

    private static List<WikiDiffChange> CompareUnits(List<Unit> a, List<Unit> b)
    {
        var list = new List<WikiDiffChange>();
        var label = a.Concat(b).Select(u => u.Tag == "tr" ? "table row" : "list item").FirstOrDefault() ?? "list item";
        var ah = a.Select(u => u.Html).ToList(); var bh = b.Select(u => u.Html).ToList();
        var ia = a.Select(u => new Info("x", false, u.Text)).ToList(); var ib = b.Select(u => new Info("x", false, u.Text)).ToList();
        var oldOf = new string?[b.Count];
        var steps = new List<(string Kind, int A, int B)>();
        var ops = Align(ah.Select(Canon).ToList(), bh.Select(Canon).ToList());
        for (var k = 0; k < ops.Count;)
        {
            if (ops[k].Equal) { oldOf[ops[k].B] = ah[ops[k].A]; k++; continue; }
            var d = new List<int>(); var ins = new List<int>();
            while (k < ops.Count && !ops[k].Equal) { if (ops[k].A >= 0) d.Add(ops[k].A); else ins.Add(ops[k].B); k++; }
            foreach (var s in Steps(d, ins, ia, ib)) { if (s.Kind == "changed") oldOf[s.B] = ah[s.A]; steps.Add(s); }
        }
        foreach (var (kind, ai, bi) in steps)
        {
            if (kind == "changed") list.Add(new WikiDiffChange { Kind = "changed", Label = label, OriginalHtml = ah[ai], ProposedHtml = bh[bi] });
            else if (kind == "removed") list.Add(new WikiDiffChange { Kind = "removed", Label = label, OriginalHtml = ah[ai] });
            else list.Add(new WikiDiffChange { Kind = "added", Label = label, ProposedHtml = bh[bi], Anchors = AnchorsFor(bh, oldOf, bi) });
        }
        return list;
    }

    // ---------------------------------------------------------------- pairing of a changed stretch

    private static Info Describe(string html)
    {
        var e = Root(html);
        if (e == null) return new Info("#text", false, Norm(html));
        return new Info(e.LocalName, IsData(e), e.LocalName == "table" ? string.Join(" | ", e.QuerySelectorAll("tr").Select(UnitText)) : Norm(e.TextContent));
    }

    private static bool IsData(IElement e) => e.HasAttribute("data-live-block") || e.QuerySelector("[data-live-block]") != null;

    private static string LabelOf(Info i) => i.Data ? "data block" : i.Tag switch
    {
        "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => "heading",
        "p" or "#text" => "paragraph",
        "ul" or "ol" => "list",
        "table" => "table",
        "blockquote" => "quote",
        "pre" => "code",
        _ => "other",
    };

    /// <summary>
    /// The changes of one stretch of removed and inserted blocks, in reading order: an old block and a new one that
    /// resemble each other (same kind and similar words, or the same count of the same kind side by side) are one "changed".
    /// </summary>
    private static List<(string Kind, int A, int B)> Steps(List<int> d, List<int> ins, IReadOnlyList<Info> ia, IReadOnlyList<Info> ib)
    {
        var res = new List<(string, int, int)>();
        var force = d.Count == ins.Count;
        int x = 0, y = 0;
        while (x < d.Count || y < ins.Count)
        {
            if (x < d.Count)
            {
                var a = ia[d[x]];
                var found = -1;
                for (var k = y; k < ins.Count; k++)
                {
                    var b = ib[ins[k]];
                    if (a.Tag != b.Tag) continue;
                    if ((force && k == x) || (a.Data && b.Data) || Similar(a.Text, b.Text)) { found = k; break; }
                }
                if (found >= 0)
                {
                    for (var k = y; k < found; k++) res.Add(("added", -1, ins[k]));
                    res.Add(("changed", d[x], ins[found])); y = found + 1; x++;
                }
                else { res.Add(("removed", d[x], -1)); x++; }
            }
            else { res.Add(("added", -1, ins[y])); y++; }
        }
        return res;
    }

    /// <summary>Share of words in common (Dice) of at least a third.</summary>
    private static bool Similar(string x, string y)
    {
        var wx = x.Split(' ', StringSplitOptions.RemoveEmptyEntries); var wy = y.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (wx.Length == 0 || wy.Length == 0) return wx.Length == wy.Length;
        var bag = wy.GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var common = 0;
        foreach (var w in wx) if (bag.TryGetValue(w, out var n) && n > 0) { common++; bag[w] = n - 1; }
        return 2.0 * common / (wx.Length + wy.Length) >= 0.34;
    }

    // ---------------------------------------------------------------- anchors

    private static WikiAnchors AnchorsFor(IReadOnlyList<string> b, string?[] oldOf, int bi)
    {
        var prev = new List<string>(); var next = new List<string>();
        for (var k = bi - 1; k >= 0; k--)
        {
            prev.Add(b[k]);
            if (oldOf[k] != null && oldOf[k] != b[k]) prev.Add(oldOf[k]!);
            if (oldOf[k] != null) break; // reached a block that was on the page before
        }
        for (var k = bi + 1; k < b.Count; k++)
        {
            next.Add(b[k]);
            if (oldOf[k] != null && oldOf[k] != b[k]) next.Add(oldOf[k]!);
            if (oldOf[k] != null) break;
        }
        return new WikiAnchors(prev.Distinct().ToList(), next.Distinct().ToList(), bi == 0, bi == b.Count - 1);
    }

    // ---------------------------------------------------------------- alignment (longest common subsequence)

    private readonly record struct Op(bool Equal, int A, int B);

    private static List<Op> Align(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var n = a.Count; var m = b.Count;
        var l = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                l[i, j] = a[i] == b[j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
        var ops = new List<Op>();
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x] == b[y]) { ops.Add(new Op(true, x, y)); x++; y++; }
            else if (l[x + 1, y] >= l[x, y + 1]) ops.Add(new Op(false, x++, -1));
            else ops.Add(new Op(false, -1, y++));
        }
        while (x < n) ops.Add(new Op(false, x++, -1));
        while (y < m) ops.Add(new Op(false, -1, y++));
        return ops;
    }

    // ---------------------------------------------------------------- words

    private static readonly Regex Tokens = new(@"\S+|\s+", RegexOptions.Compiled);
    private static string Norm(string? s) => Regex.Replace(System.Net.WebUtility.HtmlDecode(s ?? ""), @"\s+", " ").Trim();

    private static string TextFor(string html, string label)
    {
        if (string.IsNullOrEmpty(html)) return "";
        if (label == "data block") return DataSummary(html);
        var e = Root(html);
        var t = e == null ? Norm(html) : e.LocalName is "li" or "tr" ? UnitText(e) : Describe(html).Text;
        if (t.Length > 0) return t;
        return e?.LocalName == "img" || e?.QuerySelector("img") != null ? "(image)" : $"({label})";
    }

    private static List<WikiDiffSegment> Words(string x, string y)
    {
        if (x == y) return new() { new("eq", x) };
        var a = Tokens.Matches(x).Select(t => t.Value).ToList(); var b = Tokens.Matches(y).Select(t => t.Value).ToList();
        if ((long)a.Count * b.Count > (long)MaxTokens * MaxTokens / 4) return new() { new("del", x), new("ins", y) };
        var segs = new List<WikiDiffSegment>();
        void Add(string op, string t)
        {
            if (segs.Count > 0 && segs[^1].Op == op) segs[^1] = segs[^1] with { Text = segs[^1].Text + t };
            else segs.Add(new WikiDiffSegment(op, t));
        }
        foreach (var o in Align(a, b)) { if (o.Equal) Add("eq", a[o.A]); else if (o.A >= 0) Add("del", a[o.A]); else Add("ins", b[o.B]); }
        return segs;
    }
}
