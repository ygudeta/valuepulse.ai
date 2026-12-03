using ValuePulse.Backend.API.Services.OntologyAutomations;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using Xunit;
using Agent = ValuePulse.Backend.API.Service.OntologyAgent;

namespace GroundTests;

public class AutomationLogicTests
{
    [Fact]
    public void Relative_dates_resolve_against_today()
    {
        var now = new DateTime(2026, 11, 27, 15, 0, 0, DateTimeKind.Utc);
        Assert.Equal("2026-11-27", OntologyAutomationService.ResolveRelative("today", now));
        Assert.Equal("2026-11-26", OntologyAutomationService.ResolveRelative(" Today - 1 ", now));
        Assert.Equal("2026-12-04", OntologyAutomationService.ResolveRelative("today+7", now));
        Assert.Equal("2026-09-25", OntologyAutomationService.ResolveRelative("2026-09-25", now));
        Assert.Equal("B", OntologyAutomationService.ResolveRelative("B", now));
    }

    [Theory]
    [InlineData(1289, ">", 100, true)]
    [InlineData(100, ">", 100, false)]
    [InlineData(100, ">=", 100, true)]
    [InlineData(3, "<", 5, true)]
    [InlineData(5, "=", 5, true)]
    [InlineData(5, "!=", 5, false)]
    [InlineData(5, "drop table", 5, false)]
    public void Compare(double v, string op, double t, bool met) => Assert.Equal(met, OntologyAutomationService.Compare(v, op, t));

    [Fact]
    public void Thin_entities_get_every_business_column()
    {
        var concept = new DiscoveredConcept { Name = "Flight", Attributes = new() { new DiscoveredAttribute { Name = "Flight Date", Column = "flight_date" } } };
        var cols = new List<ColumnVertex>
        {
            new() { Name = "flight_id", DataType = "STRING", OrdinalPosition = 1 },
            new() { Name = "flight_date", DataType = "DATE", OrdinalPosition = 2 },
            new() { Name = "dep_delay", DataType = "INT64", OrdinalPosition = 3 },
            new() { Name = "cancellation_code", DataType = "STRING", OrdinalPosition = 4 },
            new() { Name = "is_diverted", DataType = "INT64", OrdinalPosition = 5 },
            new() { Name = "_ingested_at", DataType = "TIMESTAMP", OrdinalPosition = 6 },
            new() { Name = "source_file", DataType = "STRING", OrdinalPosition = 7 },
            new() { Name = "crs_dep_time", DataType = "TIMESTAMP", OrdinalPosition = 8 },
        };
        Agent.CompleteAttributes(concept, cols);
        Assert.Equal(new[] { "flight_date", "flight_id", "dep_delay", "cancellation_code", "is_diverted", "crs_dep_time" }, concept.Attributes.Select(a => a.Column));
        Assert.Equal("Flight Date", concept.Attributes[0].Name); // the LLM's curated one stays first
        var role = concept.Attributes.ToDictionary(a => a.Column!, a => a.Role);
        Assert.Equal("identifier", role["flight_id"]);
        Assert.Equal("measure", role["dep_delay"]);
        Assert.Equal("dimension", role["cancellation_code"]);
        Assert.Equal("dimension", role["is_diverted"]);
        Assert.Equal("temporal", role["crs_dep_time"]);
        Assert.Equal("Dep Delay", concept.Attributes.First(a => a.Column == "dep_delay").Name);
        Assert.Equal("Crs Dep Time", concept.Attributes.First(a => a.Column == "crs_dep_time").Name);
    }

    [Fact]
    public void Name_clash_keeps_both_attributes()
    {
        var concept = new DiscoveredConcept { Name = "X", Attributes = new() { new DiscoveredAttribute { Name = "Status", Column = "status_code" } } };
        Agent.CompleteAttributes(concept, new List<ColumnVertex> { new() { Name = "status", DataType = "VARCHAR" } });
        Assert.Equal(new[] { "Status", "Status (status)" }, concept.Attributes.Select(a => a.Name));
    }
}

public class ResearchTablesTests
{
    [Theory]
    [InlineData("SELECT * FROM `braided-haiku-462121-i1`.`vp_decisioniq`.`airline_ops`.`flight` f JOIN `p-1`.`c`.`n`.`airport` a ON 1=1", "`braided-haiku-462121-i1`.`vp_decisioniq`.`airline_ops`.`flight`|`p-1`.`c`.`n`.`airport`")]
    [InlineData("select x from airline.flights join dbo.airports on 1=1", "airline.flights|dbo.airports")]
    public void Finds_tables(string sql, string expected) =>
        Assert.Equal(expected.Split('|'), ValuePulse.Backend.API.Hubs.ChatResearchService.TablesIn(sql).ToArray());
}
