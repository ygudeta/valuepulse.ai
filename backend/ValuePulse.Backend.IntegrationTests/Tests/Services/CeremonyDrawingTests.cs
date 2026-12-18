using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Design session drawings: several agents describe the same flow and parts, and each is drawn once.</summary>
public class CeremonyDrawingTests
{
    private const long Company = 1, Owner = 2, Atlas = 10, Relay = 11;

    private sealed class Model(string reply) : IAiChatCompletionClient, IAiModelSelectionResolver, IAiUsageLogger
    {
        public Task<AiChatCompletionResult> CompleteAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiChatCompletionResult { Text = reply });
        public Task<AiModelRequestContext> ResolveChatAsync(AiModelRequestContext context, CancellationToken cancellationToken = default) => Task.FromResult(context);
        public Task<AiModelRequestContext> ResolveEmbeddingAsync(AiModelRequestContext context, CancellationToken cancellationToken = default) => Task.FromResult(context);
        public Task LogAsync(AiUsageLogEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static async Task<List<CeremonyDrawing>> Design(string reply)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audit = new AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance);
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var model = new Model(reply);
        var services = new ServiceCollection()
            .AddSingleton(new WikiService(db, scopes, NullLogger<WikiService>.Instance))
            .AddSingleton(new OpenAIService(model, model, model, Options.Create(new AiDefaultProviderOptions())))
            .BuildServiceProvider();
        var svc = new CeremonyService(db, audit, services, new CeremonyAgentMemory(db), NullLogger<CeremonyService>.Instance);
        var channel = Guid.NewGuid();
        db.Roles.Add(new RoleDB { Id = 1, CompanyId = Company, Name = "Agent · Team", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } });
        UserDB User(long id, string name, string kind = "user") =>
            new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@acme.test", Kind = kind, Status = "active", RoleId = 1 };
        db.Users.AddRange(User(Owner, "Owner Person"), User(Atlas, "Atlas · Manager (AI agent)", "service"), User(Relay, "Relay · Engineer (AI agent)", "service"));
        db.CollabChannels.Add(new CollabChannelDb { Id = channel, CompanyId = Company, Kind = "channel", Name = "factory-test-all", CreatedBy = Owner });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test specs", Visibility = "company", OwnerUserId = Owner });
        db.WikiPages.Add(new WikiPageDb { Id = 5, SpaceId = 1, Title = "factory-test PRD", ContentHtml = "<p>Text</p>", ContentText = "Text", OwnerUserId = Owner, CreatedBy = Owner });
        await db.SaveChangesAsync();
        var id = JsonSerializer.SerializeToElement(await svc.ScheduleAsync(Company, Owner,
            new CeremonyInput("design", "factory-test design", channel, DateTime.UtcNow.AddHours(1), false, new() { Atlas, Relay }, null, 5, null), default))
            .GetProperty("id").GetInt64();
        await svc.StartAsync(Company, Owner, id, default);
        return (await db.CollabCeremonies.AsNoTracking().SingleAsync(c => c.Id == id)).State.Drawings;
    }

    [Fact]
    public async Task Each_step_and_connection_is_drawn_once_however_often_and_however_it_is_written()
    {
        var drawings = await Design(string.Join('\n',
            "FLOW: Person requests report -> Agent drafts report → Person approves the draft",
            "FLOW: Person requests a report",
            "FLOW: The agent drafts the report.",
            "PART: Web app -> Report API -> Database",
            "PART: the web app → Report API.",
            "PART: Report API -> Database"));

        drawings.Single(d => d.Title == "User flow").Outline.Should().Equal("Person requests report", "Agent drafts report", "Person approves the draft");
        drawings.Single(d => d.Title == "Architecture").Outline.Should().Equal("Web app -> Report API", "Report API -> Database");
    }

    [Fact]
    public void The_architecture_drawing_has_one_box_per_part_and_one_arrow_per_connection()
    {
        var svg = CeremonyService.Svg("Architecture", new[] { "Web app -> Report API", "Worker -> Database", "Report API -> Database", "Database -> Web app" });

        Regex.Matches(svg, "<rect [^>]*rx=").Should().HaveCount(4);
        Regex.Matches(svg, "data-edge=\"([^\"]*)\"").Select(m => m.Groups[1].Value)
            .Should().BeEquivalentTo("Web app|Report API", "Worker|Database", "Report API|Database", "Database|Web app");
    }
}
