using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Private autosaved wiki drafts, who is editing, and publishing with a merge (A3, A4, A8 to A12).</summary>
public class WikiDraftTests
{
    private const long Company = 10, Owner = 1, Ana = 15, Bea = 13;
    private const string Four = "<p>one</p><p>two</p><p>three</p><p>four</p>";

    private sealed class Rig
    {
        public AppDbContext Db = null!; public WikiService Wiki = null!; public long PageId; public long SpaceId;
        public Task<WikiPublishResult> Publish(long who, Dictionary<string, string>? r = null) => Wiki.PublishDraftAsync(Company, who, false, PageId, r, default);
        public Task<WikiDraftDto> Draft(long who, string html, string? title = null, int? baseVersion = null) => Wiki.SaveDraftAsync(Company, who, false, PageId, title, html, null, baseVersion, default);
        public Task<WikiPageDto> Page(long who) => Wiki.GetPageAsync(Company, who, false, PageId, default);
    }

    private static async Task<Rig> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var sp = services.BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        foreach (var (id, name) in new[] { (Owner, "Olivia Owner"), (Ana, "Ana Analyst"), (Bea, "Bea Business") })
            db.Users.Add(new UserDB { Id = id, RoleId = 1, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Status = "active", Kind = "user" });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test space", OwnerUserId = Owner, Visibility = "restricted" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Ana, Role = "editor" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Bea, Role = "viewer" });
        await db.SaveChangesAsync();
        var wiki = new WikiService(db, sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<WikiService>.Instance);
        var page = await wiki.CreatePageAsync(Company, Owner, false, 1, null, "factory-test page", "guide", Four, default);
        return new Rig { Db = db, Wiki = wiki, PageId = page.Id, SpaceId = 1 };
    }

    [Fact]
    public async Task A_draft_is_private_readers_see_the_published_page_and_each_person_has_their_own()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>one</p><p>DRAFT</p><p>three</p><p>four</p>");
        (await rig.Page(Ana)).ContentHtml.Should().Be(Four);
        (await rig.Page(Bea)).ContentHtml.Should().Be(Four);
        (await rig.Wiki.GetDraftAsync(Company, Ana, false, rig.PageId, default)).Should().BeNull();
        (await rig.Wiki.GetDraftAsync(Company, Owner, false, rig.PageId, default))!.Html.Should().Contain("DRAFT");
        (await rig.Page(Owner)).Version.Should().Be(1);
        // saving again updates the same draft and keeps the version it started from
        var d = await rig.Draft(Owner, "<p>again</p>", baseVersion: 1);
        d.BaseVersion.Should().Be(1);
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_viewer_cannot_make_a_draft_or_show_up_as_editing_and_an_outsider_gets_404()
    {
        var rig = await MakeAsync();
        (await rig.Invoking(r => r.Draft(Bea, "<p>x</p>")).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(403);
        (await rig.Invoking(r => r.Wiki.HeartbeatAsync(Company, Bea, false, r.PageId, default)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(403);
        (await rig.Invoking(r => r.Draft(999, "<p>x</p>")).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(404);
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Discard_removes_only_the_callers_draft()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>owner</p>"); await rig.Draft(Ana, "<p>ana</p>");
        await rig.Wiki.DiscardDraftAsync(Company, Owner, false, rig.PageId, default);
        (await rig.Wiki.GetDraftAsync(Company, Owner, false, rig.PageId, default)).Should().BeNull();
        (await rig.Wiki.GetDraftAsync(Company, Ana, false, rig.PageId, default))!.Html.Should().Contain("ana");
        (await rig.Page(Owner)).ContentHtml.Should().Be(Four);
    }

    [Fact]
    public async Task Publishing_on_the_version_it_started_from_is_a_plain_save_and_deletes_the_draft()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>one</p><p>two</p><p>three</p><p>FOUR</p>");
        var r = await rig.Publish(Owner);
        r.Status.Should().Be("published"); r.Page!.Version.Should().Be(2); r.Page.ContentHtml.Should().Contain("FOUR");
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(0);
        (await rig.Invoking(x => x.Publish(Owner)).Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(404);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Different_blocks_merge_in_either_publish_order(bool ownerFirst)
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>ONE</p><p>two</p><p>three</p><p>four</p>");
        await rig.Draft(Ana, "<p>one</p><p>two</p><p>three</p><p>FOUR</p>");
        var (first, second) = ownerFirst ? (Owner, Ana) : (Ana, Owner);
        (await rig.Publish(first)).Status.Should().Be("published");
        var r = await rig.Publish(second);
        r.Status.Should().Be("merged");
        r.Page!.ContentHtml.Should().Be("<p>ONE</p><p>two</p><p>three</p><p>FOUR</p>");
        r.Page.Version.Should().Be(3);
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task The_same_block_is_a_conflict_nothing_is_published_until_each_is_resolved_and_both_keeps_both()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>one</p><p>mine</p><p>three</p><p>four</p>");
        await rig.Draft(Ana, "<p>one</p><p>hers</p><p>three</p><p>four</p>");
        await rig.Publish(Owner);
        var r = await rig.Publish(Ana);
        r.Status.Should().Be("conflicts"); r.Page.Should().BeNull();
        var c = r.Conflicts!.Should().ContainSingle().Subject;
        c.MineHtml.Should().Contain("hers"); c.TheirsHtml.Should().Contain("mine");
        (await rig.Page(Owner)).Version.Should().Be(2);
        (await rig.Wiki.GetDraftAsync(Company, Ana, false, rig.PageId, default)).Should().NotBeNull(); // her work is still there
        // a missing or wrong choice publishes nothing
        (await rig.Publish(Ana, new() { ["nope"] = "mine" })).Status.Should().Be("conflicts");
        var done = await rig.Publish(Ana, new() { [c.Id] = "both" });
        done.Status.Should().Be("merged");
        done.Page!.ContentHtml.Should().Contain("mine").And.Contain("hers");
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_title_changed_only_by_the_other_person_is_kept()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, Four, title: "New title");
        await rig.Draft(Ana, "<p>one</p><p>two</p><p>three</p><p>FOUR</p>");
        await rig.Publish(Owner);
        var r = await rig.Publish(Ana);
        r.Page!.Title.Should().Be("New title");
    }

    [Fact]
    public async Task Presence_lists_others_who_were_seen_in_the_last_30_seconds_and_drops_those_who_left_or_expired()
    {
        var rig = await MakeAsync();
        (await rig.Wiki.HeartbeatAsync(Company, Owner, false, rig.PageId, default)).Should().BeEmpty();
        var seen = await rig.Wiki.HeartbeatAsync(Company, Ana, false, rig.PageId, default);
        seen.Should().ContainSingle().Which.Name.Should().Be("Olivia Owner");
        (await rig.Wiki.HeartbeatAsync(Company, Owner, false, rig.PageId, default)).Should().ContainSingle().Which.Name.Should().Be("Ana Analyst");
        // the owner's tab closed 40 seconds ago
        (await rig.Db.WikiPageEditors.FirstAsync(e => e.UserId == Owner)).LastSeen = DateTime.UtcNow.AddSeconds(-40);
        await rig.Db.SaveChangesAsync();
        (await rig.Wiki.HeartbeatAsync(Company, Ana, false, rig.PageId, default)).Should().BeEmpty();
        // leaving is at once
        await rig.Wiki.HeartbeatAsync(Company, Owner, false, rig.PageId, default);
        await rig.Wiki.LeaveAsync(Company, Owner, false, rig.PageId, default);
        (await rig.Wiki.HeartbeatAsync(Company, Ana, false, rig.PageId, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Deleting_a_page_removes_its_drafts_and_editor_rows()
    {
        var rig = await MakeAsync();
        await rig.Draft(Owner, "<p>x</p>"); await rig.Wiki.HeartbeatAsync(Company, Owner, false, rig.PageId, default);
        await rig.Wiki.DeletePageAsync(Company, Owner, false, rig.PageId, default);
        (await rig.Db.WikiPageDrafts.CountAsync()).Should().Be(0);
        (await rig.Db.WikiPageEditors.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Draft_settings_are_applied_when_published()
    {
        var rig = await MakeAsync();
        await rig.Wiki.SaveDraftAsync(Company, Owner, false, rig.PageId, null, Four, "{\"type\":\"reference\",\"category\":\"Ops\",\"clearReview\":true}", null, default);
        var r = await rig.Publish(Owner);
        r.Page!.Type.Should().Be("reference"); r.Page.Category.Should().Be("Ops");
    }
}
