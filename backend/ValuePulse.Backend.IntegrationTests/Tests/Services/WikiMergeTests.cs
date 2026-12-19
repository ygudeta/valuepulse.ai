using FluentAssertions;
using ValuePulse.Backend.API.Services.Wiki;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The block merge of a wiki page (A13): nothing from either side is ever silently dropped.</summary>
public class WikiMergeTests
{
    private static string P(string t) => $"<p>{t}</p>";
    private static string Page(params string[] t) => string.Concat(t.Select(P));
    private static IReadOnlyList<string> B(params string[] t) => t.Select(P).ToList();

    /// <summary>Every block either side added or changed is in the output (settled or inside a conflict).</summary>
    private static void NothingDropped(WikiMergeResult r, IReadOnlyList<string> bas, IReadOnlyList<string> mine, IReadOnlyList<string> theirs)
    {
        var all = r.Segments.SelectMany(s => s.Blocks).Concat(r.Conflicts.SelectMany(c => c.Mine.Concat(c.Theirs))).ToHashSet();
        foreach (var b in mine.Concat(theirs).Where(b => !bas.Contains(b))) all.Should().Contain(b, "block {0} was added or changed by a side", b);
    }

    [Fact]
    public void Only_mine_changed_takes_mine()
    {
        var r = WikiMerge.Merge(Page("a", "b", "c"), Page("a", "B2", "c"), Page("a", "b", "c"));
        r.HasConflicts.Should().BeFalse();
        r.Html.Should().Be(Page("a", "B2", "c"));
        r.BothChanged.Should().BeFalse();
    }

    [Fact]
    public void Only_theirs_changed_takes_theirs()
    {
        var r = WikiMerge.Merge(Page("a", "b", "c"), Page("a", "b", "c"), Page("a", "b", "C2"));
        r.Html.Should().Be(Page("a", "b", "C2"));
    }

    [Fact]
    public void Different_blocks_changed_by_each_side_both_are_kept_even_next_to_each_other()
    {
        var r = WikiMerge.Merge(Page("a", "b"), Page("A2", "b"), Page("a", "B2"));
        r.HasConflicts.Should().BeFalse();
        r.Html.Should().Be(Page("A2", "B2"));
        r.BothChanged.Should().BeTrue();
    }

    [Fact]
    public void The_same_change_by_both_is_taken_once()
    {
        var r = WikiMerge.Merge(Page("a", "b"), Page("a", "same"), Page("a", "same"));
        r.HasConflicts.Should().BeFalse();
        r.Html.Should().Be(Page("a", "same"));
    }

    [Fact]
    public void The_same_block_changed_differently_is_a_conflict_with_both_sides_and_the_base()
    {
        var r = WikiMerge.Merge(Page("a", "b", "c"), Page("a", "mine", "c"), Page("a", "theirs", "c"));
        r.HasConflicts.Should().BeTrue();
        r.Html.Should().BeNull();
        var c = r.Conflicts.Should().ContainSingle().Subject;
        c.MineHtml.Should().Be(P("mine")); c.TheirsHtml.Should().Be(P("theirs")); c.BaseHtml.Should().Be(P("b"));
        r.Segments.SelectMany(s => s.Blocks).Should().Equal(B("a", "c"));
    }

    [Fact]
    public void Deleted_by_one_and_edited_by_the_other_is_a_conflict()
    {
        var r = WikiMerge.Merge(Page("a", "b", "c"), Page("a", "c"), Page("a", "b2", "c"));
        var c = r.Conflicts.Should().ContainSingle().Subject;
        c.Mine.Should().BeEmpty(); c.Theirs.Should().Equal(B("b2"));
        var r2 = WikiMerge.Merge(Page("a", "b", "c"), Page("a", "b2", "c"), Page("a", "c"));
        r2.Conflicts.Should().ContainSingle().Which.Mine.Should().Equal(B("b2"));
    }

