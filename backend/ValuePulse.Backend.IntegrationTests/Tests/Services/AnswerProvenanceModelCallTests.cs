using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A15: the answer carries its provenance and answering makes no more model calls than before. The step the answer path
/// gained is run for real (the result is noted, then the answer context is built), with every model client in the
/// container replaced by a fake that counts its calls.
/// </summary>
public class AnswerProvenanceModelCallTests
{
    private sealed class CountingModel : IAiRuntimeServiceFactory, IAiChatCompletionClient, IAiEmbeddingClient
    {
        public int Calls;

        private Task<AiChatCompletionResult> Chat()
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new AiChatCompletionResult { Text = "" });
        }

        private Task<IList<float>> Embedding()
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IList<float>>(new List<float>());
        }

        public Task<AiChatCompletionResult> CompleteChatAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default) => Chat();
        public Task<AiChatCompletionResult> CompleteAsync(AiChatCompletionRequest request, AiModelRequestContext context, CancellationToken cancellationToken = default) => Chat();
        public Task<IList<float>> GenerateEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default) => Embedding();
        public Task<IList<float>> GetEmbeddingAsync(string text, AiModelRequestContext context, CancellationToken cancellationToken = default) => Embedding();
    }

    [Fact]
    public async Task Answering_with_provenance_makes_no_model_call()
    {
        var model = new CountingModel();
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddSingleton<IAiRuntimeServiceFactory>(model);
        services.AddSingleton<IAiChatCompletionClient>(model);
        services.AddSingleton<IAiEmbeddingClient>(model);
        // no graph behind it: its reads fail, which the answer context tolerates
        services.AddSingleton(sp => new ArangoGraphService("http://127.0.0.1:1", "none", "none", "none",
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ArangoGraphService>>()));
        services.AddScoped<DashboardBusinessContextService>();
        services.AddScoped<ChatAnswerContextService>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(new ProductDB { Id = 10, CompanyId = 1, Name = "US Airline Operations 360", Kit = "360", Status = "published", Assets = new List<long> { 11 } });
        db.Products.Add(new ProductDB { Id = 11, CompanyId = 1, Name = "Flights", Kit = "asset", Status = "published", RepositoryId = "t1" });
        await db.SaveChangesAsync();

        const string sql = "SELECT COUNT(*) AS n FROM flights f WHERE f.year = 2025 AND f.cancelled = 1";
        var context = new OrchestrationContext
        {
            Message = "how many flights were cancelled in 2025?",
            Sources = new List<SourceRequest> { new() { From = "product", Entity = "10" } },
            ScopedMetadata = new List<TableEmbeddingDto>
            {
                new() { TableVertex = new TableVertex { Key = "t1", Name = "flights" }, ColumnVertices = new List<ColumnVertex>() },
            },
            AnswerBasis = new AnswerBasis { Metric = "Cancelled flights", Shown = 1 },
        };

        // the answer path: what the result holds is noted, then the answer's context (with its provenance) is built
        context.NoteResult(new List<string> { "n" }, new List<List<object?>> { new() { 4821 } });
        var answer = await scope.ServiceProvider.GetRequiredService<ChatAnswerContextService>().BuildAsync(context, new[] { "flights" }, sql);

        Assert.NotNull(answer?.Provenance);
        Assert.Equal(new[] { "flights" }, answer!.Provenance!.Tables);
        Assert.Equal(0, model.Calls);
    }
}
