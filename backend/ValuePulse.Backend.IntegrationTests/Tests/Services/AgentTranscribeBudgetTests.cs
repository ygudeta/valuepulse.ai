using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Speech-to-text is a paid AI call, so the agent's daily budget stands in front of it too.</summary>
public class AgentTranscribeBudgetTests
{
    private const long Co = 10, Agent = 1;

    private sealed class Profiles : IAgentProfileStore
    {
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(new Dictionary<long, AgentProfileDoc> { [Agent] = new() { UserId = Agent, CompanyId = Co, DailyBudgetUsd = 0 } });
        public Task SaveAsync(AgentProfileDoc profile) => Task.CompletedTask;
    }

    private sealed class Ctx : ICurrentUserContext
    {
        public long CompanyId => Co;
        public long UserId => Agent;
        public long RoleId => 0;
    }

    private sealed class Caller : IAiCallerContext
    {
        public long? CompanyId => Co;
        public long? UserId => Agent;
    }

    [Fact]
    public async Task An_agent_at_its_budget_is_refused_before_speech_to_text()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name))
            .AddSingleton<IAgentProfileStore, Profiles>()
            .AddScoped(s => new AgentSpend(s.GetRequiredService<AppDbContext>(), s.GetRequiredService<IAgentProfileStore>()))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Add(new UserDB { Id = Agent, CompanyId = Co, Name = "factory-test Talker · Tester (AI agent)", Email = "factory-test-1@x.local", Status = "active", Kind = "service" });
        await db.SaveChangesAsync();
        var controller = new AiAudioController(new ConfigurationBuilder().Build(), db, new Ctx(), NullLogger<AiAudioController>.Instance,
            new AgentAiGate(services.GetRequiredService<IServiceScopeFactory>(), new Caller()));

        var call = () => controller.Transcribe(null, null, default);

        await call.Should().ThrowAsync<AiBudgetExceededException>();
    }
}
