using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools.Helpers;
using G = ValuePulse.Backend.Models.Graph.Semantic;

namespace GroundTests;

public class MetricViewTests
{
    static G.Relationship R(string target, string sql) => new() { TargetTableId = target, JoinExpression = sql };
    static G.Dimension D(string n, string? label = null) => new() { Name = n, Label = label ?? n, Expression = n, DataType = "string" };

    static OrchestrationContext Ctx() => new()
    {
        Datasets = new() { new() { Id = "F", Name = "Airline Flight Operations Records Product" } },
        SemanticViews = new()
        {
            new G.SemanticViewVertex
            {
                TableId = "F",
                Measures = new() { new G.Measure { Name = "on_time_rate", Label = "On-Time Rate", Expression = "AVG(x)" } },
                Dimensions = new() { D("flight_date"), D("departure_airport") },
                Relationships = new()
                {
                    R("A", "LEFT JOIN industry.airlines.airport ON industry.airlines.flight.departure_airport = industry.airlines.airport.airport_code"),
                    R("A", "LEFT JOIN industry.airlines.airport ON industry.airlines.flight.arrival_airport = industry.airlines.airport.airport_code"),
                    R("RT", "LEFT JOIN industry.airlines.route ON industry.airlines.flight.route_code = industry.airlines.route.route_code"),
                    R("B", "LEFT JOIN industry.airlines.booking ON industry.airlines.flight.flight_id = industry.airlines.booking.flight_id"),
                },
            },
            new G.SemanticViewVertex { TableId = "A", TableColumns = new() { D("latitude"), D("longitude"), D("source_file") }, Dimensions = new() { D("airport_code"), D("city", "City"), D("hub_type", "Hub Type"), D("source_file"), new G.Dimension { Name = "tz_label", Label = "Timezone", Expression = "COALESCE(timezone,'?')", DataType = "string" } } },
            new G.SemanticViewVertex { TableId = "RT", Dimensions = new() { D("route_code"), D("route_type", "Route Type") } },
            new G.SemanticViewVertex { TableId = "B", Measures = new() { new G.Measure { Name = "revenue" } }, Dimensions = new() { D("fare_class") } },
        },
    };

    [Fact]
    public void Parses_join_from_the_base_side()
    {
        var p = MetricViews.Parse("LEFT JOIN industry.airlines.airport ON industry.airlines.airport.airport_code = industry.airlines.flight.departure_airport");
        Assert.Equal(("industry.airlines.airport", "industry.airlines.flight", "departure_airport", "airport_code"), p!.Value);
    }

