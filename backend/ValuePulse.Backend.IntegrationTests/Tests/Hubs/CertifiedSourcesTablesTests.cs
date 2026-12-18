using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Agents.Intent;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// "Certified sources only": the tables the executed SQL reads are checked against the chat's certified assets (not only
/// those the answer's context recognised), an answer no check ran on is refused, and the company default is never saved
/// over settings that could not be read.
/// </summary>
public class CertifiedSourcesTablesTests
{
    private static void Set(Type type, object target, string field, object value) =>
        type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    /// <summary>
    /// A certified 360 product (1) with a certified asset on "flights" (2) and an uncertified one on "crew" (3); "gates" is
    /// a table of another product altogether.
    /// </summary>
    private static async Task<CertifiedSourcesInfo> Certify(string sql, params string[] extractedTables)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        const string certified = "{\"Status\":\"certified\"}";
        db.Products.AddRange(
            new ProductDB { Id = 1, Name = "Ops Product", Kit = "360", Status = "published", CertificationJson = certified, Assets = new() { 2, 3 } },
            new ProductDB { Id = 2, Name = "Flights Product", Kit = "table", Status = "published", CertificationJson = certified, RepositoryId = "Table/t1" },
            new ProductDB { Id = 3, Name = "Crew Product", Kit = "table", Status = "published", CertificationJson = "{\"Status\":\"pending\"}", RepositoryId = "Table/t2" },
            new ProductDB { Id = 4, Name = "Gates Product", Kit = "table", Status = "published", CertificationJson = "{\"Status\":\"pending\"}", RepositoryId = "Table/t3" });
        db.SaveChanges();

        var service = (ChatAnswerContextService)RuntimeHelpers.GetUninitializedObject(typeof(ChatAnswerContextService));
        Set(typeof(ChatAnswerContextService), service, "_db", db);
        Set(typeof(ChatAnswerContextService), service, "_logger", NullLogger<ChatAnswerContextService>.Instance);

        SemanticViewVertex view = new() { TableId = "t1" };
        var measure = Activator.CreateInstance(view.Measures.GetType().GetGenericArguments()[0])!;
        foreach (var (property, value) in new[] { ("Name", "Revenue"), ("Label", "Revenue"), ("Expression", "SUM(revenue)"), ("BusinessSource", "certified KPI") })
            measure.GetType().GetProperty(property)!.SetValue(measure, value);
        ((System.Collections.IList)view.Measures).Add(measure);

