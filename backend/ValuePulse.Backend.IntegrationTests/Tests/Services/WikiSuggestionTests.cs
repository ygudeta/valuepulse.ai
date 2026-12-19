using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Wiki suggestions and version comparison: the diff engine, the apply engine, and the review flow (A1 to A14).</summary>
public class WikiSuggestionTests
{
    private const long Company = 10, Owner = 1, Ana = 15, Bea = 13, Bot = 20;
    private const string Four = "<p>one</p><p>two</p><p>three</p><p>four</p>";

    // ---------------------------------------------------------------- diff engine (A13)

    [Fact]
    public void Identical_pages_have_no_changes()
    {
        var r = WikiDiff.Compare(Four, Four);
        r.Changes.Should().BeEmpty();
        r.Items.Should().ContainSingle().Which.Should().Be(new WikiDiffItem("same", 4, -1));
    }

    [Fact]
    public void One_sided_empty_input_is_all_added_or_all_removed()
    {
        var added = WikiDiff.Compare("", Four);
        added.Changes.Should().HaveCount(4).And.OnlyContain(c => c.Kind == "added");
        added.Added.Should().Be(4);
        var removed = WikiDiff.Compare(Four, null);
        removed.Changes.Should().HaveCount(4).And.OnlyContain(c => c.Kind == "removed");
        WikiDiff.Compare("", "").Changes.Should().BeEmpty();
    }

    [Fact]
    public void A_changed_heading_is_one_change_with_words_marked()
    {
        var r = WikiDiff.Compare("<h2>Setup guide</h2><p>a</p>", "<h2>Install guide</h2><p>a</p>");
        var c = r.Changes.Should().ContainSingle().Which;
        c.Kind.Should().Be("changed"); c.Label.Should().Be("heading");
        var segs = WikiDiff.Segments(c);
        segs.Should().Contain(new WikiDiffSegment("del", "Setup")).And.Contain(new WikiDiffSegment("ins", "Install")).And.Contain(s => s.Op == "eq" && s.Text.Contains("guide"));
    }

    [Fact]
    public void A_changed_paragraph_marks_only_the_words_that_changed()
    {
        var c = WikiDiff.Compare("<p>The quick brown fox</p>", "<p>The slow brown fox</p>").Changes.Single();
        WikiDiff.Segments(c).Select(s => (s.Op, s.Text.Trim())).Should().Contain(("del", "quick")).And.Contain(("ins", "slow"));
        WikiDiff.FormatOnly(c).Should().BeFalse();
        WikiDiff.FormatOnly(WikiDiff.Compare("<p>same words</p>", "<p>same <strong>words</strong></p>").Changes.Single()).Should().BeTrue();
    }

    [Fact]
    public void List_items_are_compared_one_by_one()
    {
        var r = WikiDiff.Compare("<ul><li>alpha</li><li>beta</li><li>gamma</li></ul>", "<ul><li>alpha</li><li>delta</li><li>beta</li></ul>");
        r.Changes.Should().OnlyContain(c => c.Label == "list item");
        r.Changes.Should().Contain(c => c.Kind == "added" && c.ProposedHtml.Contains("delta"));
        r.Changes.Should().Contain(c => c.Kind == "removed" && c.OriginalHtml.Contains("gamma"));
        r.Changes.Should().HaveCount(2);
    }

    [Fact]
    public void Table_rows_added_and_cells_changed_are_found()
    {
        var old = "<table><tbody><tr><td>Region</td><td>Owner</td></tr><tr><td>North</td><td>Ann</td></tr></tbody></table>";
        var now = "<table><tbody><tr><td>Region</td><td>Owner</td></tr><tr><td>North</td><td>Anna</td></tr><tr><td>South</td><td>Bo</td></tr></tbody></table>";
        var r = WikiDiff.Compare(old, now);
        r.Changes.Should().OnlyContain(c => c.Label == "table row");
        r.Changes.Should().Contain(c => c.Kind == "changed" && WikiDiff.Segments(c).Any(s => s.Op == "ins" && s.Text.Contains("Anna")));
        r.Changes.Should().Contain(c => c.Kind == "added" && c.ProposedHtml.Contains("South"));
    }

