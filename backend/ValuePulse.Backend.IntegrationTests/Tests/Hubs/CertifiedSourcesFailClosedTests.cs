using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>"Certified sources only" fails closed: calculations the AI composed, and checks that could not be run.</summary>
public class CertifiedSourcesFailClosedTests
{
    private static void Set(Type type, object target, string field, object value) =>
        type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static async Task<CertifiedSourcesInfo> Certify(string sql)
    {
        var name = Guid.NewGuid().ToString();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);
        db.Products.Add(new ProductDB { Id = 1, Name = "Flights Product", Kit = "table", Status = "published", CertificationJson = "{\"Status\":\"certified\"}", RepositoryId = "Table/t1" });
        db.SaveChanges();

        var service = (ChatAnswerContextService)RuntimeHelpers.GetUninitializedObject(typeof(ChatAnswerContextService));
        Set(typeof(ChatAnswerContextService), service, "_db", db);
        Set(typeof(ChatAnswerContextService), service, "_logger", NullLogger<ChatAnswerContextService>.Instance);

        SemanticViewVertex view = new() { TableId = "t1" };
        foreach (var (label, expression) in new[] { ("Revenue", "SUM(revenue)"), ("Seats", "SUM(seats)") })
        {
            var measure = Activator.CreateInstance(view.Measures.GetType().GetGenericArguments()[0])!;
            foreach (var (property, value) in new[] { ("Name", label), ("Label", label), ("Expression", expression), ("BusinessSource", "certified KPI") })
                measure.GetType().GetProperty(property)!.SetValue(measure, value);
            ((System.Collections.IList)view.Measures).Add(measure);
        }

        var context = new OrchestrationContext
        {
            Message = "q",
            CertifiedOnly = true,
            Sources = new() { new SourceRequest { From = "product", Entity = "1" } },
            ScopedMetadata = new() { new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t1", Name = "flights" } } },
            SemanticViews = new() { view },
        };
        var answer = await service.BuildAsync(context, new[] { "flights" }, sql);
        return answer!.Certified!;
    }

    [Theory]
    [InlineData("SELECT origin, SUM(revenue) AS revenue FROM flights GROUP BY origin")]
    [InlineData("SELECT DATE_TRUNC(flight_date, MONTH) AS month, ROUND(SUM(f.revenue), 2) AS revenue, SUM(seats) FROM flights f GROUP BY 1 ORDER BY month")]
    [InlineData("WITH m AS (SELECT origin, SUM(revenue) AS r FROM flights GROUP BY origin) SELECT origin, r FROM m ORDER BY r DESC LIMIT 5")]
    public async Task CertifiedMetrics_WithPlainDimensions_AreAccepted(string sql) => Assert.False((await Certify(sql)).Refused);

    [Theory]
    [InlineData("SELECT SUM(revenue) / SUM(seats) AS yield FROM flights")]
    [InlineData("SELECT SUM(revenue) - SUM(seats) AS gap FROM flights")]
    [InlineData("SELECT SUM(revenue), STDDEV(revenue) AS spread FROM flights")]
    [InlineData("SELECT COUNTIF(cancelled) AS cancelled FROM flights")]
    [InlineData("SELECT APPROX_QUANTILES(revenue, 4) FROM flights")]
    [InlineData("SELECT origin, revenue * seats AS value FROM flights")]
    [InlineData("SELECT SUM(revenue) OVER (PARTITION BY origin) FROM flights")]
    [InlineData("WITH m AS (SELECT SUM(revenue) AS r, SUM(seats) AS s FROM flights) SELECT r / s FROM m")]
    [InlineData("SELECT origin FROM flights GROUP BY origin ORDER BY SUM(revenue) / SUM(seats) DESC")]
    [InlineData("SELECT origin FROM flights GROUP BY origin HAVING STDDEV(revenue) > 5")]
    public async Task AComposedCalculation_IsRefused(string sql) => Assert.True((await Certify(sql)).Refused);

    /// <summary>A stand-in for the SQL engine that only writes the summary.</summary>
    public class SummaryOnlyEngine : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == "SummarizeSqlAnswerAsync" ? Task.FromResult("There were 42 cancelled flights.") : throw new NotSupportedException(method.Name);
    }

    [Fact]
    public async Task EngineAnswer_WhenTheCertifiedCheckCannotRun_ShowsOnlyTheRefusal()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var o = (AgentOrchestrator)RuntimeHelpers.GetUninitializedObject(typeof(AgentOrchestrator));
        Set(typeof(AgentOrchestrator), o, "_logger", NullLogger<AgentOrchestrator>.Instance);
        // no repository service: looking up the table's lineage throws, so AnswerExtrasAsync fails as a whole
        var context = new OrchestrationContext
        {
            Message = "how many cancelled flights?",
            CertifiedOnly = true,
            ScopedMetadata = new() { new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t1", Name = "flights" } } },
            ReportProgressAsync = (_, _, _) => Task.CompletedTask,
        };

        var startType = typeof(AgentOrchestrator).GetNestedType("EngineStart", BindingFlags.NonPublic)!;
        var start = Activator.CreateInstance(startType)!;
        void Init(string property, object value) => startType.GetProperty(property)!.SetValue(start, value);
        Init("Task", Task.FromResult(new SqlEngineAnswer
        {
            Success = true, Sql = "", Question = context.Message,
            Columns = new() { "cancelled" }, Rows = new() { new() { 42 } },
        }));
        Init("Scope", services.CreateScope());
        Init("Engine", DispatchProxy.Create<IOntologyGraphExplorerService, SummaryOnlyEngine>());
        Init("Cts", new CancellationTokenSource());
        Init("Clock", System.Diagnostics.Stopwatch.StartNew());

        var method = typeof(AgentOrchestrator).GetMethod("EngineAnswerAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = await (Task<OrchestrationResult?>)method.Invoke(o, new[] { context, start })!;

        var chunks = ((Conversation)result!.Output!).Chunks!;
        Assert.True(chunks.OfType<FormatAnswerContextDto>().Single().Data.Certified!.Refused);
        Assert.DoesNotContain(chunks, c => c is FormatTabsDto);
        Assert.DoesNotContain("42", chunks.OfType<FormatHtmlDto>().Single().Data);
    }
}
