using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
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

/// <summary>Link cards added by calls that run together, and deleting an agent's updated file forever.</summary>
public class AgentContentLinkAndDeleteTests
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

    /// <summary>Can hold its first link write, after the stored cards were read, until the test lets it go.</summary>
    private sealed class HeldChat : CollabChatService
    {
        public TaskCompletionSource? Reached;
        public TaskCompletionSource? Release;

        public HeldChat(AppDbContext db, IHubContext<CollabHub> hub, WorkIqService files, CollabChatIndexer index, IServiceProvider services)
            : base(db, hub, files, index, services) { }

        protected override async Task<bool> ReplaceLinksAsync(long messageId, string? expected, string links, CancellationToken ct)
        {
            if (Release is { } release)
            {
                Release = null;
                Reached!.SetResult();
                await release.Task;
            }
            return await base.ReplaceLinksAsync(messageId, expected, links, ct);
        }
    }

    private sealed record Writer(AgentContentService Svc, WorkIqService Files, HeldChat Chat)
    {
        private static ClaimsPrincipal User() => new(new ClaimsIdentity(
            new[] { "workiq:workiqAccess", "workiq:workiqFileCreate", "collabiq:collabAccess" }.Select(s => new Claim("scope", s)), "test"));

        public Task<AgentContentResult> Create(string kind, string title, long? workItem = null) =>
            Svc.CreateAsync(kind, new AgentContentInput { Title = title, Markdown = "# factory-test", WorkItem = workItem }, User(), default);

        public Task<AgentContentResult> Update(string kind, string id, int version, string markdown) =>
            Svc.UpdateAsync(kind, id, new AgentContentInput { Version = version, Markdown = markdown }, User(), default);

        /// <summary>Starts a create and returns once it is about to write its link card; Release lets it finish.</summary>
        public async Task<(Task<AgentContentResult> Call, Action Release)> HoldAtLink(string title, long workItem)
        {
            var reached = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            Chat.Reached = reached;
            Chat.Release = release;
            var call = Create("document", title, workItem);
            await await Task.WhenAny(reached.Task, call);
            return (call, release.SetResult);
        }
    }

    private sealed record Rig(Writer First, Writer Second, long Message, Func<AppDbContext> Fresh, string Root);

    private static async Task<Rig> MakeAsync()
    {
        var name = Guid.NewGuid().ToString();
        AppDbContext Plain() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

        long messageId;
        await using (var seed = Plain())
        {
            seed.Roles.Add(new RoleDB { Id = 2, CompanyId = Company, Name = "Agent · Product", Status = "active", Note = "", Scopes = new() });
            foreach (var (id, who) in new[] { (Tempo, "Tempo (AI agent)"), (Mate, "Mate (AI agent)") })
                seed.Users.Add(new UserDB { Id = id, RoleId = 2, CompanyId = Company, Name = who, Email = $"u{id}@factory-test.local", Status = "active", Kind = "service" });
            var channel = new CollabChannelDb { Id = Guid.NewGuid(), CompanyId = Company, Kind = "channel", Name = "ai-factory", CreatedBy = Tempo };
            var message = new CollabMessageDb { ChannelId = channel.Id, UserId = Tempo, Body = "factory-test ticket" };
            seed.CollabChannels.Add(channel);
            seed.CollabMessages.Add(message);
            await seed.SaveChangesAsync();
            messageId = message.Id;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddScoped(_ => Plain());
        var sp = services.BuildServiceProvider();
        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        var root = Path.Combine(Path.GetTempPath(), "factory-test-agent-" + name);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WorkIq:LocalRoot"] = root }).Build();

        Writer Make(long id)
        {
            var db = Plain();
            var files = new WorkIqService(db, config, null!, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance));
            var wiki = new WikiService(db, scopes, NullLogger<WikiService>.Instance);
            var chat = new HeldChat(db, sp.GetRequiredService<IHubContext<CollabHub>>(), files,
                new CollabChatIndexer(scopes, NullLogger<CollabChatIndexer>.Instance), sp);
            return new Writer(new AgentContentService(db, files, wiki, chat, new SilentAudit(db), new Ctx { UserId = id }), files, chat);
        }

        return new Rig(Make(Tempo), Make(Mate), messageId, Plain, root);
    }

    [Fact]
    public async Task Two_calls_linking_to_one_work_item_together_keep_both_cards()
    {
        var rig = await MakeAsync();
        // both requests have loaded the message and read its (empty) cards before either writes
        var (one, letFirst) = await rig.First.HoldAtLink("factory-test one", rig.Message);
        var (two, letSecond) = await rig.Second.HoldAtLink("factory-test two", rig.Message);
        letFirst();
        var first = await one;
        letSecond();
        var second = await two;

        await using var db = rig.Fresh();
        var links = JsonSerializer.Deserialize<List<CollabLink>>(db.CollabMessages.Single(m => m.Id == rig.Message).Links!,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        links.Select(l => l.Id).Should().BeEquivalentTo(new[] { first.Id, second.Id });
    }

    [Theory]
    [InlineData("document")]
    [InlineData("deck")]
    public async Task Deleting_an_updated_agent_file_forever_leaves_no_version_in_the_store(string kind)
    {
        var rig = await MakeAsync();
        var made = await rig.First.Create(kind, "factory-test");
        await rig.First.Update(kind, made.Id, made.Version, "# updated");
        var file = Guid.Parse(made.Id);

        await using var db = rig.Fresh();
        var keys = await db.WorkIqFileVersions.Where(v => v.FileId == file).Select(v => v.StorageKey!).ToListAsync();
        keys.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        var store = new LocalWorkIqBlobStore(rig.Root);
        foreach (var key in keys) await (await store.GetAsync(key, default)).DisposeAsync();
        await rig.First.Files.UpdateAsync(Company, Tempo, file, null, null, true, false, null, default); // to the trash

        // The store is emptied first and the rows are removed last, in one bulk statement the in-memory database
        // cannot run, so the call ends there in this test.
        var delete = () => rig.First.Files.DeleteForeverAsync(Company, Tempo, file, default);
        (await delete.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("ExecuteDelete");

        foreach (var key in keys)
            await store.Invoking(s => s.GetAsync(key, default)).Should().ThrowAsync<FileNotFoundException>(key);
        Directory.EnumerateFiles(rig.Root, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }
}
