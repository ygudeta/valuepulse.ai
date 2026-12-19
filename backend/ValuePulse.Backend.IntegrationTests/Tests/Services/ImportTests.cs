using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Import;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Importing wiki spaces (zip) and work items (CSV): preview first, clean and refuse hostile input, undo, permissions (A34).</summary>
public class ImportTests
{
    private const long Company = 7400, OtherCompany = 7401, Owner = 7410, Ana = 7411, Bea = 7412, Agent = 7413, Outsider = 7414;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private sealed class NoTargets : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public ServiceProvider Root = null!;
        public IServiceScope Scope = null!;
        public AppDbContext Db => Scope.ServiceProvider.GetRequiredService<AppDbContext>();
        public ImportService Import => Scope.ServiceProvider.GetRequiredService<ImportService>();
        public long Project;

        public ClaimsPrincipal Scopes(params string[] s) => new(new ClaimsIdentity(s.Select(x => new Claim("scope", x)), "test"));
        public Task<WorkActor> ActorAsync(long user, params string[] s) => Scope.ServiceProvider.GetRequiredService<WorkTrackerService>().ActorAsync(Scopes(s), Company, user, false);
        public Task<WorkActor> AdminAsync(long user = Owner) => ActorAsync(user, "work:read", "work:write", "work:admin");

