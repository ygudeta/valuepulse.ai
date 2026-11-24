using FluentAssertions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Pure unit tests for the ontology attribute grounding guardrail and the data-tab query shape.
/// Columns mirror industry.airlines.flight. No external dependencies – runs offline.
/// </summary>
public class OntologyGroundingTests
{
    private static ColumnVertex Col(string name, string display, params string[] synonyms) => new()
    {
        Name = name,
        DataType = "STRING",
        SemanticProfile = new SemanticProfile { DisplayName = display, Synonyms = synonyms.ToList() },
    };

    private static readonly List<ColumnVertex> Flight = new()
    {
        Col("actual_arrival", "Actual Arrival", "arrived at"),
        Col("flight_id", "Flight ID", "flight record ID"),
        Col("flight_number", "Flight Number", "flight code"),
        Col("route_code", "Route Code", "city pair"),
        Col("aircraft_id", "Aircraft ID", "tail number"),
        Col("status", "Status", "flight status"),
        Col("delay_minutes", "Delay Minutes", "minutes late"),
        Col("delay_reason", "Delay Reason", "delay cause", "delay code"),
        Col("flight_date", "Flight Date", "service date"),
    };

    [Theory]
    [InlineData("Flight Number", null, "flight_number")]   // physical name
    [InlineData("Flight Date", null, "flight_date")]
    [InlineData("Tail Number", null, "aircraft_id")]       // curated synonym
    [InlineData("Delay Cause", null, "delay_reason")]
    [InlineData("Anything", "ROUTE_CODE", "route_code")]   // declared column wins, case-insensitive
    public void Resolve_GroundsRealColumns(string name, string? declared, string expected) =>
        OntologyGrounding.Resolve(name, declared, Flight).Should().Be(expected);

    [Theory]
    [InlineData("Delay Category", null)]                   // the hallucination seen on the Flight data tab
    [InlineData("Delay", null)]                            // no partial / fuzzy matching
    [InlineData("Flight Number", "flight_num")]            // a declared column that doesn't exist is not rescued by the name
    public void Resolve_LeavesHallucinationsUngrounded(string name, string? declared) =>
        OntologyGrounding.Resolve(name, declared, Flight).Should().BeNull();

    [Fact]
    public void Ungrounded_ListsOnlyAttributesWithoutAColumn()
    {
        var entity = new BusinessEntity
        {
            Name = "Flight",
            KeyAttributes = new()
            {
                new EntityAttribute { Name = "Flight Number" },
                new EntityAttribute { Name = "Delay Category" },
                new EntityAttribute { Name = "Status" },
            },
        };
        OntologyGrounding.Ungrounded(entity, Flight).Should().Equal("Delay Category");
        // Nothing to check against (unmapped entity / metadata unavailable): never flag.
        OntologyGrounding.Ungrounded(entity, null).Should().BeEmpty();
    }

    [Fact]
    public void ResolvePrimaryKey_UsesTableIdNotAForeignKey()
    {
        OntologyGrounding.ResolvePrimaryKey(Flight, "industry.airlines.flight").Should().Be("flight_id");
        OntologyGrounding.ResolvePrimaryKey(Flight, "industry.airlines.crew").Should().BeNull(); // aircraft_id/flight_id are FKs there
        var flagged = Flight.Select(c => new ColumnVertex { Name = c.Name, IsPrimaryKey = c.Name == "flight_number" }).ToList();
        OntologyGrounding.ResolvePrimaryKey(flagged, "industry.airlines.flight").Should().Be("flight_number");
    }

    [Fact]
    public void DataQuery_OrdersByIdentityColumn()
    {
        OntologyGraphExplorerService.BuildSelect("databricks", "industry.airlines.flight", null, 96, 192, null, "flight_id")
            .Should().Be("SELECT * FROM `industry`.`airlines`.`flight` ORDER BY `flight_id` LIMIT 96 OFFSET 192");
        OntologyGraphExplorerService.BuildSelect("sqlserver", "dbo.flight", null, 50, 50, null, "flight_id")
            .Should().Be("SELECT * FROM [dbo].[flight] ORDER BY [flight_id] OFFSET 50 ROWS FETCH NEXT 50 ROWS ONLY");
        // Unknown identity: unchanged (the paginator adds its own order).
        OntologyGraphExplorerService.BuildSelect("postgres", "public.flight", null, 10)
            .Should().Be("SELECT * FROM \"public\".\"flight\" LIMIT 10");
    }

