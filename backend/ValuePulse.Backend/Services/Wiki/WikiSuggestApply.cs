using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ValuePulse.Backend.API.Services.Wiki;

/// <summary>The page after applying one change, or why it could not be applied (then the page is returned untouched).</summary>
public sealed record WikiApplyResult(bool Applied, string Html, string? Reason);

/// <summary>
/// Applies one suggested change to the page as it is now. The change carries the block as it was when the suggestion was
/// made; it is applied only where that block is found exactly once. Zero or several matches are never guessed: the change
/// is flagged with a reason and the page is left as it was. Nothing the change did not name is ever removed.
/// An addition goes next to the neighbour it had, again only when that neighbour is found exactly once.
/// Pure: no database.
/// </summary>
public static class WikiSuggestApply
{
    public static WikiApplyResult Apply(string? currentHtml, WikiDiffChange change)
    {
        var current = currentHtml ?? "";
        var parser = new HtmlParser();
        var body = parser.ParseDocument("<body>" + current + "</body>").Body!;
        var rows = change.Label == "table row"; var items = change.Label == "list item";
        List<IElement> Pool() => rows ? body.QuerySelectorAll("tr").ToList() : items ? body.QuerySelectorAll("li").ToList() : body.Children.ToList();
        List<IElement> Matches(string html) { var key = WikiDiff.Canon(html); return Pool().Where(e => WikiDiff.Canon(e.OuterHtml) == key).ToList(); }
        WikiApplyResult No(string why) => new(false, current, why);
        WikiApplyResult Done() => new(true, body.InnerHtml, null);
        List<INode> Fragment(string html, IElement context)
        {
            var nodes = parser.ParseFragment(html, context).ToList();
            return nodes;
        }
        IElement Where(IElement target) => target.ParentElement ?? body;

        if (change.Kind == "removed" || change.Kind == "changed")
        {
            var found = Matches(change.OriginalHtml);
            if (found.Count == 0)
                return No(change.Kind == "changed" && Matches(change.ProposedHtml).Count > 0
                    ? "The page already shows this change."
                    : "The text this change was made on has been edited since.");
            if (found.Count > 1) return No($"The same text appears {found.Count} times on the page, so the place for this change is not clear.");
            var target = found[0];
            if (change.Kind == "removed") { target.Remove(); return Done(); }
            var parent = Where(target);
            foreach (var n in Fragment(change.ProposedHtml, parent)) parent.InsertBefore(n, target);
            target.Remove();
            return Done();
        }

        if (change.Kind != "added") return No("This kind of change is not known.");
        var anchors = change.Anchors;
        // after the nearest neighbour above that is on the page exactly once; else before the one below; else the start or end of the page
        var (after, why1) = Find(Matches, anchors?.Prev);
        if (why1 != null) return No(why1);
        if (after != null)
        {
            var parent = Where(after);
            foreach (var n in Fragment(change.ProposedHtml, parent)) parent.InsertBefore(n, after.NextSibling);
            return Done();
        }
        var (before, why2) = Find(Matches, anchors?.Next);
        if (why2 != null) return No(why2);
        if (before != null)
        {
            var parent = Where(before);
            foreach (var n in Fragment(change.ProposedHtml, parent)) parent.InsertBefore(n, before);
            return Done();
        }
        if (!rows && !items && anchors != null && (anchors.AtStart || anchors.AtEnd))
        {
            var nodes = Fragment(change.ProposedHtml, body);
            if (anchors.AtStart) { var first = body.FirstChild; foreach (var n in nodes) body.InsertBefore(n, first); }
            else foreach (var n in nodes) body.AppendChild(n);
            return Done();
        }
        return No("The text around this addition has been edited since, so its place is not clear.");
    }

    private static (IElement? Found, string? Why) Find(Func<string, List<IElement>> matches, List<string>? candidates)
    {
        foreach (var c in candidates ?? new())
        {
            var m = matches(c);
            if (m.Count == 1) return (m[0], null);
            if (m.Count > 1) return (null, $"The text next to this addition appears {m.Count} times on the page, so its place is not clear.");
        }
        return (null, null);
    }
}