    [Fact]
    public void Only_unique_lookups_join_and_roles_are_named()
    {
        var ctx = Ctx();
        // airport_code and route_code are unique; booking.flight_id is not (a join would multiply flights)
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => c != "flight_id");
        var mv = Assert.Single(ctx.MetricViews);
        Assert.Equal("Airline Flight Operations Records + Departure airport, Arrival airport, Route", mv.Name);
        Assert.DoesNotContain(mv.Joins, j => j.TargetTable.EndsWith("booking"));
        var dep = mv.Joins.First(j => j.Role == "Departure airport");
        Assert.Equal("LEFT JOIN industry.airlines.airport AS j_departure_airport ON industry.airlines.flight.departure_airport = j_departure_airport.airport_code", dep.Sql);
        // the join key, load metadata and computed fields are not offered
        // coordinates come from the table's plain columns (maps need them)
        Assert.Equal(new[] { "city", "hub_type", "latitude", "longitude" }, dep.Dimensions.Select(d => d.Name));
    }

    [Fact]
    public void Unchecked_lookups_are_left_out()
    {
        var ctx = Ctx();
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => null);
        Assert.Empty(ctx.MetricViews);
    }

    [Fact]
    public void Picked_fields_resolve_with_their_join()
    {
        var ctx = Ctx();
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => c != "flight_id");
        var ds = Assert.Single(MetricViews.AsDatasets(ctx));
        Assert.Contains(ds.Dimensions, d => d.Name == "Arrival airport · City" && d.Id == "mv:F|j_arrival_airport|city");
        Assert.Contains(ds.Measures, m => m.Id == "mv:F||on_time_rate");

        var city = MetricViews.Resolve(ctx, "mv:F|j_arrival_airport|city")!.Value.dim!;
        Assert.Equal("j_arrival_airport.city", city.Expression);
        Assert.Equal("A", city.SourceTableId);
        Assert.Equal("industry.airlines.flight", city.JoinBase);
        Assert.Contains("ON industry.airlines.flight.arrival_airport = j_arrival_airport.airport_code", city.Join);

        var rate = MetricViews.Resolve(ctx, "mv:F||on_time_rate")!.Value.metric!;
        Assert.Equal("F", rate.SourceTableId);
        Assert.Null(MetricViews.Resolve(ctx, "city"));
    }

    [Fact]
    public void Planner_fields_from_a_view_become_joined_fields()
    {
        var ctx = Ctx();
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => c != "flight_id");
        var d = MetricViews.ResolvePlanned(ctx, new DimensionInfo { Id = "j_route|route_type", Name = "Route Type", SourceTableId = "mv:F" });
        Assert.Equal("j_route.route_type", d!.Expression);
        Assert.Contains("PlannerBlock", nameof(MetricViews.PlannerBlock));
        Assert.Contains("j_departure_airport = Departure airport: city, hub_type", MetricViews.PlannerBlock(ctx));
    }

    [Fact]
    public void Coordinates_of_a_lookup_resolve_for_a_map()
    {
        var ctx = Ctx();
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => c != "flight_id");
        var lat = MetricViews.Resolve(ctx, "mv:F|j_departure_airport|latitude")!.Value.dim!;
        Assert.Equal("j_departure_airport.latitude", lat.Expression);
        Assert.Contains(MetricViews.AsDatasets(ctx)[0].Dimensions, d => d.Name == "Departure airport · longitude");
    }

    static (OrchestrationContext ctx, DashboardSuggestion map) Map(params DimensionInfo[] dims)
    {
        var ctx = Ctx();
        ctx.MetricViews = MetricViews.Build(ctx, (t, c) => c != "flight_id");
        var w = new DashboardSuggestion
        {
            Title = "Flights on a map", VisualPattern = "Geospatial",
            Metrics = new() { new MetricInfo { Id = "on_time_rate", SourceTableId = "F", Expression = "AVG(x)" } },
            Dimensions = dims.ToList(),
        };
        DashboardAgent.EnforceMapCoordinates(new() { w }, ctx);
        return (ctx, w);
    }

    [Fact]
    public void Map_on_a_joined_location_reads_coordinates_through_the_same_lookup()
    {
        var ctx0 = Ctx(); ctx0.MetricViews = MetricViews.Build(ctx0, (t, c) => c != "flight_id");
        var city = MetricViews.Resolve(ctx0, "mv:F|j_arrival_airport|city")!.Value.dim!;
        var (_, w) = Map(city);
        Assert.Contains(w.Dimensions, d => d.Expression == "j_arrival_airport.latitude" && d.Join!.Contains("arrival_airport"));
        Assert.Contains(w.Dimensions, d => d.Expression == "j_arrival_airport.longitude");
    }

    [Fact]
    public void Map_on_the_base_location_column_joins_its_lookup()
    {
        var (_, w) = Map(new DimensionInfo { Id = "departure_airport", Name = "Departure Airport", Expression = "departure_airport", SourceTableId = "F" });
        var lat = w.Dimensions.Single(d => d.SqlAlias == "latitude");
        Assert.Equal("j_departure_airport.latitude", lat.Expression);
        Assert.Contains("ON industry.airlines.flight.departure_airport = j_departure_airport.airport_code", lat.Join);
    }

    [Fact]
    public void Map_with_no_location_takes_the_first_located_lookup_and_its_key()
    {
        var (_, w) = Map();
        Assert.Equal(new[] { "industry.airlines.flight.departure_airport", "j_departure_airport.latitude", "j_departure_airport.longitude" }, w.Dimensions.Select(d => d.Expression));
        Assert.Equal("Geospatial", w.VisualPattern);
    }
}