    [Fact]
    public void Deleted_by_one_and_untouched_by_the_other_is_deleted_and_both_deleting_is_once()
    {
        WikiMerge.Merge(Page("a", "b", "c"), Page("a", "c"), Page("a", "b", "c")).Html.Should().Be(Page("a", "c"));
        WikiMerge.Merge(Page("a", "b", "c"), Page("a", "c"), Page("a", "c")).Html.Should().Be(Page("a", "c"));
    }

    [Fact]
    public void Insertions_by_both_are_kept_in_order_and_one_at_the_top_creates_no_false_conflict()
    {
        // I add a block at the top; they edit the last one: nothing shifts, nothing conflicts
        var r = WikiMerge.Merge(Page("a", "b", "c"), Page("new top", "a", "b", "c"), Page("a", "b", "C2"));
        r.HasConflicts.Should().BeFalse();
        r.Html.Should().Be(Page("new top", "a", "b", "C2"));
        // both add a block between a and b: theirs first, then mine
        var both = WikiMerge.Merge(Page("a", "b"), Page("a", "mine", "b"), Page("a", "theirs", "b"));
        both.HasConflicts.Should().BeFalse();
        both.Html.Should().Be(Page("a", "theirs", "mine", "b"));
        // an insertion beside an edited block is not an overlap
        WikiMerge.Merge(Page("a", "b"), Page("a", "ins", "b"), Page("a", "B2")).Html.Should().Be(Page("a", "ins", "B2"));
    }

    [Fact]
    public void Identical_insertions_by_both_are_kept_once()
    {
        WikiMerge.Merge(Page("a", "b"), Page("a", "x", "b"), Page("a", "x", "b")).Html.Should().Be(Page("a", "x", "b"));
    }

    [Fact]
    public void An_empty_base_keeps_every_block_of_both_sides()
    {
        var r = WikiMerge.Merge("", Page("mine1", "mine2"), Page("theirs1"));
        r.HasConflicts.Should().BeFalse();
        r.Html.Should().Be(Page("theirs1", "mine1", "mine2"));
        WikiMerge.Merge("", "", Page("t")).Html.Should().Be(Page("t"));
        WikiMerge.Merge("", Page("m"), "").Html.Should().Be(Page("m"));
        WikiMerge.Merge("", Page("same"), Page("same")).Html.Should().Be(Page("same"));
        WikiMerge.Merge("", "", "").Html.Should().Be("");
    }

    [Fact]
    public void Several_separate_changes_merge_and_several_conflicts_are_each_listed()
    {
        var r = WikiMerge.Merge(Page("a", "b", "c", "d", "e"), Page("A", "b", "C", "d", "E"), Page("a2", "b", "c", "D", "E2"));
        r.Conflicts.Should().HaveCount(2); // a vs a2, e vs E2; c and d each changed by one side only
        r.Conflicts.Select(c => c.Id).Distinct().Should().HaveCount(2);
        var choices = r.Conflicts.ToDictionary(c => c.Id, c => c.MineHtml.Contains('A') ? "both" : "theirs");
        WikiMerge.Resolve(r, choices).Should().Be(Page("a2", "A", "b", "C", "D", "E2"));
    }

    [Fact]
    public void Resolve_needs_a_choice_for_every_conflict_and_both_keeps_both_texts()
    {
        var r = WikiMerge.Merge(Page("a", "b"), Page("a", "mine"), Page("a", "theirs"));
        WikiMerge.Resolve(r, null).Should().BeNull();
        WikiMerge.Resolve(r, new Dictionary<string, string>()).Should().BeNull();
        WikiMerge.Resolve(r, new Dictionary<string, string> { [r.Conflicts[0].Id] = "nonsense" }).Should().BeNull();
        var id = r.Conflicts[0].Id;
        WikiMerge.Resolve(r, new Dictionary<string, string> { [id] = "mine" }).Should().Be(Page("a", "mine"));
        WikiMerge.Resolve(r, new Dictionary<string, string> { [id] = "theirs" }).Should().Be(Page("a", "theirs"));
        var both = WikiMerge.Resolve(r, new Dictionary<string, string> { [id] = "both" })!;
        both.Should().Contain("mine").And.Contain("theirs").And.Be(Page("a", "theirs", "mine"));
    }