    [Fact]
    public void A_data_block_is_one_unit_compared_by_its_settings()
    {
        var old = "<p>x</p><div data-live-block=\"1\" data-table=\"sales\" data-display=\"table\" data-title=\"Revenue\"></div>";
        var now = "<p>x</p><div data-live-block=\"1\" data-table=\"sales\" data-display=\"chart\" data-title=\"Revenue\"></div>";
        var c = WikiDiff.Compare(old, now).Changes.Should().ContainSingle().Which;
        c.Label.Should().Be("data block"); c.Kind.Should().Be("changed");
        var segs = WikiDiff.Segments(c);
        segs.Should().HaveCount(2);
        segs[0].Op.Should().Be("del"); segs[0].Text.Should().Contain("shown as table");
        segs[1].Op.Should().Be("ins"); segs[1].Text.Should().Contain("shown as chart");
    }

    [Fact]
    public void The_way_the_editor_writes_a_list_or_table_is_not_a_change()
    {
        // stored by hand or imported (no paragraph inside items and cells) against what the editor writes back
        var stored = "<ul><li>Badge</li><li>Laptop</li></ul><table><tbody><tr><th>Team</th></tr><tr><td>Platform</td></tr></tbody></table><div data-live-block=\"\" data-table=\"t\" data-display=\"chart\" data-title=\"R\"></div>";
        var edited = "<ul><li><p>Badge</p></li><li><p>Laptop</p></li></ul><table style=\"min-width: 25px\"><colgroup><col></colgroup><tbody><tr><th><p>Team</p></th></tr><tr><td><p>Platform</p></td></tr></tbody></table><div data-live-block=\"\" data-table=\"t\" data-display=\"chart\" data-title=\"R\" class=\"x\"><span>loading</span></div>";
        WikiDiff.Compare(stored, edited).Changes.Should().BeEmpty();
        // and a real change next to them is the only change, and still applies to the stored shape
        var change = WikiDiff.Compare(stored, edited.Replace("<p>Laptop</p>", "<p>Laptops</p>")).Changes.Should().ContainSingle().Which;
        change.Label.Should().Be("list item");
        var r = WikiSuggestApply.Apply(stored, change);
        r.Applied.Should().BeTrue();
        r.Html.Should().Contain("Laptops").And.Contain("<li>Badge</li>");
    }

    [Fact]
    public void Unchanged_stretches_are_collapsed_into_one_item()
    {
        var r = WikiDiff.Compare("<p>a</p><p>b</p><p>c</p><p>d</p><p>e</p>", "<p>a</p><p>b</p><p>c</p><p>D!</p><p>e</p>");
        r.Items.Select(i => (i.Type, i.Count)).Should().Equal(("same", 3), ("change", 1), ("same", 1));
    }

    // ---------------------------------------------------------------- apply engine (A14)

    private static WikiDiffChange Only(string from, string to, int index = 0) => WikiDiff.Compare(from, to).Changes[index];

    [Fact]
    public void A_change_applies_on_the_page_it_was_made_on()
    {
        var r = WikiSuggestApply.Apply(Four, Only(Four, "<p>one</p><p>two!</p><p>three</p><p>four</p>"));
        r.Applied.Should().BeTrue();
        r.Html.Should().Be("<p>one</p><p>two!</p><p>three</p><p>four</p>");
    }

    [Fact]
    public void On_an_older_base_a_change_applies_when_its_text_is_still_there_exactly_once()
    {
        var change = Only(Four, "<p>one</p><p>two</p><p>three fixed</p><p>four</p>");
        // the page moved on: someone changed another paragraph and added one
        var current = "<p>one NEW</p><p>two</p><p>three</p><p>four</p><p>five</p>";
        var r = WikiSuggestApply.Apply(current, change);
        r.Applied.Should().BeTrue();
        r.Html.Should().Be("<p>one NEW</p><p>two</p><p>three fixed</p><p>four</p><p>five</p>");
    }

    [Fact]
    public void A_change_whose_text_was_edited_is_flagged_and_the_page_is_not_touched()
    {
        var change = Only(Four, "<p>one</p><p>two</p><p>three fixed</p><p>four</p>");
        var current = "<p>one</p><p>two</p><p>three, rewritten by someone</p><p>four</p>";
        var r = WikiSuggestApply.Apply(current, change);
        r.Applied.Should().BeFalse();
        r.Reason.Should().Contain("edited");
        r.Html.Should().Be(current);
    }

    [Fact]
    public void A_change_whose_text_appears_twice_is_flagged_and_the_page_is_not_touched()
    {
        var change = Only(Four, "<p>one</p><p>two</p><p>three fixed</p><p>four</p>");
        var current = "<p>three</p><p>x</p><p>three</p>";
        var r = WikiSuggestApply.Apply(current, change);
        r.Applied.Should().BeFalse();
        r.Reason.Should().Contain("2 times");
        r.Html.Should().Be(current);
    }