        var context = new OrchestrationContext
        {
            Message = "q",
            CertifiedOnly = true,
            Sources = new() { new SourceRequest { From = "product", Entity = "1" } },
            ScopedMetadata = new()
            {
                new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t1", Name = "flights" } },
                new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t2", Name = "crew" } },
                new TableEmbeddingDto { TableVertex = new TableVertex { Key = "t3", Name = "gates" } },
            },
            SemanticViews = new() { view },
        };
        var answer = await service.BuildAsync(context, extractedTables, sql);
        return answer!.Certified!;
    }

    [Fact]
    public async Task OnlyCertifiedTables_AreAccepted()
    {
        var info = await Certify("SELECT origin, SUM(revenue) FROM flights GROUP BY origin", "flights");
        Assert.False(info.Refused);
        Assert.Contains("Flights", info.Products);
    }

    // finding: the SQL's own tables were not checked, only what the answer's context recognised
    [Fact]
    public async Task ATableOutsideTheChatsProduct_IsRefused_EvenWhenTheExtractionMissedIt()
    {
        var info = await Certify("SELECT SUM(revenue) FROM flights f JOIN gates g ON f.gate = g.gate", "flights");
        Assert.True(info.Refused);
        Assert.Empty(info.Products);
    }

    [Fact]
    public async Task AnUncertifiedAssetsTable_IsRefused_WhenTheAnswerContextDidNotMarkItUsed()
    {
        // the table extraction failed (nothing marked used), but the SQL reads the uncertified asset's table
        var info = await Certify("SELECT SUM(revenue) FROM flights f JOIN crew c ON f.crew_id = c.id");
        Assert.True(info.Refused);
        Assert.Contains("Crew", info.NotUsed);
    }

    [Theory]
    [InlineData("SELECT SUM(revenue) FROM flights, crew")]      // the tables read can't be told for certain
    [InlineData("SELECT SUM(revenue) FROM TABLE(flights)")]
    [InlineData("")]
    public async Task WhenTheTablesReadCantBeTold_ItFailsClosed(string sql) =>
        Assert.True((await Certify(sql, "flights")).Refused);

    // finding: the gate before the query knows only the chat's product; an answer no check ran on is refused
    private static OrchestrationResult Unchecked(OrchestrationContext context, OrchestrationResult result)
    {
        var m = typeof(AgentOrchestrator).GetMethod("CertifiedUnchecked", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (OrchestrationResult)m.Invoke(null, new object[] { context, result })!;
    }

    private static OrchestrationResult Figures() => new()
    {
        Success = true,
        Output = new Conversation { Type = "response", Chunks = new() { new FormatHtmlDto { Data = "There were 42 cancelled flights." } } },
    };

    [Theory]
    [InlineData(Intent.DataAnalysis)]
    [InlineData(Intent.DrillDown)]
    [InlineData(Intent.DataInvestigation)]
    [InlineData(Intent.SchemaExploration)]
    [InlineData(Intent.GeneralChat)]
    public void ADataAnswer_NoCheckRanOn_IsReplacedByTheRefusal(Intent intent)
    {
        var context = new OrchestrationContext { Message = "q", CertifiedOnly = true, IntentInfo = new IntentAgentResponse { Intent = intent } };
        var result = Unchecked(context, Figures());
        var chunks = ((Conversation)result.Output).Chunks!;
        Assert.True(chunks.OfType<FormatAnswerContextDto>().Single().Data.Certified!.Refused);
        Assert.DoesNotContain("42", chunks.OfType<FormatHtmlDto>().Single().Data);
    }

    [Fact]
    public void ACheckedAnswer_OrTheModeOff_IsLeftAlone()
    {
        var figures = Figures();
        var checkedContext = new OrchestrationContext { CertifiedOnly = true, CertifiedChecked = true, IntentInfo = new IntentAgentResponse { Intent = Intent.DataAnalysis } };
        Assert.Same(figures, Unchecked(checkedContext, figures));
        var off = new OrchestrationContext { CertifiedOnly = false, IntentInfo = new IntentAgentResponse { Intent = Intent.DataAnalysis } };
        Assert.Same(figures, Unchecked(off, figures));
    }

    // finding: saving the company default over settings that couldn't be read wiped the other governance settings
    private sealed class UnreadableStore : ArangoGraphService
    {
        public int Writes;
        public UnreadableStore() : base("http://127.0.0.1:1", "none", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task CreateCollectionAsync(string collectionName) => Task.CompletedTask;
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars) => throw new HttpRequestException("store down");
        public override Task<string> UpsertVertexAsync<T>(string collectionName, string key, T document) { Writes++; return Task.FromResult(key); }
    }

    private sealed class Company : ICurrentUserContext
    {
        public long UserId => 1;
        public long CompanyId { get; init; }
        public long RoleId => 1;
    }

    [Fact]
    public async Task SavingTheDefault_WhenTheSettingsCantBeRead_WritesNothing()
    {
        var store = new UnreadableStore();
        var gs = new GovernanceSettingsService(store, NullLogger<GovernanceSettingsService>.Instance);
        await Assert.ThrowsAsync<GovernanceSettingsUnavailableException>(() => gs.SaveCertifiedSourcesAsync(987101, "on", "admin"));
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task Put_WhenTheSettingsCantBeRead_Is503_AndWritesNothing()
    {
        var store = new UnreadableStore();
        var gs = new GovernanceSettingsService(store, NullLogger<GovernanceSettingsService>.Instance);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("scope", "governance:governancePage"), new Claim("scope", "roles:roleUpdate"), new Claim("company_id", "987102") }, "test"));
        var controller = new CertifiedSourcesController(new ConfigurationBuilder().Build(), gs, new Company { CompanyId = 987102 })
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = user } },
        };
        var res = await controller.Put(new CertifiedSourcesController.ModePayload("on"));
        Assert.Equal(503, Assert.IsType<ObjectResult>(res).StatusCode);
        Assert.Equal(0, store.Writes);
    }
}