    [Fact]
    public void A_conflict_id_changes_when_either_side_changes()
    {
        var a = WikiMerge.Merge(Page("a", "b"), Page("a", "mine"), Page("a", "theirs")).Conflicts[0].Id;
        var b = WikiMerge.Merge(Page("a", "b"), Page("a", "mine"), Page("a", "theirs again")).Conflicts[0].Id;
        a.Should().NotBe(b);
    }

    [Fact]
    public void Blocks_are_top_level_elements_and_whole_lists_or_tables_are_one_block()
    {
        var b = WikiMerge.Blocks("<h2>T</h2><ul><li><p>x</p></li><li><p>y</p></li></ul>loose text<table><tbody><tr><td>1</td></tr></tbody></table>");
        b.Should().HaveCount(4);
        b[1].Should().StartWith("<ul>").And.Contain("y");
        b[2].Should().Be("loose text");
        WikiMerge.Blocks(null).Should().BeEmpty();
        WikiMerge.Blocks("  ").Should().BeEmpty();
    }

    [Fact]
    public void Editing_one_list_item_and_another_list_in_the_page_merge_but_the_same_list_conflicts()
    {
        var bas = "<ul><li>1</li><li>2</li></ul><ul><li>x</li></ul>";
        WikiMerge.Merge(bas, "<ul><li>1</li><li>2 mine</li></ul><ul><li>x</li></ul>", "<ul><li>1</li><li>2</li></ul><ul><li>x theirs</li></ul>")
            .HasConflicts.Should().BeFalse();
        WikiMerge.Merge(bas, "<ul><li>1 mine</li><li>2</li></ul><ul><li>x</li></ul>", "<ul><li>1</li><li>2 theirs</li></ul><ul><li>x</li></ul>")
            .HasConflicts.Should().BeTrue();
    }

    [Fact]
    public void Randomised_merges_never_drop_a_block_and_are_symmetric_in_what_they_keep()
    {
        var rnd = new Random(20261218);
        string[] pool = Enumerable.Range(0, 12).Select(i => $"blk{i}").ToArray();
        for (var round = 0; round < 600; round++)
        {
            var bas = pool.OrderBy(_ => rnd.Next()).Take(rnd.Next(0, 7)).Select(P).ToList();
            List<string> Edit()
            {
                var l = bas.ToList();
                for (var k = rnd.Next(0, 4); k > 0; k--)
                {
                    var op = rnd.Next(3);
                    if (op == 0 && l.Count > 0) l.RemoveAt(rnd.Next(l.Count));
                    else if (op == 1) l.Insert(rnd.Next(l.Count + 1), P("new" + rnd.Next(1000)));
                    else if (l.Count > 0) l[rnd.Next(l.Count)] = P("edit" + rnd.Next(1000));
                }
                return l;
            }
            var mine = Edit(); var theirs = Edit();
            var r = WikiMerge.Merge(bas, mine, theirs);
            NothingDropped(r, bas, mine, theirs);
            // a base block neither side touched is kept
            var kept = r.Segments.SelectMany(s => s.Blocks).Concat(r.Conflicts.SelectMany(c => c.Base.Concat(c.Mine).Concat(c.Theirs))).ToHashSet();
            foreach (var b in bas.Where(b => mine.Contains(b) && theirs.Contains(b))) kept.Should().Contain(b);
            // with no conflicts the swapped merge keeps the same set of blocks
            var swapped = WikiMerge.Merge(bas, theirs, mine);
            if (!r.HasConflicts) swapped.HasConflicts.Should().BeFalse();
            if (!r.HasConflicts) WikiMerge.Blocks(swapped.Html).ToHashSet().Should().BeEquivalentTo(WikiMerge.Blocks(r.Html).ToHashSet());
        }
    }
}
