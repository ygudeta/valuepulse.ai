using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Ceremony audit entries through the real access log, which strips an agent's details to the least.</summary>
public class CeremonyAuditTests
{
    private const long Company = 1, Owner = 2, Atlas = 10;

    private sealed class Model(string reply) : IAiChatCompletionClient, IAiModelSelectionResolver, IAiUsageLogger
    {
        public Task<AiChatCompletionResult> CompleteAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiChatCompletionResult { Text = reply });
        public Task<AiModelRequestContext> ResolveChatAsync(AiModelRequestContext context, CancellationToken cancellationToken = default) => Task.FromResult(context);
        public Task<AiModelRequestContext> ResolveEmbeddingAsync(AiModelRequestContext context, CancellationToken cancellationToken = default) => Task.FromResult(context);
        public Task LogAsync(AiUsageLogEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Guid _channel = Guid.NewGuid();
    private readonly Env _env = new();

    private sealed class Env : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "factory-test";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Directory.CreateTempSubdirectory("factory-test-ceremony").FullName;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Directory.CreateTempSubdirectory("factory-test-ceremony-web").FullName;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private CeremonyService Service()
    {
        var audit = new AccessEventLog(_db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var model = new Model("I agree.\nFLOW: Ask -> Approve");
        var wiki = new WikiService(_db, scopes, NullLogger<WikiService>.Instance);
        var services = new ServiceCollection()
            .AddSingleton(wiki)
            .AddSingleton(new OpenAIService(model, model, model, Options.Create(new AiDefaultProviderOptions())))
            .AddSingleton(new WorkIqService(_db,
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WorkIq:Root"] = _env.ContentRootPath }).Build(),
                _env, new WorkIqIndexer(scopes, NullLogger<WorkIqIndexer>.Instance)))
            .BuildServiceProvider();
        _db.Roles.Add(new RoleDB
        {
            Id = 1, CompanyId = Company, Name = "Agent · Team", Status = "active", Note = "",
            Scopes = new() { ["collabiq"] = new() { "collabAccess" }, ["workiq"] = new() { "workiqAccess" } },
        });
        UserDB User(long id, string name, string kind = "user") =>
            new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@acme.test", Kind = kind, Status = "active", RoleId = 1 };
        _db.Users.AddRange(User(Owner, "Owner Person"), User(Atlas, "Atlas · Manager (AI agent)", "service"));
        _db.CollabChannels.Add(new CollabChannelDb { Id = _channel, CompanyId = Company, Kind = "channel", Name = "factory-test-all", CreatedBy = Owner });
        _db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test specs", Visibility = "company", OwnerUserId = Owner });
        _db.WikiPages.Add(new WikiPageDb { Id = 5, SpaceId = 1, Title = "factory-test PRD", ContentHtml = "<p>Text</p>", ContentText = "Text", OwnerUserId = Owner, CreatedBy = Owner });
        _db.SaveChanges();
        return new CeremonyService(_db, audit, services, new CeremonyAgentMemory(_db), NullLogger<CeremonyService>.Instance);
    }

    private static async Task<long> Schedule(CeremonyService svc, Guid channel, string type, DateTime startsAt, long? prd = null) =>
        JsonSerializer.SerializeToElement(await svc.ScheduleAsync(Company, Owner,
            new CeremonyInput(type, "factory-test " + type, channel, startsAt, false, new() { Atlas }, null, prd, null), default))
            .GetProperty("id").GetInt64();

    private async Task<string?> StartedBy(string action)
    {
        var row = await _db.AccessEvents.AsNoTracking().Where(e => e.Action == action && e.UserId == Atlas).OrderBy(e => e.Id).LastAsync();
        row.ActorType.Should().Be(AuditActors.Agent);
        return JsonDocument.Parse(row.Detail!).RootElement.GetProperty("startedBy").GetString();
    }

    [Fact]
    public async Task Every_agent_step_says_which_person_started_it()
    {
        var svc = Service();
        var design = await Schedule(svc, _channel, "design", DateTime.UtcNow.AddHours(1), 5);
        await svc.StartAsync(Company, Owner, design, default);
        await svc.AskAsync(Company, Owner, design, Atlas, "what is next?", default);
        var standup = await Schedule(svc, _channel, "standup", DateTime.UtcNow.AddHours(1));
        await svc.StartAsync(Company, Owner, standup, default);

        foreach (var action in new[] { "ceremony.agent.accept", "ceremony.agent.turn", "ceremony.agent.drawing.save", "ceremony.agent.reply", "ceremony.agent.report" })
            (await StartedBy(action)).Should().Be("Owner Person", action);
    }

    [Fact]
    public async Task A_report_started_by_the_clock_says_the_schedule()
    {
        var svc = Service();
        await Schedule(svc, _channel, "standup", DateTime.UtcNow.AddMinutes(-1));
        await svc.StartDueAsync(default);

        (await StartedBy("ceremony.agent.report")).Should().Be("schedule");
    }

    [Fact]
    public void Only_the_name_and_the_starter_are_kept_and_only_for_ceremony_steps()
    {
        const string detail = "{\"_name\":\"factory-test\",\"startedBy\":\"Owner \\\"O\\\" Person\",\"text\":\"secret\"}";
        AgentActionScope.SafeDetail("ceremony.agent.turn", "collabiq", detail).Should().Be("{\"_name\":\"factory-test\",\"startedBy\":\"Owner \\\"O\\\" Person\"}");
        AgentActionScope.SafeDetail("page.save", "api", detail).Should().Be("{\"_name\":\"factory-test\"}");
    }
}
