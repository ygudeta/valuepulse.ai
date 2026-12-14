using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Two writers saving the same version at the same moment. Each has its own database context, as two requests do, and
/// both are held just before they commit, after their content is already in the store.
/// </summary>
public class AgentContentConcurrencyTests
{
    private const long Company = 10, Tempo = 100, Mate = 101;

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; init; }
        public long CompanyId => Company;
        public long RoleId => 2;
    }

    private sealed class SilentAudit : AccessEventLog
    {
        public SilentAudit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    /// <summary>
    /// The in-memory database has no unique indexes, so this applies the two that the real one has on versions. It can
    /// also hold a writer's commit until the test lets it go.
    /// </summary>
    private sealed class Commit : SaveChangesInterceptor
    {
        public Func<AppDbContext> Fresh = null!;
        public TaskCompletionSource? Reached;
        public TaskCompletionSource? Release;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            var added = data.Context!.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
            if (Release is { } release && added.Any(e => e is WorkIqFileVersionDb or WikiPageVersionDb))
            {
                Release = null;
                Reached!.SetResult();
                await release.Task;
            }
            await using var db = Fresh();
            foreach (var entity in added)
                if ((entity is WorkIqFileVersionDb f && await db.WorkIqFileVersions.AnyAsync(v => v.FileId == f.FileId && v.Version == f.Version, ct))
                    || (entity is WikiPageVersionDb p && await db.WikiPageVersions.AnyAsync(v => v.PageId == p.PageId && v.Version == p.Version, ct)))
                    throw new DbUpdateException("duplicate key value violates unique constraint");
            return result;
        }
    }

    private sealed record Writer(AgentContentService Svc, WorkIqService Files, AppDbContext Db, Commit Commit, long Id)
    {
        private static ClaimsPrincipal User() => new(new ClaimsIdentity(
            new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" }.Select(s => new Claim("scope", s)), "test"));

        public Task<AgentContentResult> Create(string kind, string markdown) =>
            Svc.CreateAsync(kind, new AgentContentInput { Title = "factory-test", Markdown = markdown }, User(), default);

        public Task<AgentContentResult> Update(string kind, string id, int version, string markdown) =>
            Svc.UpdateAsync(kind, id, new AgentContentInput { Version = version, Markdown = markdown }, User(), default);

        /// <summary>Starts an update and returns once it is about to commit; Release lets it finish.</summary>
        public async Task<(Task<AgentContentResult> Call, Action Release)> Hold(string kind, string id, int version, string markdown)
        {
            var reached = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            Commit.Reached = reached;
            Commit.Release = release;
            var call = Update(kind, id, version, markdown);
            await await Task.WhenAny(reached.Task, call);
            return (call, release.SetResult);
        }
    }

    private static async Task<(Writer First, Writer Second)> MakeAsync()
    {
        var name = Guid.NewGuid().ToString();
        AppDbContext Plain() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

        await using (var seed = Plain())
        {
            seed.Roles.Add(new RoleDB { Id = 2, CompanyId = Company, Name = "Agent · Product", Status = "active", Note = "", Scopes = new() });
            foreach (var (id, who) in new[] { (Tempo, "Tempo (AI agent)"), (Mate, "Mate (AI agent)") })
                seed.Users.Add(new UserDB { Id = id, RoleId = 2, CompanyId = Company, Name = who, Email = $"u{id}@factory-test.local", Status = "active", Kind = "service" });
            await seed.SaveChangesAsync();
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddScoped(_ => Plain());
        var sp = services.BuildServiceProvider();
        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WorkIq:LocalRoot"] = Path.Combine(Path.GetTempPath(), "factory-test-agent-" + name),
        }).Build();

        Writer Make(long id)
        {
            var commit = new Commit { Fresh = Plain };
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).AddInterceptors(commit).Options);
            var files = new WorkIqService(db, config, null!, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance));
            var wiki = new WikiService(db, scopes, NullLogger<WikiService>.Instance);
            var chat = new CollabChatService(db, sp.GetRequiredService<IHubContext<CollabHub>>(), files,
                new CollabChatIndexer(scopes, NullLogger<CollabChatIndexer>.Instance), sp);
            var svc = new AgentContentService(db, files, wiki, chat, new SilentAudit(db), new Ctx { UserId = id });
            return new Writer(svc, files, db, commit, id);
        }

        return (Make(Tempo), Make(Mate));
    }

    private static async Task<byte[]> StoredAsync(Writer w, string id, int? version = null)
    {
        var file = Guid.Parse(id);
        var (content, _, _) = version == null
            ? await w.Files.ReadAsync(Company, w.Id, file, default)
            : await w.Files.ReadVersionAsync(Company, w.Id, file, version.Value, default);
        await using (content) { var m = new MemoryStream(); await content.CopyToAsync(m); return m.ToArray(); }
    }

    private static string Text(string kind, byte[] bytes)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        return string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xml")).Select(e => new StreamReader(e.Open()).ReadToEnd()));
    }

    [Theory]
    [InlineData("document")]
    [InlineData("deck")]
    public async Task Two_saves_of_one_file_version_keep_the_accepted_content_and_refuse_the_other_with_409(string kind)
    {
        var (first, second) = await MakeAsync();
        var made = await first.Create(kind, "# original");

        var (accepted, letFirst) = await first.Hold(kind, made.Id, made.Version, "# ACCEPTEDTEXT");
        var (refused, letSecond) = await second.Hold(kind, made.Id, made.Version, "# REFUSEDTEXT");
        letFirst();
        var saved = await accepted;
        letSecond();

        var conflict = (await refused.Invoking(t => t).Should().ThrowAsync<AgentContentException>()).Which;
        conflict.Status.Should().Be(409);
        conflict.Version.Should().Be(made.Version + 1);
        saved.Version.Should().Be(made.Version + 1);

        Text(kind, await StoredAsync(first, made.Id)).Should().Contain("ACCEPTEDTEXT").And.NotContain("REFUSEDTEXT");
        Text(kind, await StoredAsync(first, made.Id, made.Version)).Should().Contain("original");

        // the refused writer reads the new version and saves on top of it; the accepted one stays restorable
        var retried = await second.Update(kind, made.Id, conflict.Version!.Value, "# RETRIEDTEXT");
        retried.Version.Should().Be(saved.Version + 1);
        Text(kind, await StoredAsync(first, made.Id, saved.Version)).Should().Contain("ACCEPTEDTEXT");
    }

    [Fact]
    public async Task Two_saves_of_one_page_version_refuse_the_later_one_with_409()
    {
        var (first, second) = await MakeAsync();
        var made = await first.Create("wiki_page", "original");

        var (accepted, letFirst) = await first.Hold("wiki_page", made.Id, made.Version, "ACCEPTEDTEXT");
        var (refused, letSecond) = await second.Hold("wiki_page", made.Id, made.Version, "REFUSEDTEXT");
        letFirst();
        await accepted;
        letSecond();

        var conflict = (await refused.Invoking(t => t).Should().ThrowAsync<AgentContentException>()).Which;
        conflict.Status.Should().Be(409);
        conflict.Version.Should().Be(made.Version + 1);
        var page = first.Db.WikiPages.AsNoTracking().Single(p => p.Id == long.Parse(made.Id));
        page.ContentHtml.Should().Contain("ACCEPTEDTEXT").And.NotContain("REFUSEDTEXT");
    }
}
