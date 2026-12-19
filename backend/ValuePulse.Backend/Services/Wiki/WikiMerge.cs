using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>Two sides of one overlapping change: the draft's blocks and the published page's blocks over the same stretch of the base.</summary>
public sealed record WikiConflict(string Id, IReadOnlyList<string> Base, IReadOnlyList<string> Mine, IReadOnlyList<string> Theirs)
{
    public string BaseHtml => string.Concat(Base);
    public string MineHtml => string.Concat(Mine);
    public string TheirsHtml => string.Concat(Theirs);
}

/// <summary>Either settled blocks (Conflict null) or one conflict the person must resolve.</summary>
public sealed record WikiMergeSegment(IReadOnlyList<string> Blocks, WikiConflict? Conflict);

public sealed class WikiMergeResult
{
    public List<WikiMergeSegment> Segments { get; init; } = new();
    public List<WikiConflict> Conflicts => Segments.Where(s => s.Conflict != null).Select(s => s.Conflict!).ToList();
    public bool HasConflicts => Segments.Any(s => s.Conflict != null);
    /// <summary>Both sides changed the page (so a merge, not a plain publish, took place).</summary>
    public bool BothChanged { get; init; }
    /// <summary>The merged page; only when there is nothing left to resolve.</summary>
    public string? Html => HasConflicts ? null : string.Concat(Segments.SelectMany(s => s.Blocks));
}

/// <summary>
/// Three-way merge of a wiki page by block (a top-level element of the HTML): base is the version the draft started
/// from, mine the draft, theirs the page as published now. A change by one side is taken; the same change by both is
/// taken once; changes to overlapping stretches of blocks are a conflict, never decided silently. Blocks are lined up
/// with a longest-common-subsequence diff, so adding a block at the top moves nothing and creates no conflict.
/// Pure: no database.
/// </summary>
public static class WikiMerge
{
    private sealed record Hunk(int Start, int End, List<string> With, bool Mine);