    [Fact]
    public void Applying_never_removes_text_it_did_not_match()
    {
        var removal = Only(Four, "<p>one</p><p>three</p><p>four</p>");
        var current = "<p>one</p><p>two</p><p>two and a half</p><p>three</p><p>four</p>";
        var r = WikiSuggestApply.Apply(current, removal);
        r.Applied.Should().BeTrue();
        r.Html.Should().Be("<p>one</p><p>two and a half</p><p>three</p><p>four</p>");
        // text that is not on the page at all: nothing is removed
        var gone = WikiSuggestApply.Apply("<p>other</p>", removal);
        gone.Applied.Should().BeFalse(); gone.Html.Should().Be("<p>other</p>");
    }

    [Fact]
    public void An_addition_goes_after_its_neighbour_or_is_flagged_when_that_neighbour_is_gone()
    {
        var add = Only(Four, "<p>one</p><p>two</p><p>NEW</p><p>three</p><p>four</p>");
        WikiSuggestApply.Apply("<p>zero</p>" + Four, add).Html.Should().Be("<p>zero</p><p>one</p><p>two</p><p>NEW</p><p>three</p><p>four</p>");
        var lost = WikiSuggestApply.Apply("<p>alpha</p><p>beta</p>", add);
        lost.Applied.Should().BeFalse(); lost.Html.Should().Be("<p>alpha</p><p>beta</p>");
        // the first block of a page needs no neighbour above it
        var first = Only(Four, "<p>zero</p>" + Four);
        WikiSuggestApply.Apply(Four, first).Html.Should().Be("<p>zero</p>" + Four);
    }

    [Fact]
    public void A_list_item_and_a_table_row_are_applied_in_place()
    {
        var old = "<ul><li>alpha</li><li>beta</li></ul>"; var now = "<ul><li>alpha</li><li>gamma</li><li>beta</li></ul>";
        WikiSuggestApply.Apply(old, Only(old, now)).Html.Should().Be(now);
        var t0 = "<table><tbody><tr><td>a</td><td>1</td></tr></tbody></table>"; var t1 = "<table><tbody><tr><td>a</td><td>2</td></tr></tbody></table>";
        WikiSuggestApply.Apply(t0, Only(t0, t1)).Html.Should().Be(t1);
    }

    [Fact]
    public void Later_changes_are_not_flagged_after_an_earlier_one_was_accepted_or_rejected()
    {
        var proposed = "<p>one</p><p>two!</p><p>three!</p><p>four</p><p>five</p>";
        var changes = WikiDiff.Compare(Four, proposed).Changes;
        changes.Should().HaveCount(3); // two, three, and the added "five"
        // accepted in order
        var page = Four;
        foreach (var c in changes) { var r = WikiSuggestApply.Apply(page, c); r.Applied.Should().BeTrue(); page = r.Html; }
        page.Should().Be(proposed);
        // the first rejected, the others accepted: the addition still finds its place
        page = Four;
        foreach (var c in changes.Skip(1)) { var r = WikiSuggestApply.Apply(page, c); r.Applied.Should().BeTrue(because: c.Kind); page = r.Html; }
        page.Should().Be("<p>one</p><p>two</p><p>three!</p><p>four</p><p>five</p>");
    }

    [Fact]
    public void Two_added_blocks_in_a_row_keep_their_order_whichever_is_accepted_first()
    {
        var adds = WikiDiff.Compare(Four, "<p>one</p><p>A1</p><p>A2</p><p>two</p><p>three</p><p>four</p>").Changes;
        adds.Should().HaveCount(2);
        var forward = WikiSuggestApply.Apply(WikiSuggestApply.Apply(Four, adds[0]).Html, adds[1]).Html;
        forward.Should().Be("<p>one</p><p>A1</p><p>A2</p><p>two</p><p>three</p><p>four</p>");
        var backward = WikiSuggestApply.Apply(WikiSuggestApply.Apply(Four, adds[1]).Html, adds[0]).Html;
        backward.Should().Be("<p>one</p><p>A1</p><p>A2</p><p>two</p><p>three</p><p>four</p>");
    }

    // ---------------------------------------------------------------- the review flow (A1 to A12)

