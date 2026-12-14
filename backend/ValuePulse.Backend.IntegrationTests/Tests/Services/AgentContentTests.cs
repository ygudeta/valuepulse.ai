using System.Security.Claims;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// AI agents writing documents, decks and wiki pages: who may, where it lands, stale updates, work item links and the
/// audit log. Real wiki, file and chat services on an in-memory database; files go to a temporary folder.
/// </summary>
public class AgentContentTests
{
    private const long Company = 10, Admin = 1, Business = 13, Tempo = 100, Mate = 101, Other = 102;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; set; } = Tempo;
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    private sealed class RecordingAudit : AccessEventLog
    {
        public RecordingAudit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public List<(string Kind, string Id, long? UserId, string Action, bool Allowed, string? Detail)> Events { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Events.Add((kind, resourceId, userId, action, allowed, detail));
            return Task.CompletedTask;
        }
    }

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public AgentContentService Svc = null!;
        public RecordingAudit Audit = null!;
        public Ctx Me = new();
        public long Message;
        public long PrivateMessage;

        public ClaimsPrincipal As(long userId, params string[] scopes)
        {
            Me.UserId = userId;
            if (scopes.Length == 0) scopes = new[] { "workiq:workiqAccess", "workiq:workiqFileCreate", "collabiq:collabAccess" };
            return new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test"));
        }

        public Task<AgentContentResult> Create(string kind, string markdown, long who = Tempo, string title = "factory-test", long? workItem = null) =>
            Svc.CreateAsync(kind, new AgentContentInput { Title = title, Markdown = markdown, WorkItem = workItem }, As(who), default);

        public Task<AgentContentResult> Update(string kind, string id, int version, string markdown, long who = Tempo, long? workItem = null) =>
            Svc.UpdateAsync(kind, id, new AgentContentInput { Version = version, Markdown = markdown, WorkItem = workItem }, As(who), default);

        public async Task<int> Written() => await Db.WorkIqFiles.CountAsync() + await Db.WikiPages.CountAsync() + await Db.WikiSpaces.CountAsync();
    }

    private static async Task<Rig> MakeAsync()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
        var sp = services.BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

        void Role(long id, string role, params string[] company) => db.Roles.Add(new RoleDB
        {
            Id = id, CompanyId = Company, Name = role, Status = "active", Note = "",
            Scopes = company.Length == 0 ? new() : new Dictionary<string, List<string>> { ["company"] = company.ToList() },
        });
        void User(long id, long role, string who, string kind = "user") => db.Users.Add(new UserDB
        {
            Id = id, RoleId = role, CompanyId = Company, Name = who, Email = $"u{id}@factory-test.local", Status = "active", Kind = kind,
        });
        Role(1, "Company admin", "companyUpdate");
        Role(2, "Agent · Product");
        Role(3, "Business user");
        Role(4, "Agent · Engineering");
        User(Admin, 1, "Olivia Owner");
        User(Business, 3, "Bea Business");
        User(Tempo, 2, "Tempo (AI agent)", "service");
        User(Mate, 2, "Mate (AI agent)", "service");
        User(Other, 4, "Forge (AI agent)", "service");

        var open = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "ai-factory", CreatedBy = Admin };
        var closed = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "board", Private = true, CreatedBy = Admin };
        db.CollabChannels.AddRange(open, closed);
        var message = new CollabMessageDb { ChannelId = open.Id, UserId = Admin, Body = "factory-test ticket" };
        var secret = new CollabMessageDb { ChannelId = closed.Id, UserId = Admin, Body = "factory-test private" };
        db.CollabMessages.AddRange(message, secret);
        await db.SaveChangesAsync();

        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WorkIq:LocalRoot"] = Path.Combine(Path.GetTempPath(), "factory-test-agent-" + name),
        }).Build();
        var files = new WorkIqService(db, config, null!, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance));
        var wiki = new WikiService(db, scopes, NullLogger<WikiService>.Instance);
        var hub = sp.GetRequiredService<IHubContext<CollabHub>>();
        var chat = new CollabChatService(db, hub, files, new CollabChatIndexer(scopes, NullLogger<CollabChatIndexer>.Instance), sp);
        var rig = new Rig { Db = db, Audit = new RecordingAudit(db), Message = message.Id, PrivateMessage = secret.Id };
        rig.Svc = new AgentContentService(db, files, wiki, chat, rig.Audit, rig.Me);
        return rig;
    }

    private const string Page = "# How it works\n\nTeams and **agents**.\n\n- one\n- two\n\n| Who | What |\n|---|---|\n| Tempo | writes |";
    private const string TwoSlides = "# Org chart\n\n- people\n- agents\n---\n# Next steps\n\nReview it.";

    [Theory]
    [InlineData(Admin)]
    [InlineData(Business)]
    public async Task People_get_403_on_every_operation_and_nothing_is_written(long person)
    {
        var rig = await MakeAsync();
        foreach (var kind in new[] { "document", "deck", "wiki_page" })
            (await rig.Invoking(r => r.Create(kind, "text", person)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Invoking(r => r.Update("document", Guid.NewGuid().ToString(), 1, "text", person)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Written()).Should().Be(0);
        rig.Audit.Events.Should().HaveCount(4).And.OnlyContain(e => !e.Allowed && e.UserId == person);
    }

    [Fact]
    public async Task An_agent_without_the_create_permission_is_refused()
    {
        var rig = await MakeAsync();
        var call = () => rig.Svc.CreateAsync("document", new AgentContentInput { Title = "t", Markdown = "m" }, rig.As(Tempo, "workiq:workiqAccess"), default);
        (await call.Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Written()).Should().Be(0);
    }

    [Fact]
    public async Task The_team_space_and_folder_are_made_once_and_shared_with_the_team_and_admins_only()
    {
        var rig = await MakeAsync();
        await rig.Create("wiki_page", Page);
        await rig.Create("wiki_page", Page, Mate);
        await rig.Create("deck", TwoSlides);
        await rig.Create("document", Page, Mate);

        var space = rig.Db.WikiSpaces.Single();
        space.Name.Should().Be("Agent · Product");
        rig.Db.WikiSpaceMembers.Single().Should().Match<WikiSpaceMemberDb>(m => m.GroupRoleId == 2 && m.Role == "editor");
        var folder = rig.Db.WorkIqFiles.Single(f => f.Kind == "folder");
        folder.Name.Should().Be("Agent · Product");
        folder.PublicToken.Should().BeNull();
        rig.Db.WorkIqShares.Where(s => s.FileId == folder.Id).ToList().Select(s => (s.UserId, s.Role))
            .Should().BeEquivalentTo(new[] { (Admin, "owner"), (Mate, "editor") });
        rig.Db.WorkIqFiles.Where(f => f.Kind != "folder").ToList().Should().OnlyContain(f => f.ParentId == folder.Id && f.PublicToken == null);
        rig.Db.WorkIqFiles.Single(f => f.Kind == "presentation").OwnerUserId.Should().Be(Tempo);
    }

    [Fact]
    public async Task A_deck_has_exactly_one_slide_per_part_titled_from_its_first_heading()
    {
        var rig = await MakeAsync();
        var made = await rig.Create("deck", TwoSlides);
        made.Slides.Should().Be(2);

        var deck = AgentOfficeFiles.Deck("t", AgentMarkdown.SplitSlides(TwoSlides));
        deck.Slides.Select(s => s.Title).Should().Equal("Org chart", "Next steps");
        using var pptx = PresentationDocument.Open(new MemoryStream(AgentOfficeFiles.Pptx("t", AgentMarkdown.SplitSlides(TwoSlides), "Tempo (AI agent)")), false);
        pptx.PresentationPart!.SlideParts.Should().HaveCount(2);

        // every bullet stays: nothing is dropped to fit a layout
        var many = AgentOfficeFiles.Deck("t", new[] { "# Many\n" + string.Join("\n", Enumerable.Range(1, 12).Select(i => $"- item {i}")) });
        many.Slides.Single().Bullets.Should().HaveCount(12);
    }

    [Fact]
    public async Task Raw_html_is_text_unsafe_links_are_dropped_and_in_app_links_stay()
    {
        var rig = await MakeAsync();
        var made = await rig.Create("wiki_page", "<script>alert(1)</script>\n\n[bad](javascript:alert(1)) [data](data:text/html,x) [other](//evil.test) [ok](https://example.test) [app](/workiq)\n\n```\n<b>code</b>\n```");
        var html = rig.Db.WikiPages.Single(p => p.Id == long.Parse(made.Id)).ContentHtml;
        html.Should().NotContain("<script").And.Contain("&lt;script&gt;").And.Contain("&lt;b&gt;code");
        html.Should().NotContain("javascript:").And.NotContain("data:text").And.NotContain("evil.test");
        html.Should().Contain("href=\"https://example.test\"").And.Contain("href=\"/workiq\"");
    }

    [Fact]
    public async Task Markdown_becomes_headings_lists_and_tables()
    {
        var html = AgentMarkdown.Html(Page);
        html.Should().Contain("<h2>How it works</h2>").And.Contain("<strong>agents</strong>")
            .And.Contain("<ul><li>one</li><li>two</li></ul>").And.Contain("<th>Who</th>").And.Contain("<td>writes</td>");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Oversized_input_is_400_and_nothing_is_written()
    {
        var rig = await MakeAsync();
        var big = new string('a', AgentContentService.MaxMarkdown + 1);
        var slides = string.Join("\n---\n", Enumerable.Range(0, 51).Select(i => "# s" + i));
        foreach (var (kind, markdown) in new[] { ("document", big), ("wiki_page", big), ("deck", slides) })
            (await rig.Invoking(r => r.Create(kind, markdown)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(400);
        (await rig.Written()).Should().Be(0);
    }

    [Theory]
    [InlineData("document")]
    [InlineData("deck")]
    [InlineData("wiki_page")]
    public async Task A_stale_update_is_409_with_the_current_version_and_another_team_is_403(string kind)
    {
        var rig = await MakeAsync();
        var made = await rig.Create(kind, "# first\n\ntext");
        var updated = await rig.Update(kind, made.Id, made.Version, "# second\n\ntext");
        updated.Version.Should().Be(made.Version + 1);

        var stale = (await rig.Invoking(r => r.Update(kind, made.Id, made.Version, "# lost")).Should().ThrowAsync<AgentContentException>()).Which;
        stale.Status.Should().Be(409);
        stale.Version.Should().Be(updated.Version);

        (await rig.Invoking(r => r.Update(kind, made.Id, updated.Version, "# theirs", Other)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        // a team mate can
        (await rig.Update(kind, made.Id, updated.Version, "# third", Mate)).Version.Should().Be(updated.Version + 1);
    }

    [Fact]
    public async Task A_work_item_the_agent_cannot_see_is_404_and_nothing_is_made()
    {
        var rig = await MakeAsync();
        foreach (var item in new[] { 999_999L, rig.PrivateMessage })
            foreach (var kind in new[] { "document", "deck", "wiki_page" })
                (await rig.Invoking(r => r.Create(kind, "x", workItem: item)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(404);
        (await rig.Written()).Should().Be(0);
    }

    [Fact]
    public async Task Linking_adds_one_card_each_leaves_the_text_and_is_audited_without_content()
    {
        var rig = await MakeAsync();
        var page = await rig.Create("wiki_page", "SECRETBODY", title: "factory-test page", workItem: rig.Message);
        var deck = await rig.Create("deck", "# SECRETBODY", title: "factory-test deck", workItem: rig.Message);
        await rig.Update("wiki_page", page.Id, page.Version, "SECRETBODY again", workItem: rig.Message);

        var message = rig.Db.CollabMessages.AsNoTracking().Single(m => m.Id == rig.Message);
        message.Body.Should().Be("factory-test ticket");
        var links = JsonSerializer.Deserialize<List<CollabLink>>(message.Links!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        links.Select(l => (l.Kind, l.Id)).Should().Equal(("wiki_page", page.Id), ("file", deck.Id));

        rig.Audit.Events.Select(e => e.Action).Should().Equal("agent.create", "agent.link", "agent.create", "agent.link", "agent.update");
        rig.Audit.Events.Should().OnlyContain(e => e.UserId == Tempo && e.Allowed && !e.Detail!.Contains("SECRETBODY"));
    }

    [Theory]
    [InlineData("user", "Pat Person")]
    [InlineData("user", "Pat Person (AI agent)")] // only the account kind tells this one from an agent
    [InlineData("service", "Nightly sync")]       // only the name does
    public async Task Holding_an_agent_role_is_not_enough(string kind, string name)
    {
        var rig = await MakeAsync();
        rig.Db.Users.Add(new UserDB { Id = 200, RoleId = 2, CompanyId = Company, Name = name, Email = "u200@factory-test.local", Status = "active", Kind = kind });
        await rig.Db.SaveChangesAsync();

        foreach (var content in new[] { "document", "deck", "wiki_page" })
            (await rig.Invoking(r => r.Create(content, "text", 200)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Invoking(r => r.Update("document", Guid.NewGuid().ToString(), 1, "text", 200)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Written()).Should().Be(0);
    }

    /// <summary>A table of this many columns in the header and this many one-cell rows under it.</summary>
    private static string Table(int columns, int rows) =>
        "|" + string.Concat(Enumerable.Repeat("h|", columns)) + "\n" + string.Concat(Enumerable.Repeat("|a|\n", rows));

    [Theory]
    [InlineData("document")]
    [InlineData("deck")]
    [InlineData("wiki_page")]
    public async Task A_table_too_wide_or_too_large_once_padded_is_400_and_nothing_is_written(string kind)
    {
        var rig = await MakeAsync();
        var tooWide = Table(31, 1);
        var tooManyCells = Table(30, 200); // 6,030 cells once every row is as wide as the header
        var tooManyTogether = string.Join("\n", Enumerable.Repeat(Table(30, 99), 2)); // 3,000 each
        foreach (var markdown in new[] { tooWide, tooManyCells, tooManyTogether })
            (await rig.Invoking(r => r.Create(kind, markdown)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(400);
        (await rig.Written()).Should().Be(0);

        var made = await rig.Create(kind, Table(30, 99)); // inside both limits
        (await rig.Invoking(r => r.Update(kind, made.Id, made.Version, tooManyCells)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(400);
    }

    [Fact]
    public async Task Access_a_person_removed_from_the_team_folder_stays_removed()
    {
        var rig = await MakeAsync();
        await rig.Create("document", "text");
        var folder = rig.Db.WorkIqFiles.Single(f => f.Kind == "folder").Id;
        rig.Db.WorkIqShares.RemoveRange(rig.Db.WorkIqShares.Where(s => s.FileId == folder));
        await rig.Db.SaveChangesAsync();
        var files = await rig.Db.WorkIqFiles.CountAsync();

        foreach (var kind in new[] { "document", "deck" })
            (await rig.Invoking(r => r.Create(kind, "text", Mate)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        (await rig.Db.WorkIqFiles.CountAsync()).Should().Be(files);

        await rig.Create("document", "text"); // the agent that owns the folder still writes, without sharing it again
        rig.Db.WorkIqShares.Where(s => s.FileId == folder).Should().BeEmpty();
        rig.Audit.Events.Count(e => !e.Allowed && e.UserId == Mate).Should().Be(2);
    }

    [Fact]
    public async Task An_agent_that_joins_later_writes_only_once_a_person_shares_the_team_folder()
    {
        var rig = await MakeAsync();
        await rig.Create("document", "text");
        rig.Db.Users.Add(new UserDB { Id = 201, RoleId = 2, CompanyId = Company, Name = "Nova (AI agent)", Email = "u201@factory-test.local", Status = "active", Kind = "service" });
        await rig.Db.SaveChangesAsync();
        var folder = rig.Db.WorkIqFiles.Single(f => f.Kind == "folder").Id;

        (await rig.Invoking(r => r.Create("document", "text", 201)).Should().ThrowAsync<AgentContentException>()).Which.Status.Should().Be(403);
        rig.Db.WorkIqShares.Any(s => s.FileId == folder && s.UserId == 201).Should().BeFalse();

        rig.Db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = Company, FileId = folder, UserId = 201, Role = "editor", CreatedBy = Admin });
        await rig.Db.SaveChangesAsync();
        (await rig.Create("document", "text", 201)).Version.Should().Be(1);
    }

    /// <summary>One /mcp tools/call as the agent; the tool's JSON answer and whether it was an error.</summary>
    private static async Task<(JsonElement Answer, bool IsError)> CallToolAsync(Rig rig, string tool, object arguments)
    {
        var services = new ServiceCollection().AddSingleton<AccessEventLog>(rig.Audit).AddSingleton(rig.Svc).BuildServiceProvider();
        var mcp = new OntologyMcpController(null!, null!, null!, null!, null!, null!, rig.Me)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services, User = rig.As(Tempo) } },
        };
        var body = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
        var result = JsonDocument.Parse(((ContentResult)await mcp.Post(body, default)).Content!).RootElement.GetProperty("result");
        return (JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement, result.GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task Content_tools_called_over_mcp_keep_what_was_written_out_of_the_audit_log()
    {
        var rig = await MakeAsync();
        var parent = await rig.Create("wiki_page", "parent", title: "factory-test parent");
        rig.Audit.Events.Clear();

        var (page, createFailed) = await CallToolAsync(rig, "create_wiki_page",
            new { title = "factory-test child", markdown = "SECRETBODY", parent_id = long.Parse(parent.Id), work_item = rig.Message });
        createFailed.Should().BeFalse();
        var id = page.GetProperty("id").GetString()!;
        var version = page.GetProperty("version").GetInt32();
        rig.Db.WikiPages.AsNoTracking().Single(p => p.Id == long.Parse(id)).ParentId.Should().Be(long.Parse(parent.Id));
        rig.Db.CollabMessages.AsNoTracking().Single(m => m.Id == rig.Message).Links.Should().Contain(id);

        var (updated, updateFailed) = await CallToolAsync(rig, "update_document",
            new { kind = "wiki_page", id, version, markdown = "SECRETBODY again" });
        updateFailed.Should().BeFalse();
        updated.GetProperty("version").GetInt32().Should().Be(version + 1);

        var (stale, staleFailed) = await CallToolAsync(rig, "update_document", new { kind = "wiki_page", id, version, markdown = "SECRETBODY late" });
        staleFailed.Should().BeTrue();
        stale.GetProperty("status").GetInt32().Should().Be(409);
        stale.GetProperty("version").GetInt32().Should().Be(version + 1);

        var calls = rig.Audit.Events.Where(e => e.Action.StartsWith("mcp.")).ToList();
        calls.Select(e => e.Action).Should().Equal("mcp.create_wiki_page", "mcp.update_document", "mcp.update_document");
        calls[0].Detail.Should().Contain("factory-test child").And.Contain("parent_id").And.Contain("work_item");
        calls[1].Detail.Should().Contain("\"version\"").And.Contain("wiki_page");
        rig.Audit.Events.Should().OnlyContain(e => !e.Detail!.Contains("SECRETBODY") && !e.Detail.Contains("markdown"));
    }

    [Fact]
    public async Task The_mcp_server_lists_the_four_tools()
    {
        var mcp = new OntologyMcpController(null!, null!, null!, null!, null!, null!, new Ctx());
        var body = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        var json = ((ContentResult)await mcp.Post(body, default)).Content!;
        foreach (var tool in new[] { "create_document", "update_document", "create_deck", "create_wiki_page", "list_products" })
            json.Should().Contain($"\"{tool}\"");
    }
}
