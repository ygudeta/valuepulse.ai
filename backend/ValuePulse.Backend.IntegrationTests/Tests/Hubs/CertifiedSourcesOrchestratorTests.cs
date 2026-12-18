using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// "Certified sources only" at the orchestrator: the gate that refuses before any query, the check after the SQL ran,
/// and the company default that fails closed when it cannot be read. The orchestrator has many collaborators the gate does
/// not touch, so it is created without them and only its scope factory and logger are set.
/// </summary>
public class CertifiedSourcesOrchestratorTests
{
    private static AgentOrchestrator Orchestrator(AppDbContext seeded, string dbName)
    {
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName))
            .BuildServiceProvider();
        var o = (AgentOrchestrator)RuntimeHelpers.GetUninitializedObject(typeof(AgentOrchestrator));
        Set(o, "_scopes", services.GetRequiredService<IServiceScopeFactory>());
        Set(o, "_logger", NullLogger<AgentOrchestrator>.Instance);
        return o;
    }

    private static void Set(object target, string field, object value) =>
        typeof(AgentOrchestrator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static AppDbContext Db(string name, params ProductDB[] products)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);
        db.Products.AddRange(products);
        db.SaveChanges();
        return db;
    }

    private static ProductDB Product(long id, string name, string status, string? cert, params long[] assets) => new()
    {
        Id = id, Name = name, Kit = "360", Status = status, CertificationJson = cert == null ? null : "{\"Status\":\"" + cert + "\"}", Assets = assets.ToList(),
    };

    private static OrchestrationContext Chat(long? productId) => new()
    {
        Message = "how many cancelled flights?",
        CertifiedOnly = true,
        Sources = productId == null ? new() : new() { new SourceRequest { From = "product", Entity = productId.ToString() } },
    };

    private static async Task<OrchestrationResult?> Gate(AgentOrchestrator o, OrchestrationContext c)
    {
        var m = typeof(AgentOrchestrator).GetMethod("CertifiedGateAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return await (Task<OrchestrationResult?>)m.Invoke(o, new object[] { c })!;
    }

    private static CertifiedSourcesInfo? CertifiedOf(OrchestrationResult r) =>
        ((Conversation)r.Output!).Chunks!.OfType<FormatAnswerContextDto>().Single().Data.Certified;

    [Fact]
    public async Task Gate_RefusesAnUncertifiedProduct_BeforeAnyQuery()
    {
        var name = Guid.NewGuid().ToString();
        var db = Db(name, Product(1, "Flights Product", "published", "draft"));
        var res = await Gate(Orchestrator(db, name), Chat(1));
        Assert.NotNull(res);
        Assert.True(CertifiedOf(res!)!.Refused);
    }

    [Fact]
    public async Task Gate_RefusesWhenAnAssetBehindTheProductIsUncertified()
    {
        var name = Guid.NewGuid().ToString();
        var db = Db(name, Product(1, "Flights Product", "published", "certified", 2), Product(2, "Delays", "published", "pending"));
        var res = await Gate(Orchestrator(db, name), Chat(1));
        Assert.NotNull(res);
        Assert.True(CertifiedOf(res!)!.Refused);
    }

    [Fact]
    public async Task Gate_RefusesAnArchivedProduct_AndAChatWithNoProduct()
    {
        var name = Guid.NewGuid().ToString();
        var db = Db(name, Product(1, "Old Product", "archived", "certified"));
        var o = Orchestrator(db, name);
        Assert.NotNull(await Gate(o, Chat(1)));
        Assert.NotNull(await Gate(o, Chat(null)));
        Assert.NotNull(await Gate(o, Chat(99))); // not found
    }

    [Fact]
    public async Task Gate_LetsACertifiedProductThrough()
    {
        var name = Guid.NewGuid().ToString();
        var db = Db(name, Product(1, "Flights Product", "published", "certified", 2), Product(2, "Delays", "published", "certified"));
        Assert.Null(await Gate(Orchestrator(db, name), Chat(1)));
    }

    [Fact]
    public void PostSql_AnUncertifiedMetric_IsRefused_AndUnknownSourcesFailClosed()
    {
        var m = typeof(AgentOrchestrator).GetMethod("CertifiedViolation", BindingFlags.Static | BindingFlags.NonPublic)!;
        var refused = new AnswerContext { Question = "q", Certified = new() { Refused = true, Reason = "It would need a metric that isn't certified." } };
        var r1 = (OrchestrationResult?)m.Invoke(null, new object?[] { refused });
        Assert.NotNull(r1);
        Assert.True(CertifiedOf(r1!)!.Refused);

        var unchecked1 = (OrchestrationResult?)m.Invoke(null, new object?[] { new AnswerContext { Question = "q", Certified = null } });
        Assert.NotNull(unchecked1);

        var clean = new AnswerContext { Question = "q", Certified = new() { Refused = false } };
        Assert.Null(m.Invoke(null, new object?[] { clean }));
    }

    [Theory]
    [InlineData("off", true, 7, false)] // a client can't turn the mode on when the company has it off
    [InlineData(null, true, 7, false)]
    [InlineData("on", false, 7, true)]
    [InlineData("choose", true, 7, true)]
    [InlineData("choose", false, 7, false)]
    [InlineData("off", true, 0, true)] // no company on the context: never cleared
    public async Task CompanyDefault_IsTheExactPolicyForEveryEntryPoint(string? company, bool sent, long tenant, bool expected)
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PulseIQ:CertifiedSourcesMode"] = company }).Build())
            .BuildServiceProvider();
        var o = (AgentOrchestrator)RuntimeHelpers.GetUninitializedObject(typeof(AgentOrchestrator));
        Set(o, "_scopes", services.GetRequiredService<IServiceScopeFactory>());
        var context = new OrchestrationContext { TenantId = tenant, CertifiedOnly = sent };

        var m = typeof(AgentOrchestrator).GetMethod("ApplyCompanyCertifiedModeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)m.Invoke(o, new object[] { context })!;

        Assert.Equal(expected, context.CertifiedOnly);
    }

    [Fact]
    public async Task TheCheckedFlag_DoesNotCarryOverToTheNextQuestion()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PulseIQ:CertifiedSourcesMode"] = "on" }).Build())
            .BuildServiceProvider();
        var o = (AgentOrchestrator)RuntimeHelpers.GetUninitializedObject(typeof(AgentOrchestrator));
        Set(o, "_scopes", services.GetRequiredService<IServiceScopeFactory>());
        var context = new OrchestrationContext { TenantId = 7, CertifiedOnly = true, CertifiedChecked = true };

        var m = typeof(AgentOrchestrator).GetMethod("ApplyCompanyCertifiedModeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)m.Invoke(o, new object[] { context })!;

        Assert.False(context.CertifiedChecked);
    }

    [Fact]
    public async Task CompanyDefault_FailsClosed_WhenTheStoreIsUnreadableAndNothingWasLoaded()
    {
        // no database listens on this port: the read fails, and this company was never loaded
        var arango = new ArangoGraphService("http://127.0.0.1:1", "none", "u", "p", NullLogger<ArangoGraphService>.Instance);
        var gs = new GovernanceSettingsService(arango, NullLogger<GovernanceSettingsService>.Instance);
        var services = new ServiceCollection().AddSingleton(gs).BuildServiceProvider();

        var (_, readable) = await gs.GetWithStatusAsync(987001);
        Assert.False(readable);
        var mode = await CertifiedSourcesController.CompanyModeAsync(services, "987001");
        Assert.Equal(CertifiedSourcesPolicy.On, CertifiedSourcesPolicy.NormalizeMode(mode));
    }
}
