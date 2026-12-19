using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Hubs;

/// <summary>
/// "Certified sources only": a formula counts as certified only for the data it was certified on. A KPI certified for
/// another product's table (or for no table) does not make a query on this product's table certified.
/// </summary>
public class CertifiedSourcesFormulaScopeTests
{
    private static void Set(Type type, object target, string field, object value) =>
        type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    /// <summary>
    /// Product A (1) has a certified asset on "flights" (t1); product B (10) has a certified asset on "bookings" (t9).
    /// The chat is on product A and its SQL reads only "flights". One certified KPI "AVG(fare)" is saved on <paramref name="kpiTable"/>.
    /// </summary>
    private static async Task<CertifiedSourcesInfo> Certify(string? kpiTable, string sql = "SELECT origin, AVG(fare) AS avg_fare FROM flights GROUP BY origin")
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        const string certified = "{\"Status\":\"certified\"}";
        db.Products.AddRange(
            new ProductDB { Id = 1, Name = "Ops Product", Kit = "360", Status = "published", CertificationJson = certified, Assets = new() { 2 } },
            new ProductDB { Id = 2, Name = "Flights Product", Kit = "table", Status = "published", CertificationJson = certified, RepositoryId = "Table/t1" },
            new ProductDB { Id = 10, Name = "Sales Product", Kit = "360", Status = "published", CertificationJson = certified, Assets = new() { 11 } },
            new ProductDB { Id = 11, Name = "Bookings Product", Kit = "table", Status = "published", CertificationJson = certified, RepositoryId = "Table/t9" });
        db.SaveChanges();

        var service = (ChatAnswerContextService)RuntimeHelpers.GetUninitializedObject(typeof(ChatAnswerContextService));
        Set(typeof(ChatAnswerContextService), service, "_db", db);
        Set(typeof(ChatAnswerContextService), service, "_logger", NullLogger<ChatAnswerContextService>.Instance);

        var k = new DashboardBusinessKnowledge();
        k.SavedKpis.Add(new KPIVertex { Title = "Average fare", Expression = "AVG(fare)", TableId = kpiTable!, IsValid = true, Certified = true });

        var answer = new AnswerContext
        {
            ProductId = 1,
            Assets = new() { new AnswerAsset { Id = 2, Name = "Flights", TableKey = "t1", Table = "flights", Used = true } },
        };
        var context = new OrchestrationContext { Message = "q", CertifiedOnly = true };
        var method = typeof(ChatAnswerContextService).GetMethod("CertifiedInfoAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return await (Task<CertifiedSourcesInfo>)method.Invoke(service, new object?[] { context, 1L, answer, null, k, sql })!;
    }

    [Fact]
    public async Task AFormulaCertifiedForAnotherProduct_DoesNotCertifyThisProductsQuery()
    {
        var info = await Certify("Table/t9");
        Assert.True(info.Refused);
        Assert.Empty(info.Products);
    }

    [Fact]
    public async Task TheSameFormulaCertifiedForThisProduct_IsAccepted()
    {
        var info = await Certify("Table/t1");
        Assert.False(info.Refused);
        Assert.Contains("Flights", info.Products);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task AFormulaWithNoTable_FailsClosed(string? kpiTable) => Assert.True((await Certify(kpiTable)).Refused);
}
