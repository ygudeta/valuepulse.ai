using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The daily budget stands in front of every kind of AI request the runtime makes.</summary>
public class AgentBudgetGateTests
{
    private const long Co = 10, Agent = 1, Person = 2;

    private sealed class Profiles : IAgentProfileStore
    {
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) =>
            Task.FromResult(new Dictionary<long, AgentProfileDoc>
            {
                [Agent] = new() { UserId = Agent, CompanyId = Co, DailyBudgetUsd = 0 },
            });
        public Task SaveAsync(AgentProfileDoc profile) => Task.CompletedTask;
    }

    private sealed class Caller : IAiCallerContext
    {
        public long? CompanyId => Co;
        public long? UserId { get; init; }
    }

    private sealed class CountingRuntime : IAiRuntimeServiceFactory
    {
        public int Calls { get; private set; }
        public Task<AiChatCompletionResult> CompleteChatAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new AiChatCompletionResult());
        }
        public Task<IList<float>> GenerateEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IList<float>>(new float[] { 1 });
        }
    }

    private static async Task<(BudgetedAiRuntime Runtime, CountingRuntime Inner)> MakeAsync(long? signedIn)
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name))
            .AddSingleton<IAgentProfileStore, Profiles>()
            .AddScoped<AgentSpend>(s => new AgentSpend(s.GetRequiredService<AppDbContext>(), s.GetRequiredService<IAgentProfileStore>()))
            .BuildServiceProvider();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(new UserDB { Id = Agent, CompanyId = Co, Name = "factory-test Spender · Tester (AI agent)", Email = "factory-test-1@x.local", Status = "active", Kind = "service" });
            db.Users.Add(new UserDB { Id = Person, CompanyId = Co, Name = "factory-test Person", Email = "factory-test-2@x.local", Status = "active", Kind = "person" });
            await db.SaveChangesAsync();
        }
        var inner = new CountingRuntime();
        var gate = new AgentAiGate(services.GetRequiredService<IServiceScopeFactory>(), new Caller { UserId = signedIn });
        return (new BudgetedAiRuntime(inner, gate), inner);
    }

    [Fact]
    public async Task At_the_daily_budget_the_agents_embedding_request_never_reaches_the_provider()
    {
        var (runtime, inner) = await MakeAsync(signedIn: Agent);

        // the embedding context carries no user id: the signed-in account is what counts
        var request = () => runtime.GenerateEmbeddingAsync("factory-test", new AiModelRequestContext());

        await request.Should().ThrowAsync<AiBudgetExceededException>();
        inner.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(Person)] // a person has no agent budget
    [InlineData(null)]   // background work with nobody signed in
    public async Task Embeddings_for_anyone_else_go_through(long? signedIn)
    {
        var (runtime, inner) = await MakeAsync(signedIn);

        (await runtime.GenerateEmbeddingAsync("factory-test", new AiModelRequestContext())).Should().NotBeEmpty();

        inner.Calls.Should().Be(1);
    }
}