    private sealed class Rig
    {
        public AppDbContext Db = null!; public WikiService Wiki = null!; public long PageId;
        public Task<WikiSuggestionDto> Suggest(long who, string html, string? note = "please fix", int? baseVersion = null) => Wiki.SuggestAsync(Company, who, false, PageId, html, note, baseVersion, default);
        public Task<WikiSuggestionList> List(long who) => Wiki.SuggestionsAsync(Company, who, false, PageId, default);
        public Task<WikiSuggestionDto> Accept(long who, WikiSuggestionDto s, int change, string? verified = null) => Wiki.AcceptChangeAsync(Company, who, false, PageId, s.Id, s.Changes[change].Id, verified, default);
        public Task<WikiSuggestionDto> Reject(long who, WikiSuggestionDto s, int change) => Wiki.RejectChangeAsync(Company, who, false, PageId, s.Id, s.Changes[change].Id, default);
        public Task<WikiPageDto> Page(long who) => Wiki.GetPageAsync(Company, who, false, PageId, default);
        public Task Save(string html) => Wiki.SavePageAsync(Company, Owner, false, PageId, null, html, null, null, null, null, false, default);
    }

    private static async Task<Rig> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var sp = services.BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        foreach (var (id, name, kind) in new[] { (Owner, "Olivia Owner", "person"), (Ana, "Ana Analyst", "person"), (Bea, "Bea Business", "person"), (Bot, "Helper Agent", "service") })
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test space", OwnerUserId = Owner, Visibility = "restricted" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Ana, Role = "editor" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Bea, Role = "viewer" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Bot, Role = "viewer" });
        await db.SaveChangesAsync();
        var wiki = new WikiService(db, sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<WikiService>.Instance);
        var page = await wiki.CreatePageAsync(Company, Owner, false, 1, null, "factory-test page", "guide", Four, default);
        return new Rig { Db = db, Wiki = wiki, PageId = page.Id };
    }

    private const string Two = "<p>one</p><p>two fixed</p><p>three fixed</p><p>four</p>";

    [Fact]
    public async Task A_reader_suggests_without_changing_the_page_and_only_editors_see_everyones()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bea, Two);
        s.Changes.Should().HaveCount(2);
        s.Mine.Should().BeTrue();
        (await rig.Page(Owner)).ContentHtml.Should().Be(Four);
        (await rig.Page(Owner)).Version.Should().Be(1);
        var owner = await rig.List(Owner);
        owner.CanReview.Should().BeTrue(); owner.OpenCount.Should().Be(1);
        (await rig.List(Ana)).OpenCount.Should().Be(1);
        // Ana, another reader-level person, and Bea: the reader sees her own only, and nobody else's
        await rig.Suggest(Bot, "<p>one</p><p>two</p><p>three</p><p>four!</p>");
        var bea = await rig.List(Bea);
        bea.CanReview.Should().BeFalse(); bea.Suggestions.Should().ContainSingle().Which.Mine.Should().BeTrue();
        (await rig.List(Owner)).OpenCount.Should().Be(2);
        // a suggestion with nothing changed is refused
        (await rig.Invoking(r => r.Suggest(Bea, Four)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(400);
    }

    [Fact]
    public async Task Only_editors_accept_or_reject_and_a_refused_try_leaves_the_page_unchanged()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bea, Two);
        (await rig.Invoking(r => r.Accept(Bea, s, 0)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(403);
        (await rig.Invoking(r => r.Reject(Bea, s, 0)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(403);
        (await rig.Page(Owner)).ContentHtml.Should().Be(Four);
        (await rig.Db.WikiSuggestionChanges.CountAsync(c => c.Status != "open")).Should().Be(0);
    }

    [Fact]
    public async Task Accepting_one_and_rejecting_one_makes_a_version_naming_both_people_and_tells_the_suggester()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bea, Two);
        var after = await rig.Accept(Owner, s, 0);
        after.Changes[0].Status.Should().Be("accepted");
        after.Changes[1].Status.Should().Be("open", because: "the second change must not be flagged just because the version moved on");
        after.Changes[1].CanApply.Should().BeTrue();
        await rig.Reject(Owner, s, 1);
        var page = await rig.Page(Owner);
        page.ContentHtml.Should().Be("<p>one</p><p>two fixed</p><p>three</p><p>four</p>");
        page.Version.Should().Be(2);
        var versions = await rig.Wiki.VersionsAsync(Company, Owner, false, rig.PageId, default);
        versions.First(v => v.Version == 2).Note.Should().Be("Suggested by Bea Business, accepted by Olivia Owner");
        (await rig.List(Owner)).OpenCount.Should().Be(0, because: "every change has been decided");
        var kinds = await rig.Db.WikiNotifications.Where(n => n.UserId == Bea).Select(n => n.Kind).ToListAsync();
        kinds.Should().Contain("sg-accepted").And.Contain("sg-rejected");
        (await rig.Db.WikiNotifications.Where(n => n.UserId == Owner && n.Kind == "sg-new").CountAsync()).Should().Be(1, because: "the page's owner is told when a suggestion arrives");
    }

    [Fact]
    public async Task On_a_verified_page_accepting_asks_and_the_choice_is_kept()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bea, Two);
        await rig.Wiki.VerifyAsync(Company, Owner, false, rig.PageId, true, default);
        (await rig.Invoking(r => r.Accept(Owner, s, 0)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(400);
        (await rig.Page(Owner)).Version.Should().Be(1);
        await rig.Accept(Owner, s, 0, "keep");
        (await rig.Page(Owner)).Verified.Should().BeTrue();
        await rig.Accept(Owner, s, 1, "recheck");
        var p = await rig.Page(Owner);
        p.Verified.Should().BeFalse(); p.Stale.Should().BeTrue();
    }

    [Fact]
    public async Task A_suggestion_on_an_older_version_applies_where_clear_and_is_flagged_where_the_text_moved()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bea, Two); // made on version 1
        await rig.Save("<p>one</p><p>two</p><p>three, rewritten</p><p>four</p>"); // version 2: the "three" paragraph was rewritten
        await rig.Save("<p>one</p><p>two</p><p>three, rewritten</p><p>four</p><p>five</p>"); // version 3
        var list = (await rig.List(Owner)).Suggestions.Single();
        list.BaseVersion.Should().Be(1); list.PageVersion.Should().Be(3);
        list.Changes[0].Status.Should().Be("open");
        list.Changes[1].Status.Should().Be("needs-review"); list.Changes[1].Reason.Should().NotBeNullOrEmpty();
        // accepting the flagged one changes nothing
        var flagged = await rig.Accept(Owner, s, 1);
        flagged.Changes[1].Status.Should().Be("needs-review");
        (await rig.Page(Owner)).Version.Should().Be(3);
        (await rig.Page(Owner)).ContentHtml.Should().Contain("three, rewritten");
        // the clear one applies; the newer text stays
        await rig.Accept(Owner, s, 0);
        (await rig.Page(Owner)).ContentHtml.Should().Be("<p>one</p><p>two fixed</p><p>three, rewritten</p><p>four</p><p>five</p>");
    }

    [Fact]
    public async Task A_suggestion_from_an_agent_is_labelled_and_changes_nothing_until_an_editor_accepts()
    {
        var rig = await MakeAsync();
        var s = await rig.Suggest(Bot, Two);
        s.AiDrafted.Should().BeTrue();
        (await rig.Suggest(Bea, "<p>one</p><p>two</p><p>three</p><p>FOUR</p>")).AiDrafted.Should().BeFalse();
        (await rig.Page(Owner)).Version.Should().Be(1);
    }

    [Fact]
    public async Task Compare_gives_the_same_changes_in_either_order_and_counts_them()
    {
        var rig = await MakeAsync();
        await rig.Save("<h2>Intro</h2><ul><li>a</li></ul><p>one</p>");
        await rig.Save("<h2>Intro v2</h2><ul><li>a</li><li>b</li></ul><p>one</p>");
        var ab = await rig.Wiki.CompareAsync(Company, Bea, false, rig.PageId, 2, 3, default);
        var ba = await rig.Wiki.CompareAsync(Company, Bea, false, rig.PageId, 3, 2, default);
        ab.From.Should().Be(2); ab.To.Should().Be(3);
        ab.Changes.Select(c => (c.Kind, c.Label)).Should().Equal(ba.Changes.Select(c => (c.Kind, c.Label)));
        ab.Changed.Should().Be(1); ab.Added.Should().Be(1);
        (await rig.Invoking(r => r.Wiki.CompareAsync(Company, Bea, false, r.PageId, 2, 2, default)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(400);
        (await rig.Invoking(r => r.Wiki.CompareAsync(Company, Bea, false, r.PageId, 2, 99, default)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(404);
        (await rig.Invoking(r => r.Wiki.CompareAsync(Company, 999, false, r.PageId, 2, 3, default)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(404);
    }
}
