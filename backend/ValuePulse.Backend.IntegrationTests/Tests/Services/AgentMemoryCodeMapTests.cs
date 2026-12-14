using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.CodeMaps;
using ValuePulse.Backend.API.Services.Memory;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Agent memory and code maps: who sees what, what a person edited stays, and what a refresh reports. In-memory database, a real local repository.</summary>
public sealed class AgentMemoryCodeMapTests : IDisposable
{
    private const long Company = 5100, Owner = 5101, Viewer = 5102, Admin = 5103, Atlas = 5104, Nova = 5105, Role = 5110;
    private readonly string _demo = Path.Combine(Path.GetTempPath(), "vp-codemap-test-" + Guid.NewGuid().ToString("N"));
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AgentMemoryService _memory;
    private readonly CodeMapService _maps;
    private readonly WikiService _wiki;

    private static readonly MemoryCaller Agent = new(Company, Atlas, true, false), OtherAgent = new(Company, Nova, true, false),
        Person = new(Company, Owner, false, false), Outsider = new(Company, Viewer, false, false), CompanyAdmin = new(Company, Admin, false, true);

    private sealed class DevEnv : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "test";
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    public AgentMemoryCodeMapTests()
    {
        Directory.CreateDirectory(_demo);
        _db.Roles.Add(new RoleDB { Id = Role, CompanyId = Company, Name = "Analyst", Status = "active", Note = "", Scopes = new() });
        foreach (var (id, name, kind) in new[] { (Owner, "Olive Owner", "person"), (Viewer, "Bea Business", "person"), (Admin, "Ada Admin", "person"),
                     (Atlas, "Atlas (AI agent)", "service"), (Nova, "Nova (AI agent)", "service") })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Kind = kind, Status = "active", RoleId = Role });
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Atlas, OwnerUserId = Owner });
        _db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = Nova, OwnerUserId = Owner });
        _db.SaveChanges();
        var audit = new AccessEventLog(_db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CodeMaps:DemoFolder"] = _demo }).Build();
        _wiki = new WikiService(_db, null!, NullLogger<WikiService>.Instance);
        _memory = new AgentMemoryService(_db, audit);
        _maps = new CodeMapService(_db, _wiki, new GitRepo(config, new DevEnv()), audit, new EphemeralDataProtectionProvider(), NullLogger<CodeMapService>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_demo, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private static MemoryPayload Note(string title, string text, params MemoryLink[] links) => new(null, title, "gotcha", text, new() { "Billing" }, links.ToList(), "factory-test task");
    private static async Task<int> Status(Func<Task> f) { try { await f(); return 200; } catch (WorkIqException ex) { return ex.Status; } }

    [Fact]
    public async Task A_memory_is_seen_by_its_agent_owner_and_admin_only()
    {
        var id = J(await _memory.CreateAsync(Agent, Note("Invoice rounding", "Round per line, not on the total."), default)).GetProperty("id").GetInt64();

        Assert.Single(await _memory.ListAsync(Agent, null, "rounding", null, false, default));
        Assert.Single(await _memory.ListAsync(Person, Atlas, null, "billing", false, default));
        Assert.Single(await _memory.ListAsync(CompanyAdmin, Atlas, null, null, false, default));
        Assert.Equal(404, await Status(() => _memory.GetAsync(OtherAgent, id, default)));
        Assert.Equal(404, await Status(() => _memory.GetAsync(Outsider, id, default)));
        Assert.Empty(await _memory.ListAsync(OtherAgent, null, "rounding", null, false, default));
        Assert.Empty(await _memory.AgentsAsync(Outsider, default));
    }

    [Fact]
    public async Task A_persons_edit_stays_and_the_agents_change_becomes_a_suggestion()
    {
        var id = J(await _memory.CreateAsync(Agent, Note("Invoice rounding", "Round on the total."), default)).GetProperty("id").GetInt64();
        await _memory.UpdateAsync(Person, id, new(null, null, null, "Round per line.", null, null, null), default);

        var after = J(await _memory.UpdateAsync(Agent, id, new(null, null, null, "Round on the total again.", null, null, null), default));

        Assert.Equal("Round per line.", after.GetProperty("text").GetString());
        Assert.Equal("Olive Owner", after.GetProperty("editedBy").GetString());
        Assert.Equal("Round on the total again.", after.GetProperty("suggestion").GetProperty("text").GetString());
        Assert.Equal(403, await Status(() => _memory.DecideAsync(Agent, id, true, default)));
    }

    [Fact]
    public async Task Recall_gives_the_matching_notes_keeps_a_receipt_and_skips_deleted_ones()
    {
        var id = J(await _memory.CreateAsync(Agent, Note("Invoice rounding", "Round per line."), default)).GetProperty("id").GetInt64();
        await _memory.CreateAsync(Agent, new(null, "Holiday rota", "decision", "Swap on Fridays.", new(), new(), null), default);

        var got = J(await _memory.RecallAsync(Agent, "Fix invoice totals", default));

        Assert.Equal("Invoice rounding", Assert.Single(got.GetProperty("notes").EnumerateArray()).GetProperty("title").GetString());
        var read = J(Assert.Single(await _memory.ReadsAsync(Person, Atlas, default)));
        Assert.Equal("Fix invoice totals", read.GetProperty("task").GetString());
        Assert.Contains(await _db.AccessEvents.ToListAsync(), e => e.Action == "memory.recall" && e.UserId == Atlas);

        await _memory.DeleteAsync(Person, id, default);
        Assert.Equal(0, J(await _memory.RecallAsync(Agent, "Fix invoice totals", default)).GetProperty("matched").GetInt32());
        await _memory.RestoreAsync(Person, id, default);
        Assert.Equal(1, J(await _memory.RecallAsync(Agent, "Fix invoice totals", default)).GetProperty("matched").GetInt32());
    }

    [Theory]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nabc")]
    [InlineData("use ghp_abcdefghijklmnopqrstuvwxyz012345")]
    [InlineData("password = hunter2hunter2")]
    [InlineData("DB_PASSWORD=hunter2hunter2")]
    [InlineData("export AWS_SECRET_ACCESS_KEY=factoryTestNotARealKey0123456789")]
    [InlineData("{\"password\": \"hunter2hunter2\"}")]
    [InlineData("'db_password': 'hunter2hunter2'")]
    [InlineData("\"SecretAccessKey\" : \"factoryTestNotARealKey0123456789\"")]
    [InlineData("\"clientSecret\":\"factory-test-value\"")]
    public async Task A_note_holding_a_secret_is_refused_and_not_stored(string text)
    {
        Assert.Equal(400, await Status(() => _memory.CreateAsync(Agent, Note("Login", text), default)));
        Assert.Empty(await _db.AgentMemories.ToListAsync());
    }

    [Theory]
    [InlineData("The DB_PASSWORD variable is set by the deployment.")]
    [InlineData("Password: ask the owner.")]
    [InlineData("{\"password\": \"\"}")]
    public void Talking_about_a_password_is_not_a_secret(string text) => Assert.Null(SecretScan.Find(text));

    [Fact]
    public async Task Viewing_notes_or_receipts_in_bulk_is_audited_without_their_content()
    {
        await _memory.CreateAsync(Agent, Note("Invoice rounding", "Round per line."), default);

        await _memory.ListAsync(Person, Atlas, "rounding", null, false, default);
        await _memory.ListAsync(CompanyAdmin, Atlas, null, null, true, default);
        await _memory.ReadsAsync(CompanyAdmin, Atlas, default);
        Assert.Equal(404, await Status(() => _memory.ListAsync(Outsider, Atlas, null, null, false, default)));

        var views = (await _db.AccessEvents.ToListAsync()).Where(e => e.ResourceKind == "agentmemory").OrderBy(e => e.Id).ToList();
        Assert.Equal(new[] { $"{Owner} memory.list", $"{Admin} memory.list", $"{Admin} memory.receipts" }, views.Select(e => $"{e.UserId} {e.Action}"));
        Assert.All(views, e => { Assert.Equal(Atlas.ToString(), e.ResourceId); Assert.Null(e.Detail); });
    }

    [Theory]
    [InlineData("http://example.com/repo.git")]
    [InlineData("https://127.0.0.1/repo.git")]
    [InlineData("https://10.1.2.3/repo.git")]
    [InlineData("https://[::1]/repo.git")]
    [InlineData("file:///etc")]
    [InlineData("/etc")]
    public async Task Addresses_that_are_not_public_https_are_refused(string url) =>
        Assert.Equal(400, await Status(() => _maps.ConnectAsync(Company, Owner, new(null, url, null, null), default)));

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("fd00::1", false)]
    public void Only_public_addresses_count(string ip, bool expected) => Assert.Equal(expected, GitRepo.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public async Task A_server_without_git_gives_a_readable_reason()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_demo, "factory-test-no-git")).FullName;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CodeMaps:DemoFolder"] = _demo }).Build();
        var git = new GitRepo(config, new DevEnv()) { Executable = "factory-test-no-such-git" };

        var ex = await Assert.ThrowsAsync<WorkIqException>(() => git.HeadAsync(repo, "main", null, default));

        Assert.Contains("Git is not installed", ex.Message);
    }

    [Fact]
    public async Task An_editor_is_offered_people_and_AI_agents_but_no_other_accounts()
    {
        _db.Users.Add(new UserDB { Id = 5106, CompanyId = Company, Name = "Atlas sync job", Email = "u5106@factory-test.local", Kind = "service", Status = "active", RoleId = Role });
        _db.Users.Add(new UserDB { Id = 5107, CompanyId = Company, Name = "Atlas Support", Email = "u5107@factory-test.local", Kind = "support", Status = "active", RoleId = Role });
        _db.Users.Add(new UserDB { Id = 5108, CompanyId = Company + 1, Name = "Atlas Elsewhere (AI agent)", Email = "u5108@factory-test.local", Kind = "service", Status = "active", RoleId = Role });
        await _db.SaveChangesAsync();
        var id = J(await _maps.ConnectAsync(Company, Owner, new("factory-test shop", Directory.CreateDirectory(Path.Combine(_demo, "factory-test-share")).FullName, "main", null), default)).GetProperty("id").GetInt64();

        var offered = J(await _maps.CandidatesAsync(Company, Owner, id, "atlas", default));

        Assert.Equal(Atlas, Assert.Single(offered.EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(Viewer, Assert.Single(J(await _maps.CandidatesAsync(Company, Owner, id, "bea", default)).EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(404, await Status(() => _maps.CandidatesAsync(Company, Viewer, id, "atlas", default)));
        await _maps.SetAccessAsync(Company, Owner, id, new() { new(Viewer, null, "viewer") }, default);
        Assert.Equal(403, await Status(() => _maps.CandidatesAsync(Company, Viewer, id, "atlas", default)));
    }

    /// <summary>Stands in for a Git server over HTTPS: answers the two requests with the local Git program, and keeps what was asked.</summary>
    private sealed class FakeGitServer(string repo, HttpStatusCode? refuse = null) : HttpMessageHandler
    {
        public readonly List<(string Url, string? Auth)> Asked = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            if (refuse is { } status) return new HttpResponseMessage(status) { Headers = { Location = new Uri("https://10.0.0.1/elsewhere") } };
            var psi = new ProcessStartInfo("git") { RedirectStandardInput = true, RedirectStandardOutput = true };
            psi.ArgumentList.Add("upload-pack");
            psi.ArgumentList.Add("--stateless-rpc");
            if (request.Method == HttpMethod.Get) psi.ArgumentList.Add("--advertise-refs");
            psi.ArgumentList.Add(repo);
            using var process = Process.Start(psi)!;
            var output = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, ct);
            if (request.Content != null) await process.StandardInput.BaseStream.WriteAsync(await request.Content.ReadAsByteArrayAsync(ct), ct);
            process.StandardInput.Close();
            await copy;
            await process.WaitForExitAsync(ct);
            var body = output.ToArray();
            // a real server starts the ref list with the service name
            if (request.Method == HttpMethod.Get) body = System.Text.Encoding.ASCII.GetBytes("001e# service=git-upload-pack\n0000").Concat(body).ToArray();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }
    }

    private string Output(string repo, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text;
    }

    private GitRepo Remote(FakeGitServer server) =>
        new(new ConfigurationBuilder().Build(), new DevEnv()) { Executable = "factory-test-no-such-git", Handler = () => server };

    [Fact]
    public async Task An_https_repository_is_read_without_a_Git_program_on_the_server()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_demo, "factory-test-remote")).FullName;
        Git(repo, "init", "-q", "-b", "main");
        // one large file changed many times, so the pack holds deltas, and more commits than are downloaded
        var lines = Enumerable.Range(0, 400).Select(i => $"public class Thing{i} {{ /* {Guid.NewGuid():N} */ }}").ToList();
        for (var i = 0; i < 55; i++)
        {
            lines[i] = $"public class Changed{i} {{ }}";
            Commit(repo, $"change {i}", ("billing/deep/Things.cs", string.Join("\n", lines)), ($"notes/n{i % 3}.md", $"note {i}\n"));
        }
        var server = new FakeGitServer(repo);
        const string url = "https://8.8.8.8/factory-test/shop.git";

        var head = await Remote(server).HeadAsync(url, "main", "factory-test-token", default);
        var got = await Remote(server).ReadAsync(url, "main", "factory-test-token", p => p.EndsWith(".cs"), default);

        Assert.Equal(Output(repo, "rev-parse", "HEAD").Trim(), head);
        Assert.Equal(head, got.Commit);
        var listed = Output(repo, "ls-tree", "-r", "-l", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Select(f => $"{f[4]} {f[2]} {f[3]}");
        Assert.Equal(listed, got.Files.Select(f => $"{f.Path} {f.Sha} {f.Size}"));
        Assert.Equal(string.Join("\n", lines), got.Files.Single(f => f.Path == "billing/deep/Things.cs").Text);
        Assert.Null(got.Files.First(f => f.Path.EndsWith(".md")).Text);
        Assert.Equal(50, got.History.Count);
        Assert.Equal("change 54", got.History[0].Subject);
        Assert.Equal(new[] { "billing/deep/Things.cs", "notes/n0.md" }, got.History[0].Files);
        Assert.Empty(got.History[^1].Files); // the oldest one downloaded: what it changed is not known
        Assert.All(server.Asked, a => Assert.StartsWith(url + "/", a.Url));
        Assert.All(server.Asked, a => Assert.Equal("Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("x-access-token:factory-test-token")), a.Auth));
        var missing = await Assert.ThrowsAsync<WorkIqException>(() => Remote(server).HeadAsync(url, "other", null, default));
        Assert.Contains("no branch named other", missing.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "refused the sign-in")]
    [InlineData(HttpStatusCode.Found, "could not be reached")]
    [InlineData(HttpStatusCode.OK, "could not be reached")]
    public async Task A_server_that_refuses_redirects_or_sends_rubbish_gives_a_readable_reason(HttpStatusCode status, string reason)
    {
        var server = new FakeGitServer(_demo, status);

        var ex = await Assert.ThrowsAsync<WorkIqException>(() => Remote(server).HeadAsync("https://8.8.8.8/shop.git", "main", null, default));

        Assert.Contains(reason, ex.Message);
        Assert.Single(server.Asked); // a redirect is not followed
    }

    [Fact]
    public async Task The_background_check_picks_up_a_new_commit_even_when_another_map_cannot_be_checked()
    {
        async Task<long> Connected(string name)
        {
            var repo = Directory.CreateDirectory(Path.Combine(_demo, name)).FullName;
            Git(repo, "init", "-q", "-b", "main");
            Commit(repo, "first", ("stock/Program.cs", "public class Stock { }"));
            var id = J(await _maps.ConnectAsync(Company, Owner, new(name, repo, "main", null), default)).GetProperty("id").GetInt64();
            await _maps.RefreshAsync(Company, Owner, id, default);
            return id;
        }
        var broken = await Connected("factory-test-broken");
        var good = await Connected("factory-test-good");
        Commit(Path.Combine(_demo, "factory-test-good"), "factory-test automatic pickup", ("stock/Program.cs", "public class Stock { }\npublic class Shelf { }"));
        foreach (var map in await _db.CodeMaps.ToListAsync())
        {
            // the broken one is due first, with a saved token that can no longer be read
            map.LastCheckedAt = DateTime.UtcNow.AddMinutes(map.Id == broken ? -20 : -10);
            if (map.Id == broken) map.TokenProtected = "factory-test-unreadable";
        }
        await _db.SaveChangesAsync();
        var services = new ServiceCollection().AddSingleton(_db).AddSingleton(_maps).BuildServiceProvider();

        await new CodeMapWorker(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CodeMapWorker>.Instance).CheckDueAsync(default);

        var after = J(await _maps.GetAsync(Company, Owner, good, default));
        Assert.Contains("factory-test automatic pickup", after.GetProperty("lastRefresh").GetRawText());
        var stuck = await _db.CodeMaps.AsNoTracking().SingleAsync(m => m.Id == broken);
        Assert.Equal("failed", stuck.Status);
        Assert.Contains("read token", stuck.Error);
    }

    private void Git(string repo, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-c", "user.name=factory-test", "-c", "user.email=factory-test@factory-test.local", "-c", "commit.gpgsign=false" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private void Commit(string repo, string message, params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, path))!);
            File.WriteAllText(Path.Combine(repo, path), text);
        }
        Git(repo, "add", "-A");
        Git(repo, "commit", "-q", "-m", message);
    }

    private static string Change(JsonElement map, string title) =>
        map.GetProperty("lastRefresh").GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("title").GetString() == title).GetProperty("change").GetString()!;

    [Fact]
    public async Task A_refresh_maps_the_repository_reports_changes_keeps_edits_and_follows_the_access_list()
    {
        var repo = Path.Combine(_demo, "factory-test-shop");
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q", "-b", "main");
        Commit(repo, "first", ("billing/Invoice.cs", "using shop.stock;\npublic class Invoice { }"), ("stock/Program.cs", "public class Stock { }"));

        var id = J(await _maps.ConnectAsync(Company, Owner, new("factory-test shop", repo, "main", null), default)).GetProperty("id").GetInt64();
        var first = J(await _maps.RefreshAsync(Company, Owner, id, default));
        Assert.Equal("ok", first.GetProperty("map").GetProperty("status").GetString());
        foreach (var title in new[] { "Architecture", "Main flows", "Module: billing", "Module: stock" }) Assert.Equal("added", Change(first, title));

        // the list governs the space and its pages: no admin override, then read-only once added
        var space = first.GetProperty("map").GetProperty("spaceId").GetInt64();
        var pages = await _db.CodeMapPages.AsNoTracking().ToListAsync();
        var billing = pages.Single(p => p.Key == "module:billing").WikiPageId;
        Assert.Empty(await _wiki.VisiblePagesAsync(Company, Viewer, pages.Select(p => p.WikiPageId), default));
        Assert.DoesNotContain(await _wiki.SpacesAsync(Company, Admin, true, default), s => s.Id == space);
        Assert.Equal(404, await Status(() => _maps.GetAsync(Company, Viewer, id, default)));
        await _maps.SetAccessAsync(Company, Owner, id, new() { new(Viewer, null, "viewer"), new(Atlas, null, "viewer") }, default);
        Assert.Single(await _wiki.VisiblePagesAsync(Company, Viewer, new[] { billing }, default));
        Assert.Equal(403, await Status(() => _maps.RefreshAsync(Company, Viewer, id, default)));
        Assert.Equal(403, await Status(() => _wiki.SavePageAsync(Company, Viewer, false, billing, null, "<p>x</p>", null, null, null, null, false, default)));

        var note = J(await _memory.CreateAsync(Agent, Note("Invoice class", "Keep it small.", new MemoryLink("repo", "billing/Invoice.cs", id)), default)).GetProperty("id").GetInt64();
        await _wiki.SavePageAsync(Company, Owner, false, billing, null, "<p>Written by a person.</p>", null, null, null, null, false, default);
        Commit(repo, "change billing, add mail", ("billing/Invoice.cs", "public class Invoice { }\npublic class CreditNote { }"), ("mail/Send.cs", "public class Sender { }"));

        var second = J(await _maps.RefreshAsync(Company, Owner, id, default));

        Assert.Equal("changed", Change(second, "Module: billing"));
        Assert.Equal("added", Change(second, "Module: mail"));
        Assert.Equal("unchanged", Change(second, "Module: stock"));
        Assert.Contains("change billing, add mail", second.GetProperty("lastRefresh").GetProperty("changes").GetRawText());
        Assert.Equal("<p>Written by a person.</p>", (await _db.WikiPages.AsNoTracking().SingleAsync(p => p.Id == billing)).ContentHtml);
        var banner = J((await _maps.ByWikiPageAsync(Company, Owner, billing, default))!);
        Assert.Contains("CreditNote", banner.GetProperty("suggestion").GetString());
        Assert.NotNull((await _db.AgentMemories.AsNoTracking().SingleAsync(n => n.Id == note)).NeedsChecking);

        await _maps.DecideAsync(Company, Owner, banner.GetProperty("id").GetInt64(), true, default);
        Assert.Contains("CreditNote", (await _db.WikiPages.AsNoTracking().SingleAsync(p => p.Id == billing)).ContentHtml);

        // a repository that has gone leaves the pages as they were
        var before = (await _db.WikiPages.AsNoTracking().Select(p => p.ContentHtml).ToListAsync()).Order().ToList();
        Directory.Move(repo, repo + "-gone");
        var failed = J(await _maps.RefreshAsync(Company, Owner, id, default));
        Assert.Equal("failed", failed.GetProperty("map").GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(failed.GetProperty("map").GetProperty("error").GetString()));
        Assert.Equal(before, (await _db.WikiPages.AsNoTracking().Select(p => p.ContentHtml).ToListAsync()).Order().ToList());
    }
}
