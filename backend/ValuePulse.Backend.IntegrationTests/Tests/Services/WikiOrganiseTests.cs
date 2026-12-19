using System.IO.Compression;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Wiki organisation: space home, pins, own templates, search in a space, move and copy between spaces, export (A44).</summary>
public class WikiOrganiseTests
{
    private const long Company = 10, Owner = 1, Ana = 15, Bea = 13;

    private sealed class Rig
    {
        public AppDbContext Db = null!; public WikiService Wiki = null!; public IServiceProvider Sp = null!;
        public long Handbook = 1, Finance = 2, Parent, Child, Grand;
        public Task<MoveResultDto> Move(long who, long to, bool confirm = true, long? parent = null, long? page = null) => Wiki.MoveToSpaceAsync(Company, who, false, page ?? Parent, to, parent, confirm, default);
    }

    private static async Task<Rig> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var sp = services.BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Analyst", Status = "active", Note = "", Scopes = new() });
        db.Roles.Add(new RoleDB { Id = 2, CompanyId = Company, Name = "Business user", Status = "active", Note = "", Scopes = new() });
        db.Users.Add(new UserDB { Id = Owner, RoleId = 1, CompanyId = Company, Name = "Olivia Owner", Email = "o@factory-test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Ana, RoleId = 1, CompanyId = Company, Name = "Ana Analyst", Email = "a@factory-test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Bea, RoleId = 2, CompanyId = Company, Name = "Bea Business", Email = "b@factory-test.local", Status = "active", Kind = "user" });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test Handbook", OwnerUserId = Owner, Visibility = "company" });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 2, CompanyId = Company, Name = "factory-test Finance", OwnerUserId = Owner, Visibility = "restricted" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Ana, Role = "editor" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 2, UserId = Ana, Role = "editor" });
        await db.SaveChangesAsync();
        var wiki = new WikiService(db, sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<WikiService>.Instance);
        var parent = await wiki.CreatePageAsync(Company, Owner, false, 1, null, "factory-test Parent", "guide", "<h2>Intro</h2><p>The <b>zebra</b> policy &lt;script&gt;</p><div data-live-block data-table=\"t1\" data-display=\"table\" data-title=\"Sales\"><span>Live</span></div>", default);
        var child = await wiki.CreatePageAsync(Company, Owner, false, 1, parent.Id, "factory-test Child", "guide", "<p>child text</p>", default);
        var grand = await wiki.CreatePageAsync(Company, Owner, false, 1, child.Id, "factory-test Grandchild", "guide", "<p>grandchild text</p>", default);
        return new Rig { Db = db, Wiki = wiki, Sp = sp, Parent = parent.Id, Child = child.Id, Grand = grand.Id };
    }

    private static async Task<WorkIqException> Refused(Task t)
    {
        try { await t; }
        catch (WorkIqException e) { return e; }
        throw new Xunit.Sdk.XunitException("Expected the call to be refused.");
    }

    // ---- home, pins, search, templates ----

    [Fact]
    public async Task Home_lists_pinned_recent_due_and_my_drafts_and_only_editors_pin()
    {
        var rig = await MakeAsync();
        var page = await rig.Db.WikiPages.FirstAsync(p => p.Id == rig.Child);
        page.ReviewBy = DateTime.UtcNow.AddDays(-3);
        await rig.Db.SaveChangesAsync();
        await rig.Wiki.SaveDraftAsync(Company, Owner, false, rig.Grand, null, "<p>mine</p>", null, null, default);
        var home = await rig.Wiki.PinAsync(Company, Owner, false, rig.Parent, true, default);
        home.Pinned.Select(x => x.Id).Should().Equal(rig.Parent);
        home.Recent.Count.Should().Be(3);
        home.Due.Should().Contain(x => x.Id == rig.Child);
        home.Drafts.Select(x => x.Id).Should().Equal(rig.Grand);
        (await Refused(rig.Wiki.PinAsync(Company, Bea, false, rig.Child, true, default))).Status.Should().Be(403);
        var bea = await rig.Wiki.HomeAsync(Company, Bea, false, 1, default);
        bea.Pinned.Should().HaveCount(1);
        bea.CanPin.Should().BeFalse();
        bea.Drafts.Should().BeEmpty();
        (await rig.Wiki.PinAsync(Company, Owner, false, rig.Parent, false, default)).Pinned.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_in_a_space_marks_matches_escapes_html_and_stays_in_the_space()
    {
        var rig = await MakeAsync();
        await rig.Wiki.CreatePageAsync(Company, Owner, false, 2, null, "factory-test other", "guide", "<p>zebra in finance</p>", default);
        var hits = await rig.Wiki.SearchInSpaceAsync(Company, Owner, false, 1, "zebra", default);
        hits.Should().ContainSingle();
        hits[0].SnippetHtml.Should().Contain("<mark>zebra</mark>").And.Contain("&lt;script&gt;").And.NotContain("<script>");
        (await Refused(rig.Wiki.SearchInSpaceAsync(Company, Bea, false, 2, "zebra", default))).Status.Should().Be(404);
    }

    [Fact]
    public async Task A_template_keeps_structure_without_pictures_and_viewers_cannot_save_one()
    {
        var rig = await MakeAsync();
        await rig.Wiki.SavePageAsync(Company, Owner, false, rig.Child, null, "<p>keep</p><img src=\"data:image/png;base64,AAAA\">", null, null, null, null, false, default);
        var t = await rig.Wiki.SaveTemplateAsync(Company, Owner, false, rig.Child, "Runbook", null, default);
        t.Html.Should().Contain("keep").And.NotContain("data:image");
        (await rig.Wiki.TemplatesAsync(Company, Bea, false, 1, default)).Should().ContainSingle(x => x.Name == "Runbook");
        (await Refused(rig.Wiki.SaveTemplateAsync(Company, Bea, false, rig.Child, "x", null, default))).Status.Should().Be(403);
        (await Refused(rig.Wiki.DeleteTemplateAsync(Company, Ana, false, 1, t.Id, default))).Status.Should().Be(403);
        await rig.Wiki.DeleteTemplateAsync(Company, Owner, false, 1, t.Id, default);
        (await rig.Wiki.TemplatesAsync(Company, Owner, false, 1, default)).Should().BeEmpty();
    }

    // ---- move ----

    [Fact]
    public async Task Move_to_a_restricted_space_needs_confirmation_and_the_preview_names_who_gains_and_loses()
    {
        var rig = await MakeAsync();
        var pv = await rig.Wiki.PreviewAsync(Company, Owner, false, rig.Parent, rig.Finance, null, false, true, default);
        pv.Pages.Should().Be(3);
        pv.AudienceChanges.Should().BeTrue();
        pv.Lose.Should().Contain(g => g.Group == "Business user" && g.People == 1);
        pv.Gain.Should().BeEmpty();
        (await Refused(rig.Move(Owner, rig.Finance, confirm: false))).Status.Should().Be(409);
        (await rig.Db.WikiPages.CountAsync(p => p.SpaceId == 2)).Should().Be(0);
    }

    [Fact]
    public async Task Move_keeps_ids_versions_comments_verification_and_followers_and_links_still_resolve()
    {
        var rig = await MakeAsync();
        var link = $"<a href=\"/workiq/wiki/page/{rig.Parent}\">x</a>";
        var other = await rig.Wiki.CreatePageAsync(Company, Owner, false, 1, null, "factory-test Linker", "guide", link, default);
        await rig.Wiki.VerifyAsync(Company, Owner, false, rig.Parent, true, default);
        rig.Db.WikiComments.Add(new WikiCommentDb { Id = Guid.NewGuid(), CompanyId = Company, PageId = rig.Parent, AuthorId = Owner, Text = "keep me" });
        rig.Db.WikiFollows.Add(new WikiFollowDb { CompanyId = Company, PageId = rig.Parent, UserId = Ana, Following = true });
        await rig.Db.SaveChangesAsync();
        await rig.Wiki.PinAsync(Company, Owner, false, rig.Parent, true, default);

        var r = await rig.Move(Owner, rig.Finance);
        r.Pages.Should().Be(3);
        var moved = await rig.Db.WikiPages.Where(p => p.Id == rig.Parent || p.Id == rig.Child || p.Id == rig.Grand).ToListAsync();
        moved.Should().OnlyContain(p => p.SpaceId == 2);
        moved.Single(p => p.Id == rig.Parent).Verified.Should().BeTrue();
        (await rig.Db.WikiComments.CountAsync(c => c.PageId == rig.Parent)).Should().Be(1);
        (await rig.Db.WikiFollows.CountAsync(f => f.PageId == rig.Parent)).Should().Be(1);
        (await rig.Db.WikiPagePins.CountAsync()).Should().Be(0);
        var page = await rig.Wiki.GetPageAsync(Company, Owner, false, rig.Parent, default);
        page.SpaceName.Should().Be("factory-test Finance");
        page.Children.Should().ContainSingle(c => c.Id == rig.Child);
        page.Backlinks.Should().ContainSingle(b => b.Id == other.Id);
        (await rig.Wiki.TreeAsync(Company, Owner, false, 1, default)).Select(t => t.Id).Should().NotContain(rig.Child);
    }

    [Fact]
    public async Task Move_and_copy_are_refused_without_edit_rights_on_either_space_and_nothing_changes()
    {
        var rig = await MakeAsync();
        // Bea reads Handbook but cannot edit it; she is not in Finance
        (await Refused(rig.Move(Bea, rig.Handbook))).Status.Should().Be(403);
        (await Refused(rig.Wiki.CopyToSpaceAsync(Company, Bea, false, rig.Parent, 1, null, true, true, default))).Status.Should().Be(403);
        (await Refused(rig.Wiki.PreviewAsync(Company, Bea, false, rig.Parent, rig.Finance, null, false, true, default))).Status.Should().Be(403);
        // Ana edits both; give a page in Finance only readable (viewer) to check the target rule
        var db = rig.Db;
        db.WikiSpaceMembers.Single(m => m.SpaceId == 2 && m.UserId == Ana).Role = "viewer";
        await db.SaveChangesAsync();
        (await Refused(rig.Move(Ana, rig.Finance))).Status.Should().Be(403);
        (await Refused(rig.Wiki.CopyToSpaceAsync(Company, Ana, false, rig.Parent, 2, null, true, true, default))).Status.Should().Be(403);
        (await db.WikiPages.CountAsync(p => p.SpaceId == 2)).Should().Be(0);
        (await db.WikiPages.CountAsync(p => p.SpaceId == 1)).Should().Be(3);
        // no edit rights on the source space
        db.WikiSpaceMembers.Single(m => m.SpaceId == 2 && m.UserId == Ana).Role = "editor";
        db.WikiSpaceMembers.Single(m => m.SpaceId == 1 && m.UserId == Ana).Role = "viewer";
        await db.SaveChangesAsync();
        (await Refused(rig.Move(Ana, rig.Finance))).Status.Should().Be(403);
    }

    [Fact]
    public async Task A_page_cannot_move_under_itself_or_its_own_child()
    {
        var rig = await MakeAsync();
        (await Refused(rig.Move(Owner, rig.Handbook, parent: rig.Parent))).Message.Should().Contain("itself");
        (await Refused(rig.Move(Owner, rig.Handbook, parent: rig.Grand))).Message.Should().Contain("own pages");
        (await rig.Db.WikiPages.FindAsync(rig.Parent))!.ParentId.Should().BeNull();
        (await rig.Db.WikiPages.FindAsync(rig.Child))!.ParentId.Should().Be(rig.Parent);
    }

    // ---- copy ----

    [Fact]
    public async Task A_copy_is_clean_new_ids_owner_version_1_no_comments_not_verified_no_followers()
    {
        var rig = await MakeAsync();
        await rig.Wiki.VerifyAsync(Company, Owner, false, rig.Parent, true, default);
        rig.Db.WikiComments.Add(new WikiCommentDb { Id = Guid.NewGuid(), CompanyId = Company, PageId = rig.Parent, AuthorId = Owner, Text = "old" });
        rig.Db.WikiFollows.Add(new WikiFollowDb { CompanyId = Company, PageId = rig.Parent, UserId = Bea, Following = true });
        await rig.Db.SaveChangesAsync();
        var pv = await rig.Wiki.PreviewAsync(Company, Ana, false, rig.Parent, rig.Finance, null, true, true, default);
        pv.AudienceChanges.Should().BeTrue();
        (await Refused(rig.Wiki.CopyToSpaceAsync(Company, Ana, false, rig.Parent, rig.Finance, null, true, false, default))).Status.Should().Be(409);

        var r = await rig.Wiki.CopyToSpaceAsync(Company, Ana, false, rig.Parent, rig.Finance, null, true, true, default);
        r.Pages.Should().Be(3);
        var copies = await rig.Db.WikiPages.Where(p => p.SpaceId == 2).ToListAsync();
        copies.Should().HaveCount(3).And.OnlyContain(p => p.OwnerUserId == Ana && p.Version == 1 && !p.Verified);
        copies.Select(c => c.Id).Should().NotIntersectWith(new[] { rig.Parent, rig.Child, rig.Grand });
        var root = copies.Single(c => c.Id == r.PageId);
        copies.Single(c => c.Title == "factory-test Child").ParentId.Should().Be(root.Id);
        (await rig.Db.WikiComments.CountAsync(c => c.PageId != rig.Parent)).Should().Be(0);
        (await rig.Db.WikiFollows.CountAsync(f => f.PageId != rig.Parent)).Should().Be(0);
        (await rig.Db.WikiPageVersions.CountAsync(v => copies.Select(c => c.Id).Contains(v.PageId))).Should().Be(3);
        // the source is untouched
        (await rig.Db.WikiPages.FindAsync(rig.Parent))!.Verified.Should().BeTrue();
        (await rig.Db.WikiPages.CountAsync(p => p.SpaceId == 1)).Should().Be(3);
        // copying into a space that holds the title gets "(copy)"
        var again = await rig.Wiki.CopyToSpaceAsync(Company, Ana, false, rig.Parent, rig.Finance, null, false, true, default);
        (await rig.Db.WikiPages.FindAsync(again.PageId))!.Title.Should().EndWith("(copy)");
    }

    // ---- export ----

    private static WikiService.BlockRunner Runner(bool allowed) => _ => Task.FromResult<object?>(allowed
        ? new { status = "ok", title = "Sales", columns = new[] { new { name = "region" }, new { name = "total" } }, rows = new[] { new object[] { "North", 42 } } }
        : new { status = "no-access", message = "no" });

    private static Dictionary<string, string> Unzip(byte[] zip)
    {
        using var z = new ZipArchive(new MemoryStream(zip));
        return z.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());
    }

    [Fact]
    public async Task Markdown_export_has_one_file_per_page_in_folders_a_manifest_and_a_dated_snapshot_of_the_callers_result()
    {
        var rig = await MakeAsync();
        rig.Db.WikiComments.Add(new WikiCommentDb { Id = Guid.NewGuid(), CompanyId = Company, PageId = rig.Parent, AuthorId = Owner, Text = "secret comment" });
        await rig.Db.SaveChangesAsync();
        var f = await rig.Wiki.ExportAsync(Company, Owner, false, rig.Parent, "md", true, Runner(true), default);
        f.FileName.Should().EndWith(".zip");
        var files = Unzip(f.Bytes);
        files.Keys.Should().Contain("factory-test-Parent/factory-test-Parent.md").And.Contain("MANIFEST.txt");
        files.Keys.Count(k => k.EndsWith(".md")).Should().Be(3);
        var root = files["factory-test-Parent/factory-test-Parent.md"];
        root.Should().Contain("| North | 42 |").And.Contain("Snapshot taken ").And.Contain(" UTC").And.Contain("**zebra**");
        files.Values.Should().NotContain(v => v.Contains("secret comment"));
        files["MANIFEST.txt"].Should().Contain("Pages included: 3").And.Contain("Pages left out because you cannot read them: 0");
    }

    [Fact]
    public async Task A_reader_who_cannot_run_the_block_gets_a_note_never_the_owners_values()
    {
        var rig = await MakeAsync();
        var f = await rig.Wiki.ExportAsync(Company, Bea, false, rig.Parent, "md", false, Runner(false), default);
        var text = string.Join("\n", Unzip(f.Bytes).Values);
        text.Should().Contain("Data not available to you").And.NotContain("North").And.NotContain("| 42 |");
    }

    [Fact]
    public async Task A_person_outside_the_space_cannot_export_its_pages()
    {
        var rig = await MakeAsync();
        await rig.Move(Owner, rig.Finance);
        var ex = await rig.Wiki.Invoking(w => w.ExportAsync(Company, Bea, false, rig.Parent, "md", true, Runner(true), default)).Should().ThrowAsync<WorkIqException>();
        ex.Which.Status.Should().Be(404);
    }

    [Fact]
    public async Task Pdf_export_is_a_pdf_with_the_page_the_snapshot_caption_and_a_manifest_page()
    {
        var rig = await MakeAsync();
        var f = await rig.Wiki.ExportAsync(Company, Owner, false, rig.Parent, "pdf", true, Runner(true), default);
        f.FileName.Should().EndWith(".pdf");
        using var doc = UglyToad.PdfPig.PdfDocument.Open(f.Bytes);
        var text = string.Join("\n", doc.GetPages().Select(p => p.Text));
        text.Should().Contain("Snapshot taken").And.Contain("factory-test Child").And.Contain("Export manifest").And.Contain("North");
    }

    [Fact]
    public async Task An_export_of_more_than_200_pages_is_refused_with_no_file()
    {
        var rig = await MakeAsync();
        for (var i = 0; i < 200; i++) rig.Db.WikiPages.Add(new WikiPageDb { SpaceId = 1, ParentId = rig.Parent, Title = "bulk " + i, ContentHtml = "<p>x</p>", ContentText = "x" });
        await rig.Db.SaveChangesAsync();
        var ex = await rig.Wiki.Invoking(w => w.ExportAsync(Company, Owner, false, rig.Parent, "md", true, Runner(true), default)).Should().ThrowAsync<WorkIqException>();
        ex.Which.Status.Should().Be(413);
        ex.Which.Message.Should().Contain("200");
        // the single page alone is still fine
        (await rig.Wiki.ExportAsync(Company, Owner, false, rig.Parent, "md", false, Runner(true), default)).Pages.Should().Be(1);
    }

    // ---- agents ----

    private sealed class Ctx : ICurrentUserContext { public long UserId { get; set; } public long CompanyId { get; set; } = Company; public long RoleId => 1; }

    [Fact]
    public async Task The_agent_export_tool_uses_the_callers_rights_and_leaves_a_detail_without_values()
    {
        var rig = await MakeAsync();
        var tools = new ServiceCollection();
        tools.AddSingleton(rig.Wiki);
        ClaimsPrincipal Scopes() => new(new ClaimsIdentity(new[] { new Claim("scope", "workiq:workiqAccess") }, "test"));
        AgentToolService Make(long who) => new(rig.Db, null!, tools.BuildServiceProvider(), new Ctx { UserId = who });
        AgentToolService.ResetRate(Bea); AgentToolService.ResetRate(Owner);
        var args = JsonSerializer.SerializeToElement(new { page_id = rig.Parent, subtree = true });
        var ok = await Make(Bea).CallAsync("export_wiki_page", args, Scopes(), default);
        ok.Ok.Should().BeTrue();
        ok.Detail.Should().Contain("pages 3").And.Contain("omitted 0").And.Contain($"page {rig.Parent}");
        // once the pages live in a space she can't read, the same call is refused
        await rig.Move(Owner, rig.Finance);
        (await Make(Bea).CallAsync("export_wiki_page", args, Scopes(), default)).Code.Should().Be("not_found");
        (await Make(Ana).CallAsync("export_wiki_page", args, Scopes(), default)).Ok.Should().BeTrue();
        // move and copy are MCP write tools (OntologyMcpController.WikiOrganise), not AgentToolService tools
        AgentToolCatalogue.MetaFor("move_wiki_page").Write.Should().BeTrue();
        AgentToolCatalogue.MetaFor("copy_wiki_page").Write.Should().BeTrue();
        ValuePulse.Backend.API.Controllers.OntologyMcpController.AllTools.Select(t => t.Name).Should().Contain(new[] { "move_wiki_page", "copy_wiki_page" });
    }
}