    /// <summary>The top-level blocks of a piece of HTML, each as its own HTML text (loose text becomes a paragraph-less text block).</summary>
    public static List<string> Blocks(string? html)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(html)) return list;
        var doc = new HtmlParser().ParseDocument("<body>" + html + "</body>");
        foreach (var n in doc.Body!.ChildNodes)
        {
            if (n is IElement e) list.Add(e.OuterHtml);
            else if (n is IText t) { if (!string.IsNullOrWhiteSpace(t.Data)) list.Add(t.Data.Trim()); }
            else if (n is IComment) continue;
        }
        return list;
    }

    public static WikiMergeResult Merge(string? baseHtml, string? mineHtml, string? theirsHtml) =>
        Merge(Blocks(baseHtml), Blocks(mineHtml), Blocks(theirsHtml));

    public static WikiMergeResult Merge(IReadOnlyList<string> bas, IReadOnlyList<string> mine, IReadOnlyList<string> theirs)
    {
        var hunks = Hunks(bas, mine, true).Concat(Hunks(bas, theirs, false))
            .OrderBy(h => h.Start).ThenBy(h => h.End).ThenBy(h => h.Mine ? 1 : 0).ToList();
        var segments = new List<WikiMergeSegment>();
        var settled = new List<string>();
        void Flush() { if (settled.Count > 0) { segments.Add(new WikiMergeSegment(settled.ToList(), null)); settled.Clear(); } }

        var pos = 0;
        var conflictNo = 0;
        List<string>? lastInsertion = null; int lastInsertionAt = -1;
        for (var i = 0; i < hunks.Count;)
        {
            // a cluster: hunks (of either side) whose stretches of the base overlap
            var cs = hunks[i].Start; var ce = hunks[i].End;
            var group = new List<Hunk> { hunks[i] };
            var j = i + 1;
            while (j < hunks.Count && hunks[j].Start < ce) { group.Add(hunks[j]); ce = Math.Max(ce, hunks[j].End); j++; }
            i = j;

            for (; pos < cs; pos++) settled.Add(bas[pos]);
            var mineHunks = group.Where(h => h.Mine).ToList();
            var theirHunks = group.Where(h => !h.Mine).ToList();
            if (mineHunks.Count == 0 || theirHunks.Count == 0)
            {
                // only one side touched it
                var one = mineHunks.Count > 0 ? mineHunks : theirHunks;
                var isInsertion = one.Count == 1 && one[0].Start == one[0].End;
                // both sides inserted the very same blocks at one point: once
                if (isInsertion && lastInsertionAt == cs && lastInsertion != null && lastInsertion.SequenceEqual(one[0].With)) { pos = ce; continue; }
                settled.AddRange(Apply(bas, cs, ce, one));
                lastInsertion = isInsertion ? one[0].With : null; lastInsertionAt = isInsertion ? cs : -1;
            }
            else
            {
                var m = Apply(bas, cs, ce, mineHunks);
                var t = Apply(bas, cs, ce, theirHunks);
                lastInsertion = null; lastInsertionAt = -1;
                if (m.SequenceEqual(t)) settled.AddRange(m);
                else
                {
                    Flush();
                    segments.Add(new WikiMergeSegment(Array.Empty<string>(),
                        new WikiConflict($"c{++conflictNo}-{Hash(string.Concat(m) + "|" + string.Concat(t))}", bas.Skip(cs).Take(ce - cs).ToList(), m, t)));
                }
            }
            pos = ce;
        }
        for (; pos < bas.Count; pos++) settled.Add(bas[pos]);
        Flush();
        var changedMine = !mine.SequenceEqual(bas); var changedTheirs = !theirs.SequenceEqual(bas);
        return new WikiMergeResult { Segments = segments, BothChanged = changedMine && changedTheirs };
    }

    /// <summary>The result with every conflict settled by the person's choice ("mine", "theirs" or "both"); null if one is missing.</summary>
    public static string? Resolve(WikiMergeResult r, IReadOnlyDictionary<string, string>? choices)
    {
        var all = new List<string>();
        foreach (var s in r.Segments)
        {
            if (s.Conflict == null) { all.AddRange(s.Blocks); continue; }
            if (choices == null || !choices.TryGetValue(s.Conflict.Id, out var c)) return null;
            switch (c)
            {
                case "mine": all.AddRange(s.Conflict.Mine); break;
                case "theirs": all.AddRange(s.Conflict.Theirs); break;
                case "both": all.AddRange(s.Conflict.Theirs); all.AddRange(s.Conflict.Mine.Where(b => !s.Conflict.Theirs.Contains(b))); break;
                default: return null;
            }
        }
        return string.Concat(all);
    }

    private static List<string> Apply(IReadOnlyList<string> bas, int start, int end, List<Hunk> hunks)
    {
        var o = new List<string>(); var p = start;
        foreach (var h in hunks.OrderBy(h => h.Start))
        {
            for (; p < h.Start; p++) o.Add(bas[p]);
            o.AddRange(h.With); p = h.End;
        }
        for (; p < end; p++) o.Add(bas[p]);
        return o;
    }

    /// <summary>What one side changed: stretches of the base replaced by other blocks (a pure insertion has Start == End).</summary>
    private static List<Hunk> Hunks(IReadOnlyList<string> bas, IReadOnlyList<string> side, bool mine)
    {
        var n = bas.Count; var m = side.Count;
        var l = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                l[i, j] = bas[i] == side[j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
        var hunks = new List<Hunk>();
        int a = 0, b = 0, pa = 0, pb = 0;
        void Close(int ea, int eb) { if (ea > pa || eb > pb) hunks.Add(new Hunk(pa, ea, side.Skip(pb).Take(eb - pb).ToList(), mine)); }
        while (a < n && b < m)
        {
            if (bas[a] == side[b]) { Close(a, b); a++; b++; pa = a; pb = b; }
            else if (l[a + 1, b] >= l[a, b + 1]) a++;
            else b++;
        }
        Close(n, m);
        return hunks;
    }

    private static string Hash(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) h = (h ^ c) * 16777619u;
        return h.ToString("x8");
    }
}