    [Theory]
    [InlineData("flight-FLT-0000006~a1b2c3d4", "flight", "FLT-0000006")]   // inferred id + row hash
    [InlineData("flight-FLT-0000006", "flight", "FLT-0000006")]            // declared PK, no hash
    [InlineData("route-A~B", "route", "A~B")]                              // '~' inside the id is kept
    [InlineData("flight-DL8808", "route", null)]                           // other entity
    [InlineData("flight-", "flight", null)]
    public void ParseIdentityKey_ExtractsTheQueryableId(string key, string shortId, string? expected) =>
        OntologyGraphExplorerService.ParseIdentityKey(key, shortId).Should().Be(expected);

    // ---- join paths (real airlines semantic-view joins)

    private static SemanticViewVertex View(params (string target, string join)[] rels) => new()
    {
        Relationships = rels.Select(r => new Relationship { TargetTableId = r.target, JoinExpression = r.join }).ToList(),
    };

    private static readonly SemanticViewVertex RouteView = View(
        ("T_route_airport", "LEFT JOIN industry.airlines.route_airport ON industry.airlines.route.route_code = industry.airlines.route_airport.route_code"),
        ("T_airport", "LEFT JOIN industry.airlines.airport ON industry.airlines.route.origin_airport = industry.airlines.airport.airport_code"),
        ("T_airport", "LEFT JOIN industry.airlines.airport ON industry.airlines.route.destination_airport = industry.airlines.airport.airport_code"));

    private static readonly SemanticViewVertex AirportView = View(
        ("T_route_airport", "LEFT JOIN industry.airlines.route_airport ON industry.airlines.airport.airport_code = industry.airlines.route_airport.airport_code"),
        ("T_route", "LEFT JOIN industry.airlines.route ON industry.airlines.airport.airport_code = industry.airlines.route.origin_airport"),
        ("T_route", "LEFT JOIN industry.airlines.route ON industry.airlines.airport.airport_code = industry.airlines.route.destination_airport"));

    [Fact]
    public void ResolveAllLinkColumns_KeepsBothEndpointsOfARoute()
    {
        var pairs = OntologyGraphExplorerService.ResolveAllLinkColumns(
            null, "industry.airlines.route", "Table/T_route", RouteView,
            null, "industry.airlines.airport", "Table/T_airport", AirportView);
        pairs.Should().BeEquivalentTo(new[]
        {
            ("origin_airport", "airport_code"),
            ("destination_airport", "airport_code"),
        });
    }

    [Fact]
    public void ResolveAllLinkColumns_NeverConfusesRouteWithRouteAirport()
    {
        // Same views, but no target ids: only the "JOIN <table> ON" text can match.
        var routeView = View(RouteView.Relationships.Select(r => ((string)null!, r.JoinExpression)).ToArray());
        var airportView = View(AirportView.Relationships.Select(r => ((string)null!, r.JoinExpression)).ToArray());
        var pairs = OntologyGraphExplorerService.ResolveAllLinkColumns(
            null, "industry.airlines.airport", "Table/T_airport", airportView,
            null, "industry.airlines.route", "Table/T_route", routeView);
        pairs.Should().BeEquivalentTo(new[]
        {
            ("airport_code", "origin_airport"),
            ("airport_code", "destination_airport"),
        });
    }

    [Theory]
    [InlineData("flight_id", "booking_id", true)]    // booking's first attribute links to a flight
    [InlineData("crew_id", null, true)]              // junction row, no own id
    [InlineData("aircraft_id", "aircraft_id", false)] // the row's own id
    [InlineData("flight_number", "flight_id", false)] // a business code, not a link
    public void IsForeignIdColumn_SpotsLinksToOtherTables(string column, string? ownId, bool expected) =>
        OntologyGraphExplorerService.IsForeignIdColumn(column, ownId!).Should().Be(expected);

    [Theory]
    [InlineData("SELECT f.* FROM flight f JOIN d ON d.id = f.d_id WHERE d.a = 'SLC' ORDER BY f.flight_date DESC LIMIT 10",
                "SELECT f.* FROM flight f JOIN d ON d.id = f.d_id WHERE d.a = 'SLC'")]
    [InlineData("SELECT * FROM r ORDER BY (SELECT COUNT(*) FROM b WHERE b.r = r.id) DESC LIMIT 10 OFFSET 5",
                "SELECT * FROM r ORDER BY (SELECT COUNT(*) FROM b WHERE b.r = r.id) DESC")] // ORDER BY with a subquery is kept (still countable)
    [InlineData("SELECT TOP 10 * FROM t ORDER BY x", "SELECT * FROM t")]
    [InlineData("SELECT * FROM t WHERE x IN (SELECT y FROM u ORDER BY y LIMIT 3);", "SELECT * FROM t WHERE x IN (SELECT y FROM u ORDER BY y LIMIT 3)")]
    public void StripLimitAndTrailingOrder_MakesTheQuestionCountable(string sql, string expected) =>
        OntologyGraphExplorerService.StripLimitAndTrailingOrder(sql).Should().Be(expected);
}