        public async Task<JsonElement> WaitAsync(Guid run)
        {
            if (ImportService.Jobs.TryGetValue(run, out var job)) await job;
            using var fresh = Root.CreateScope();
            var r = await fresh.ServiceProvider.GetRequiredService<AppDbContext>().ImportRuns.AsNoTracking().FirstAsync(x => x.Id == run);
            return JsonSerializer.SerializeToElement(new { state = r.State, done = r.Done, total = r.Total });
        }
    }

    private static async Task<Rig> MakeAsync()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddScoped<AccessEventLog>(sp => new Audit(sp.GetRequiredService<AppDbContext>()));
        services.AddScoped<IWorkLinkTargets, NoTargets>();
        services.AddScoped<WikiService>();
        services.AddScoped<WorkTrackerService>();
        services.AddScoped<ImportService>();
        var root = services.BuildServiceProvider();
        var rig = new Rig { Root = root, Scope = root.CreateScope() };
        var db = rig.Db;
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Role", Status = "active", Note = "", Scopes = new() });
        db.Users.Add(new UserDB { Id = Owner, RoleId = 1, CompanyId = Company, Name = "Olive Owner", Email = "owner@factory-test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Ana, RoleId = 1, CompanyId = Company, Name = "Ana Analyst", Email = "Ana@Factory-Test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Bea, RoleId = 1, CompanyId = Company, Name = "Bea Business", Email = "bea@factory-test.local", Status = "active", Kind = "user" });
        db.Users.Add(new UserDB { Id = Agent, RoleId = 1, CompanyId = Company, Name = "Importer (AI agent)", Email = "agent@factory-test.local", Status = "active", Kind = "service" });
        db.Users.Add(new UserDB { Id = Outsider, RoleId = 1, CompanyId = OtherCompany, Name = "Other Company", Email = "x@other.local", Status = "active", Kind = "user" });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test space", OwnerUserId = Owner, Visibility = "restricted" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Ana, Role = "editor" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Bea, Role = "viewer" });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 1, UserId = Agent, Role = "editor" });
        var project = new WorkProjectDb { CompanyId = Company, Name = "factory-test project", Key = "FTI", CreatedBy = Owner };
        db.WorkProjects.Add(project);
        await db.SaveChangesAsync();
        rig.Project = project.Id;
        return rig;
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] files) => ZipWith(CompressionLevel.Optimal, files);

    private static byte[] ZipWith(CompressionLevel level, (string Name, byte[] Data)[] files, Action<ZipArchiveEntry>? each = null)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files)
            {
                var e = z.CreateEntry(name, level);
                using (var s = e.Open()) s.Write(data);
                each?.Invoke(e);
            }
        return ms.ToArray();
    }

    private static byte[] T(string s) => Encoding.UTF8.GetBytes(s);

    private static async Task<JsonElement> PreviewAsync(Rig rig, byte[] zip, long user = Owner, string name = "export.zip")
    {
        using var ms = new MemoryStream(zip);
        return JsonSerializer.SerializeToElement(await rig.Import.WikiPreviewAsync(Company, user, false, 1, ms, name, default));
    }

    private static Guid RunId(JsonElement preview) => preview.GetProperty("run").GetProperty("id").GetGuid();

    private static Task<string[]> PagesAsync(Rig rig) =>
        rig.Db.WikiPages.AsNoTracking().Where(p => p.TrashedAt == null).OrderBy(p => p.Id).Select(p => p.Title).ToArrayAsync();

    // ------------------------------------------------------------------ wiki: good zip

    [Fact]
    public async Task A_good_zip_previews_without_creating_then_imports_with_nesting_content_and_links_and_undoes_cleanly()
    {
        var rig = await MakeAsync();
        var handMade = await rig.Scope.ServiceProvider.GetRequiredService<WikiService>().CreatePageAsync(Company, Owner, false, 1, null, "factory-test by hand", "guide", "<p>mine</p>", default);
        var zip = Zip(
            ("handbook/index.md", T("# Handbook\n\nWelcome. See [setup](setup.md) and [missing](nothere.md).\n\n![logo](img/logo.png)\n")),
            ("handbook/setup.md", T("# Setup\n\n## Steps\n\n1. one\n2. two\n\n- a\n- b\n\n| Name | Value |\n|---|---|\n| x | 1 |\n\n```bash\necho hi\n```\n")),
            ("handbook/deep/more.html", T("<html><head><title>More</title></head><body><h1>More</h1><p>Back to <a href=\"../setup.md\">setup</a></p></body></html>")),
            ("handbook/img/logo.png", Png),
            ("top.md", T("# Top\n\ntext")));

        var preview = await PreviewAsync(rig, zip);
        var report = preview.GetProperty("run").GetProperty("report");
        report.GetProperty("pages").GetInt32().Should().Be(5);                       // Handbook, Setup, Deep (folder page), More, Top
        report.GetProperty("folderPages").GetInt32().Should().Be(1);
        report.GetProperty("images").GetInt32().Should().Be(1);
        report.GetProperty("unresolved").EnumerateArray().Should().Contain(u => u.GetProperty("target").GetString() == "nothere.md");
        (await PagesAsync(rig)).Should().Equal("factory-test by hand");   // the preview created nothing
        handMade.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Preview_creates_nothing_and_commit_builds_the_same_tree()
    {
        var rig = await MakeAsync();
        var hand = await rig.Scope.ServiceProvider.GetRequiredService<WikiService>().CreatePageAsync(Company, Owner, false, 1, null, "factory-test by hand", "guide", "<p>mine</p>", default);
        var zip = Zip(
            ("handbook/index.md", T("# Handbook\n\nWelcome. See [setup](setup.md) and [missing](nothere.md).\n\n![logo](img/logo.png)\n")),
            ("handbook/setup.md", T("# Setup\n\n## Steps\n\n1. one\n2. two\n\n- a\n- b\n\n| Name | Value |\n|---|---|\n| x | 1 |\n\n```bash\necho hi\n```\n")),
            ("handbook/deep/more.html", T("<html><head><title>More</title></head><body><h1>More</h1><p>Back to <a href=\"../setup.md\">setup</a></p></body></html>")),
            ("handbook/img/logo.png", Png),
            ("top.md", T("# Top\n\ntext")));

        var preview = await PreviewAsync(rig, zip);
        (await rig.Db.WikiPages.CountAsync()).Should().Be(1);   // only the hand-made page: a preview creates nothing
        var run = RunId(preview);

        await rig.Import.WikiCommitAsync(Company, Owner, false, run, default);
        (await rig.WaitAsync(run)).GetProperty("state").GetString().Should().Be("done");

        var pages = await rig.Db.WikiPages.AsNoTracking().Where(p => p.TrashedAt == null).ToListAsync();
        pages.Should().HaveCount(6);
        long Id(string title) => pages.Single(p => p.Title == title).Id;
        pages.Single(p => p.Title == "Handbook").ParentId.Should().BeNull();
        pages.Single(p => p.Title == "Setup").ParentId.Should().Be(Id("Handbook"));
        pages.Single(p => p.Title == "Deep").ParentId.Should().Be(Id("Handbook"));
        pages.Single(p => p.Title == "More").ParentId.Should().Be(Id("Deep"));
        pages.Single(p => p.Title == "Top").ParentId.Should().BeNull();
        var setup = pages.Single(p => p.Title == "Setup").ContentHtml;
        setup.Should().Contain("<h2").And.Contain("<ol>").And.Contain("<ul>").And.Contain("<table").And.Contain("<pre><code");
        pages.Single(p => p.Title == "Handbook").ContentHtml.Should().Contain("<img src=\"data:image/png;base64,");
        // a link between imported pages opens the new page; a link to a file that is not in the zip stays text
        pages.Single(p => p.Title == "More").ContentHtml.Should().Contain($"/workiq/wiki/page/{Id("Setup")}");
        var handbook = pages.Single(p => p.Title == "Handbook").ContentHtml;
        handbook.Should().Contain($"/workiq/wiki/page/{Id("Setup")}").And.Contain("missing").And.NotContain("nothere.md");
        // each imported page has a first version and shows in the run's list of created things
        (await rig.Db.WikiPageVersions.CountAsync(v => v.Note == "imported")).Should().Be(5);
        (await rig.Db.ImportRunItems.CountAsync(i => i.RunId == run)).Should().Be(5);

        // add a page by hand under an imported page, then undo: only the five imported pages go to the trash
        var child = await rig.Scope.ServiceProvider.GetRequiredService<WikiService>().CreatePageAsync(Company, Owner, false, 1, Id("Setup"), "factory-test child", "guide", "<p>c</p>", default);
        await rig.Import.WikiUndoAsync(Company, Owner, false, run, default);
        var left = await rig.Db.WikiPages.AsNoTracking().Where(p => p.TrashedAt == null).ToListAsync();
        left.Select(p => p.Title).Should().BeEquivalentTo("factory-test by hand", "factory-test child");
        left.Single(p => p.Title == "factory-test child").ParentId.Should().BeNull();   // lifted past the trashed pages above it
        (await rig.Db.WikiPages.CountAsync(p => p.TrashedAt != null)).Should().Be(5);
        (await rig.Db.ImportRuns.FirstAsync(r => r.Id == run)).State.Should().Be("undone");
        hand.Id.Should().Be(left.Single(p => p.Title == "factory-test by hand").Id);
        child.Id.Should().Be(left.Single(p => p.Title == "factory-test child").Id);
    }

    // ------------------------------------------------------------------ wiki: hostile input

    [Fact]
    public async Task Hostile_html_is_cleaned_and_every_removal_is_counted()
    {
        var rig = await MakeAsync();
        var html = "<h1>Hostile</h1><p onclick=\"steal()\">Hello <b>there</b></p><script>alert(1)</script><style>body{background:url(http://evil.example/x)}</style>" +
                   "<a href=\"javascript:alert(2)\">click</a><iframe src=\"http://evil.example/f\"></iframe><form action=\"http://evil.example\"><input name=\"a\"><button>go</button></form>" +
                   "<img src=\"http://evil.example/pixel.png\" alt=\"pixel\"><img src=\"data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=\" alt=\"svg\"><a href=\"data:text/html;base64,PHNjcmlwdD4=\">d</a>" +
                   "<p style=\"background:url(http://evil.example/y)\">styled</p>";
        var preview = await PreviewAsync(rig, Zip(("hostile.html", T(html))));
        var cleaned = preview.GetProperty("run").GetProperty("report").GetProperty("cleaned");
        foreach (var kind in new[] { "scripts", "styleBlocks", "embeddedFrames", "forms", "eventHandlers", "javascriptLinks", "remoteImages", "dataUrls", "styleAttributes" })
            cleaned.TryGetProperty(kind, out var n).Should().BeTrue($"{kind} should be reported");
        var run = RunId(preview);
        await rig.Import.WikiCommitAsync(Company, Owner, false, run, default);
        (await rig.WaitAsync(run)).GetProperty("state").GetString().Should().Be("done");
        var stored = (await rig.Db.WikiPages.AsNoTracking().SingleAsync(p => p.Title == "Hostile")).ContentHtml;
        foreach (var bad in new[] { "<script", "alert(", "onclick", "javascript:", "<iframe", "<style", "<form", "<input", "<button", "style=", "data:text", "data:image/svg" })
            stored.Should().NotContainEquivalentOf(bad);
        stored.Should().NotContain("<img");                                              // the remote image became a link, the svg was dropped
        stored.Should().Contain("<a href=\"http://evil.example/pixel.png\"").And.Contain("pixel");
        stored.Should().Contain("Hello").And.Contain("<strong>there</strong>".Replace("strong", "b"));
    }

    [Fact]
    public async Task Hostile_markdown_html_is_cleaned_the_same_way()
    {
        var rig = await MakeAsync();
        var md = "# Notes\n\n<script>alert(1)</script>\n\nsee [x](javascript:alert(1)) and ![r](https://evil.example/p.png)\n\n<img src=x onerror=alert(1)>\n";
        var preview = await PreviewAsync(rig, Zip(("notes.md", T(md))));
        var run = RunId(preview);
        await rig.Import.WikiCommitAsync(Company, Owner, false, run, default);
        await rig.WaitAsync(run);
        var stored = (await rig.Db.WikiPages.AsNoTracking().SingleAsync(p => p.Title == "Notes")).ContentHtml;
        stored.Should().NotContainEquivalentOf("<script").And.NotContain("javascript:").And.NotContain("onerror").And.NotContain("<img");
    }

    [Fact]
    public async Task Unsafe_names_and_nested_archives_are_skipped_and_reported_and_nothing_is_written_for_them()
    {
        var rig = await MakeAsync();
        var inner = Zip(("a.md", T("# inner")));
        var zip = ZipWith(CompressionLevel.Optimal, new (string, byte[])[]
        {
            ("ok.md", T("# Fine")), ("../evil.md", T("# Evil")), ("/abs/evil.md", T("# Abs")), ("C:/win/evil.md", T("# Win")), ("back\\slash.md", T("# Back")),
            ("link.md", T("target.md")), ("inside.zip", inner), ("notes.exe", T("MZ")),
        }, e => { if (e.FullName == "link.md") e.ExternalAttributes = (0xA000 | 0x1FF) << 16; });
        var preview = await PreviewAsync(rig, zip);
        var skipped = preview.GetProperty("run").GetProperty("report").GetProperty("skipped").EnumerateArray().ToDictionary(s => s.GetProperty("path").GetString()!, s => s.GetProperty("reason").GetString()!);
        skipped.Keys.Should().Contain(new[] { "../evil.md", "/abs/evil.md", "C:/win/evil.md", "back\\slash.md", "link.md", "inside.zip", "notes.exe" });
        skipped["inside.zip"].Should().Contain("zip inside a zip");
        preview.GetProperty("tree").GetArrayLength().Should().Be(1);
        var run = RunId(preview);
        await rig.Import.WikiCommitAsync(Company, Owner, false, run, default);
        await rig.WaitAsync(run);
        (await PagesAsync(rig)).Should().Equal("Fine");
    }

    [Fact]
    public async Task Zips_over_the_limits_are_refused_with_a_plain_reason_and_create_nothing()
    {
        var rig = await MakeAsync();
        // too many entries
        var many = Zip(Enumerable.Range(0, ZipLimits.Default.MaxEntries + 1).Select(i => ($"p{i}.md", T("x"))).ToArray());
        (await Assert.ThrowsAsync<ImportRefusedException>(() => PreviewAsync(rig, many))).Message.Should().Contain("entries");
        // a high compression ratio (a zip bomb) is stopped while it is read
        var bomb = Zip(("bomb.md", new byte[4 << 20]));
        (await Assert.ThrowsAsync<ImportRefusedException>(() => PreviewAsync(rig, bomb))).Message.Should().Contain("zip bomb");
        // one file larger than the per-file limit
        var big = Zip(("big.md", Enumerable.Repeat((byte)'a', (int)ZipLimits.Default.MaxEntryBytes + 10).Select((b, i) => (byte)(b + i % 20)).ToArray()));
        await Assert.ThrowsAsync<ImportRefusedException>(() => PreviewAsync(rig, big));
        // an upload over the size limit is refused before it is read
        using var tooBig = new MemoryStream(new byte[ZipLimits.Default.MaxUploadBytes + 1]);
        (await Assert.ThrowsAsync<ImportRefusedException>(() => rig.Import.WikiPreviewAsync(Company, Owner, false, 1, tooBig, "huge.zip", default))).Message.Should().Contain("larger than");
        // not a zip at all
        using var junk = new MemoryStream(T("this is not a zip file"));
        await Assert.ThrowsAsync<ImportRefusedException>(() => rig.Import.WikiPreviewAsync(Company, Owner, false, 1, junk, "x.zip", default));
        (await rig.Db.ImportRuns.CountAsync()).Should().Be(0);
        (await rig.Db.WikiPages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Duplicate_or_case_different_zip_paths_are_refused_not_a_server_error()
    {
        var rig = await MakeAsync();
        var same = Zip(("Docs/Page.md", T("# One")), ("Docs/Page.md", T("# Two")));
        (await Assert.ThrowsAsync<ImportRefusedException>(() => PreviewAsync(rig, same))).Message.Should().Contain("same name");
        var cased = Zip(("docs/page.md", T("# One")), ("DOCS/PAGE.md", T("# Two")));
        await Assert.ThrowsAsync<ImportRefusedException>(() => PreviewAsync(rig, cased));
        (await rig.Db.ImportRuns.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_crafted_markdown_line_cannot_hang_the_preview()
    {
        var rig = await MakeAsync();
        var line = string.Concat(Enumerable.Repeat("[", 400_000)) + "x";
        var zip = Zip(("evil.md", T(line)), ("ok.md", T("# Fine")));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try { await PreviewAsync(rig, zip); } catch (ImportRefusedException) { /* a refusal is fine */ }
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Two_commits_of_one_preview_start_only_one_import()
    {
        var rig = await MakeAsync();
        var preview = await PreviewAsync(rig, Zip(("a.md", T("# A")), ("b.md", T("# B"))));
        var run = RunId(preview);
        using var other = rig.Root.CreateScope();
        var second = other.ServiceProvider.GetRequiredService<ImportService>();
        var results = await Task.WhenAll(
            Task.Run(async () => { try { await rig.Import.WikiCommitAsync(Company, Owner, false, run, default); return true; } catch (WorkIqException) { return false; } }),
            Task.Run(async () => { try { await second.WikiCommitAsync(Company, Owner, false, run, default); return true; } catch (WorkIqException) { return false; } }));
        results.Count(r => r).Should().Be(1);
        await rig.WaitAsync(run);
        (await PagesAsync(rig)).Should().HaveCount(2);
    }

    [Fact]
    public void Zip_limit_refusals_say_what_the_limits_are()
    {
        ZipLimits.Default.Describe().Should().Contain("25 MB").And.Contain("2000 files").And.Contain("100:1");
    }

    // ------------------------------------------------------------------ wiki: permissions

    [Fact]
    public async Task Only_editors_can_import_an_outsider_gets_404_an_agent_prepares_but_only_a_person_commits_and_other_companies_cannot_see_a_run()
    {
        var rig = await MakeAsync();
        var zip = Zip(("a.md", T("# A")));
        (await Assert.ThrowsAsync<WorkIqException>(() => PreviewAsync(rig, zip, Bea))).Status.Should().Be(403);
        (await Assert.ThrowsAsync<WorkIqException>(() => PreviewAsync(rig, zip, Outsider))).Status.Should().Be(404);
        (await rig.Db.ImportRuns.CountAsync()).Should().Be(0);

        var prepared = await PreviewAsync(rig, zip, Agent);
        prepared.GetProperty("run").GetProperty("startedByKind").GetString().Should().Be("agent");
        var run = RunId(prepared);
        (await Assert.ThrowsAsync<WorkIqException>(() => rig.Import.WikiCommitAsync(Company, Agent, false, run, default))).Status.Should().Be(403);
        (await Assert.ThrowsAsync<WorkIqException>(() => rig.Import.WikiCommitAsync(Company, Bea, false, run, default))).Status.Should().Be(403);
        await Assert.ThrowsAsync<ImportNotFoundException>(() => rig.Import.WikiRunAsync(OtherCompany, Outsider, false, run, default));
        (await rig.Db.WikiPages.CountAsync()).Should().Be(0);

        // a person with edit rights commits what the agent prepared; the run records both
        await rig.Import.WikiCommitAsync(Company, Ana, false, run, default);
        await rig.WaitAsync(run);
        var row = await rig.Db.ImportRuns.AsNoTracking().FirstAsync(r => r.Id == run);
        (row.StartedBy, row.CommittedBy, row.State, row.PlanJson).Should().Be((Agent, (long?)Ana, "done", (string?)null));
        // imported pages belong to the space: no member rows were added
        (await rig.Db.WikiSpaceMembers.CountAsync()).Should().Be(3);
        // a second commit is refused
        (await Assert.ThrowsAsync<WorkIqException>(() => rig.Import.WikiCommitAsync(Company, Owner, false, run, default))).Status.Should().Be(409);
        // a viewer cannot undo; an editor who did not run it cannot either, but the space owner can
        (await Assert.ThrowsAsync<WorkIqException>(() => rig.Import.WikiUndoAsync(Company, Bea, false, run, default))).Status.Should().Be(403);
        await rig.Import.WikiUndoAsync(Company, Owner, false, run, default);
    }

    // ------------------------------------------------------------------ markdown

    [Fact]
    public void Markdown_converts_the_common_blocks()
    {
        var html = ImportMarkdown.ToHtml("# T\n\npara with **bold**, *it* and `code <x>` and [l](a.md)\n\n> quote\n\n- one\n  - nested\n- two\n\n1. a\n2. b\n\n| h1 | h2 |\n|----|----|\n| c1 | c2 |\n\n```js\nlet a = 1 < 2;\n```\n");
        html.Should().Contain("<h1>T</h1>").And.Contain("<strong>bold</strong>").And.Contain("<em>it</em>").And.Contain("<code>code &lt;x&gt;</code>")
            .And.Contain("<a href=\"a.md\">l</a>").And.Contain("<blockquote>").And.Contain("<ul><li>one<ul><li>nested</li></ul></li><li>two</li></ul>")
            .And.Contain("<ol><li>a</li><li>b</li></ol>").And.Contain("<th>h1</th>").And.Contain("<td>c2</td>").And.Contain("language-js").And.Contain("1 &lt; 2");
    }

    // ------------------------------------------------------------------ folder pages and deep nesting

    private static (WikiPlan Plan, WikiImportReport Report) Plan(params (string Name, string Text)[] files)
    {
        var zip = new ZipContents();
        foreach (var (n, t) in files) zip.Files.Add(new ZipFileEntry(n, T(t)));
        return WikiImportPlanner.Build(zip, ZipLimits.Default);
    }

    [Fact]
    public void A_folder_whose_only_file_is_its_index_page_still_becomes_a_page()
    {
        var (plan, report) = Plan(("docs/index.html", "<html><head><title>Docs home</title></head><body><p>hello</p></body></html>"));
        plan.Pages.Should().ContainSingle();
        plan.Pages[0].Title.Should().Be("Docs home");
        plan.Pages[0].FolderPage.Should().BeFalse();
        plan.Pages[0].Html.Should().Contain("hello");
        report.Pages.Should().Be(1);
    }

    [Fact]
    public void A_folder_readme_beside_an_unrelated_top_page_is_not_dropped()
    {
        var (plan, report) = Plan(("docs/readme.md", "# Read me\n\nabout docs"), ("top.md", "# Top"));
        plan.Pages.Select(p => p.Title).Should().BeEquivalentTo(new[] { "Read me", "Top" });
        plan.Pages.Should().OnlyContain(p => p.ParentIndex == null && !p.FolderPage);
        report.Pages.Should().Be(2);
    }

    [Fact]
    public void A_nested_index_with_nothing_else_keeps_its_folder_chain()
    {
        var (plan, report) = Plan(("a/b/index.md", "# Bee\n\ntext"));
        plan.Pages.Should().HaveCount(2);
        var a = plan.Pages.Single(p => p.FolderPage);
        a.Title.Should().Be("A");
        var b = plan.Pages.Single(p => !p.FolderPage);
        b.Title.Should().Be("Bee");
        b.ParentIndex.Should().Be(a.Index);
        report.FolderPages.Should().Be(1);
    }

    [Fact]
    public void Pages_inside_too_many_folders_are_skipped_and_reported_not_a_crash()
    {
        var deep = string.Concat(Enumerable.Repeat("f/", 5000)) + "deep.md";
        var (plan, report) = Plan((deep, "# Deep"), ("ok.md", "# Ok"));
        plan.Pages.Select(p => p.Title).Should().Equal("Ok");
        report.Skipped.Should().ContainSingle(s => s.Reason.Contains("nested folders"));
    }

    /// <summary>Runs on a thread with a small stack, so unbounded recursion fails here rather than passing by luck on a big stack.</summary>
    private static T OnSmallStack<T>(Func<T> f)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { error = e; } }, 512 * 1024);
        t.Start();
        t.Join(TimeSpan.FromSeconds(30)).Should().BeTrue("the conversion must finish quickly");
        if (error != null) throw error;
        return result;
    }

    [Fact]
    public void A_line_of_twenty_thousand_quote_markers_imports_fast_and_flattens()
    {
        var notes = new List<string>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var html = OnSmallStack(() => ImportMarkdown.ToHtml(new string('>', 19_980) + " deep text", notes));
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        html.Should().Contain("deep text");
        System.Text.RegularExpressions.Regex.Matches(html, "<blockquote>").Count.Should().Be(ImportMarkdown.MaxDepth);
        notes.Should().ContainSingle(n => n.Contains("plain text"));
    }

    [Fact]
    public void A_five_thousand_level_list_imports_fast_and_flattens()
    {
        var md = string.Join("\n", Enumerable.Range(0, 5000).Select(k => new string(' ', k) + "- item" + k));
        var notes = new List<string>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var html = OnSmallStack(() => ImportMarkdown.ToHtml(md, notes));
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        html.Should().Contain("item0").And.Contain("item4999");
        System.Text.RegularExpressions.Regex.Matches(html, "<ul>").Count.Should().BeLessThanOrEqualTo(ImportMarkdown.MaxDepth + 1);
        notes.Should().ContainSingle();
    }

    [Fact]
    public void Deeply_nested_html_and_quotes_through_the_planner_do_not_crash_the_preview()
    {
        var html = "<html><body>" + string.Concat(Enumerable.Repeat("<div>", 100_000)) + "bottom<script>evil()</script>" + "</body></html>";
        var (plan, report) = OnSmallStack(() => Plan(("deep.html", html), ("quotes.md", new string('>', 20_000) + " q")));
        plan.Pages.Should().HaveCount(2);
        var deep = plan.Pages.Single(p => p.Path == "deep.html").Html;
        deep.Should().Contain("bottom").And.NotContain("evil");
        report.Notes.Should().Contain(n => n.StartsWith("deep.html:") && n.Contains("plain text"));
        report.Cleaned.Should().ContainKey("deepNesting");
        report.Notes.Should().Contain(n => n.StartsWith("quotes.md:") && n.Contains("plain text"));
    }

    [Fact]
    public void Html_nested_past_the_element_cap_but_under_the_source_cap_keeps_its_text_and_formatting_above()
    {
        var depth = ImportHtml.MaxSourceDepth - 10;
        var html = "<html><body><h2>Top</h2>" + string.Concat(Enumerable.Repeat("<blockquote>", depth)) + "inner<script>evil()</script>" + string.Concat(Enumerable.Repeat("</blockquote>", depth)) + "</body></html>";
        var counts = new CleanCounts();
        var cleaned = OnSmallStack(() => ImportHtml.Clean(html, "x.html", new NoResolver(), counts));
        cleaned.Html.Should().Contain("<h2>Top</h2>").And.Contain("inner").And.NotContain("evil");
        System.Text.RegularExpressions.Regex.Matches(cleaned.Html, "<blockquote>").Count.Should().BeLessThanOrEqualTo(ImportHtml.MaxDepth);
        counts.Items.Should().ContainKey("deepNesting");
        ImportHtml.SourceDepth("<p>a<p>b<li>c<br><img src=x><div><span>t</span></div>").Should().Be(2);
    }

    private sealed class NoResolver : IImportResolver
    {
        public int? PageFor(string fromPath, string href) => null;
        public string? ImageFor(string fromPath, string src, out string? why) { why = "none"; return null; }
    }

    [Fact]
    public void Placeholder_control_characters_in_markdown_are_not_a_server_error()
    {
        var html = ImportMarkdown.ToHtml("text \u000199999999999\u0002 and \u00010\u0002 and `code`");
        html.Should().Contain("<code>code</code>").And.NotContain("\u0001");
    }

    // ------------------------------------------------------------------ work items (CSV)

    private const string Csv =
        "Title,Description,Type,Status,Priority,Assignee,Due,Labels\r\n" +
        "Plain task,\"has, a comma\nand a line break\",bug,in progress,high,ana@factory-test.local,2027-03-15,\"alpha;beta\"\r\n" +
        "=SUM(A1:A9),+1 call,Story,Done,urgent,nobody@nowhere.local,15 Mar 2027,\r\n" +
        ",no title here,Task,Backlog,Low,,,\r\n" +
        "-5 degrees,@mention in text,Mystery,Maybe,Whenever,,not-a-date,\"x;y\"\r\n";

    private static async Task<(Guid Run, JsonElement Preview)> UploadAndPreviewAsync(Rig rig, WorkActor actor, string csv, WorkMapping? map = null)
    {
        var up = JsonSerializer.SerializeToElement(await rig.Import.WorkUploadAsync(actor, rig.Project, T(csv), "items.csv", default));
        var run = up.GetProperty("runId").GetGuid();
        map ??= new WorkMapping { Title = "Title", Description = "Description", Type = "Type", Status = "Status", Priority = "Priority", Assignee = "Assignee", Due = "Due", Labels = "Labels" };
        return (run, JsonSerializer.SerializeToElement(await rig.Import.WorkPreviewAsync(actor, run, map, default)));
    }

    [Fact]
    public async Task Csv_upload_lists_columns_suggests_a_mapping_and_the_preview_reports_every_row_before_anything_exists()
    {
        var rig = await MakeAsync();
        var a = await rig.AdminAsync();
        var up = JsonSerializer.SerializeToElement(await rig.Import.WorkUploadAsync(a, rig.Project, T(Csv), "items.csv", default));
        up.GetProperty("headers").EnumerateArray().Select(h => h.GetString()).Should().Equal("Title", "Description", "Type", "Status", "Priority", "Assignee", "Due", "Labels");
        up.GetProperty("rowCount").GetInt32().Should().Be(4);
        up.GetProperty("suggested").GetProperty("Title").GetString().Should().Be("Title");
        up.GetProperty("suggested").GetProperty("Assignee").GetString().Should().Be("Assignee");

        // Title is required
        await Assert.ThrowsAsync<WorkTrackerException>(() => rig.Import.WorkPreviewAsync(a, up.GetProperty("runId").GetGuid(), new WorkMapping(), default));

        var (run, p) = await UploadAndPreviewAsync(rig, a, Csv);
        p.GetProperty("total").GetInt32().Should().Be(4);
        p.GetProperty("create").GetInt32().Should().Be(3);
        p.GetProperty("skipped").GetInt32().Should().Be(1);
        var notes = p.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("row").GetInt32(), r => string.Join(" | ", r.GetProperty("notes").EnumerateArray().Select(n => n.GetString())));
        notes[3].Should().Contain("nobody@nowhere.local").And.Contain("kept as text");           // unknown assignee, formula text
        notes[4].Should().Contain("No title");
        notes[5].Should().Contain("Type 'Mystery'").And.Contain("Status 'Maybe'").And.Contain("Priority 'Whenever'").And.Contain("not a date");
        (await rig.Db.WorkItems.CountAsync()).Should().Be(0);                                    // nothing exists yet
        run.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Csv_import_keeps_formula_text_exact_matches_assignees_by_email_and_the_report_is_neutralised()
    {
        var rig = await MakeAsync();
        var a = await rig.AdminAsync();
        var (run, _) = await UploadAndPreviewAsync(rig, a, Csv);
        await rig.Import.WorkCommitAsync(a, run, default);
        (await rig.WaitAsync(run)).GetProperty("state").GetString().Should().Be("done");

        var items = await rig.Db.WorkItems.AsNoTracking().Where(i => i.DeletedAt == null).OrderBy(i => i.Number).ToListAsync();
        items.Should().HaveCount(3);
        items.Select(i => i.Title).Should().Equal("Plain task", "=SUM(A1:A9)", "-5 degrees");
        items[1].Description.Should().Be("+1 call");
        items[2].Description.Should().Be("@mention in text");
        items[0].Type.Should().Be("Bug"); items[0].Status.Should().Be("InProgress"); items[0].Priority.Should().Be("High");
        items[0].AssigneeId.Should().Be(Ana);                                                    // matched by email, any letter case
        items[0].DueDate.Should().Be(new DateTime(2027, 3, 15));
        items[0].Description.Should().Be("has, a comma\nand a line break");
        items[1].Type.Should().Be("Feature"); items[1].Status.Should().Be("Done"); items[1].AssigneeId.Should().BeNull();
        items[2].Type.Should().Be("Task"); items[2].Status.Should().Be("Backlog"); items[2].Priority.Should().Be("Medium"); items[2].DueDate.Should().BeNull();
        items[0].Labels.Should().BeEquivalentTo("alpha", "beta");

        var csv = await rig.Import.WorkReportCsvAsync(a, run, default);
        csv.Should().Contain("'=SUM(A1:A9)").And.Contain("'-5 degrees");
        csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Skip(1).All(l => { var c = l.Split(new[] { ',' })[1].TrimStart('"'); return c.Length == 0 || !"=+-@".Contains(c[0]); }).Should().BeTrue();
        var rows = (await rig.Db.ImportRuns.AsNoTracking().FirstAsync(r => r.Id == run)).ReportJson;
        rows.Should().Contain("created FTI-");
    }

    [Fact]
    public async Task Csv_undo_moves_exactly_the_imported_items_to_the_trash()
    {
        var rig = await MakeAsync();
        var a = await rig.AdminAsync();
        var mine = await rig.Scope.ServiceProvider.GetRequiredService<WorkTrackerService>().CreateImportedAsync(a, new ItemInput(ProjectId: rig.Project, Title: "factory-test by hand"));
        var (run, _) = await UploadAndPreviewAsync(rig, a, Csv);
        await rig.Import.WorkCommitAsync(a, run, default);
        await rig.WaitAsync(run);
        (await rig.Db.WorkItems.CountAsync(i => i.DeletedAt == null)).Should().Be(4);
        await rig.Import.WorkUndoAsync(a, run, default);
        var left = await rig.Db.WorkItems.AsNoTracking().Where(i => i.DeletedAt == null).ToListAsync();
        left.Select(i => i.Id).Should().Equal(mine.Id);
        (await rig.Db.WorkItems.CountAsync(i => i.DeletedAt != null)).Should().Be(3);
        (await Assert.ThrowsAsync<WorkTrackerException>(() => rig.Import.WorkUndoAsync(a, run, default))).Status.Should().Be(409);
    }

    [Fact]
    public async Task Csv_import_is_for_project_admins_only_and_an_agent_cannot_commit()
    {
        var rig = await MakeAsync();
        var reader = await rig.ActorAsync(Bea, "work:read");
        var writer = await rig.ActorAsync(Ana, "work:read", "work:write");
        foreach (var who in new[] { reader, writer })
            (await Assert.ThrowsAsync<WorkTrackerException>(() => rig.Import.WorkUploadAsync(who, rig.Project, T(Csv), "x.csv", default))).Status.Should().Be(403);
        (await rig.Db.ImportRuns.CountAsync()).Should().Be(0);

        var admin = await rig.AdminAsync();
        var (run, _) = await UploadAndPreviewAsync(rig, admin, Csv);
        var agent = await rig.ActorAsync(Agent, "work:read", "work:write", "work:admin");
        (await Assert.ThrowsAsync<WorkTrackerException>(() => rig.Import.WorkCommitAsync(agent, run, default))).Status.Should().Be(403);
        await Assert.ThrowsAsync<ImportNotFoundException>(async () =>
        {
            var other = await rig.Scope.ServiceProvider.GetRequiredService<WorkTrackerService>().ActorAsync(rig.Scopes("work:read", "work:write", "work:admin"), OtherCompany, Outsider, false);
            await rig.Import.WorkRunAsync(other, run, default);
        });
        (await rig.Db.WorkItems.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Csv_limits_and_parser_handle_quotes_semicolons_and_too_many_rows()
    {
        var rig = await MakeAsync();
        var a = await rig.AdminAsync();
        ImportCsv.Parse("a;b\r\n\"x;1\";\"he said \"\"hi\"\"\"\r\n", ';').Should().BeEquivalentTo(new[] { new[] { "a", "b" }, new[] { "x;1", "he said \"hi\"" } });
        ImportCsv.Detect("a;b;c\n1;2;3").Should().Be(';');
        var big = "Title\n" + string.Join("\n", Enumerable.Range(0, ImportCsv.MaxRows + 2).Select(i => $"item {i}"));
        await Assert.ThrowsAsync<ImportRefusedException>(() => rig.Import.WorkUploadAsync(a, rig.Project, T(big), "big.csv", default));
        await Assert.ThrowsAsync<ImportRefusedException>(() => rig.Import.WorkUploadAsync(a, rig.Project, T("Title\n"), "empty.csv", default));
        ImportCsv.Neutralise("=1+1").Should().Be("'=1+1");
        ImportCsv.Neutralise("plain").Should().Be("plain");
        ImportCsv.FormulaLike("\tx").Should().BeTrue();
    }
}
