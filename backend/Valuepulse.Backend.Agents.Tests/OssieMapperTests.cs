using Valuepulse.Backend.Agents.Ossie;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Tests;

public class OssieMapperTests
{
    // ------------------------------------------------------------------ an airline product on Databricks

    private static ColumnVertex Col(string name, string type, string? description = null, bool pk = false, bool person = false, string? refTable = null, string? refCol = null) => new()
    {
        Name = name,
        DataType = type,
        Description = description,
        IsPrimaryKey = pk,
        IsForeignKey = refTable != null,
        ReferencedTable = refTable,
        ReferencedColumn = refCol,
        Stewardship = person ? new ColumnStewardship { DescriptionBy = "person", DescriptionByName = "Maya Chen" } : null,
        DataProfile = name == "dep_delay" ? new ColumnDataProfile { Rows = 1200, Distinct = 310, Min = "-12", Max = "487" } : null,
    };

    private static Dimension Dim(string name, string type, string? expr = null, bool time = false, string derivation = "Physical", params string[] synonyms) => new()
    {
        Name = name,
        Label = name.Replace('_', ' '),
        Description = $"The {name.Replace('_', ' ')}",
        DataType = type,
        Expression = expr ?? name,
        SourceColumn = expr == null ? name : null!,
        DerivationType = derivation,
        IsTimeHierarchy = time,
        IsValid = true,
        Synonyms = synonyms.ToList(),
    };

    private static Measure Meas(string name, string expr, string? label = null, params string[] synonyms) => new()
    {
        Name = name,
        Label = label ?? name,
        Description = $"{label ?? name} across flights",
        DataType = "double",
        Expression = expr,
        IsValid = true,
        Synonyms = synonyms.ToList(),
    };

    private static OssieModelInput Airline()
    {
        var flights = new SemanticViewVertex
        {
            TableId = "flights_key",
            Label = "flights",
            Description = "One commercial passenger flight leg.",
            RowGranularity = "One row per scheduled flight leg",
            Status = "validated",
            Method = "heuristic+llm+stats",
            Version = 1,
            UniqueKey = new() { "flight_id" },
            Provenance = new Provenance { SourceSystem = "Databricks", SourceTable = "airline.ops.flights" },
            Dimensions = new()
            {
                Dim("carrier_code", "string", synonyms: "airline"),
                Dim("flight_date", "date", time: true),
                Dim("origin", "string"),
                Dim("delay_bucket", "string", "CASE WHEN dep_delay > 15 THEN 'late' ELSE 'on time' END", derivation: "Binning"),
                Dim("flight_month", "date", "DATE_TRUNC('month', flight_date)", time: true, derivation: "TimeGrain"),
            },
            Measures = new()
            {
                Meas("avg_departure_delay", "AVG(dep_delay)", "Average departure delay", "avg delay", "mean departure delay"),
                Meas("dep_delay", "SUM(dep_delay)", "Total departure delay minutes"),
                Meas("flight_count", "COUNT(DISTINCT flight_id)", "Flights"),
                Meas("cancellation_rate", "SUM(CASE WHEN cancelled THEN 1 ELSE 0 END) / COUNT(*)", "Cancellation rate"),
            },
            Relationships = new()
            {
                new Relationship
                {
                    Name = "airline.ops.flights (carrier_code) → airline.ops.carriers (code)",
                    TargetTableId = "Table/carriers_key",
                    JoinExpression = "LEFT JOIN airline.ops.carriers ON airline.ops.flights.carrier_code = airline.ops.carriers.code",
                    Confidence = "Verified",
                    Description = "Discovered from a database foreign key constraint.",
                    Cardinality = "ManyToOne",
                },
                new Relationship
                {
                    Name = "flights to origin airport",
                    TargetTableId = "Table/airports_key",
                    JoinExpression = "LEFT JOIN airline.ops.airports ON airline.ops.airports.iata_code = airline.ops.flights.origin",
                    Confidence = "Inferred",
                    OverlapScore = 0.98,
                    Cardinality = "ManyToOne",
                },
                new Relationship
                {
                    Name = "flights → aircraft (outside this product)",
                    TargetTableId = "Table/aircraft_key",
                    JoinExpression = "LEFT JOIN airline.fleet.aircraft ON airline.ops.flights.tail_nr = airline.fleet.aircraft.tail_nr",
                    Confidence = "Inferred",
                },
            },
            Kpis = new() { new Kpi { Title = "On-time performance", Expression = "AVG(CASE WHEN dep_delay <= 15 THEN 1 ELSE 0 END)", IsValid = true } },
        };
        var flightCols = new List<ColumnVertex>
        {
            Col("flight_id", "bigint", "Flight leg identifier", pk: true),
            Col("flight_date", "date", "Scheduled departure date"),
            Col("carrier_code", "string", "IATA carrier code", refTable: "carriers_key", refCol: "code"),
            Col("origin", "string", "Origin airport IATA code", person: true),
            Col("dest", "string", "Destination airport IATA code"),
            Col("dep_delay", "double", "Departure delay in minutes (negative = early)", person: true),
            Col("arr_delay", "double", "Arrival delay in minutes"),
            Col("cancelled", "boolean", "1 when the flight was cancelled"),
            Col("tail_nr", "string", "Aircraft tail number"),
            Col("Gate Number", "string", "Departure gate"),
        };

        var carriers = new SemanticViewVertex
        {
            TableId = "carriers_key",
            Label = "carriers",
            Description = "An airline, such as Delta, United, or American.",
            Provenance = new Provenance { SourceSystem = "Databricks", SourceTable = "airline.ops.carriers" },
            Dimensions = new() { Dim("name", "string", synonyms: "airline name") },
            Measures = new() { Meas("carrier_count", "COUNT(code)", "Carriers") },
        };
        var carrierCols = new List<ColumnVertex> { Col("code", "string", "IATA carrier code", pk: true), Col("name", "string", "Carrier name") };

        var airports = new SemanticViewVertex
        {
            TableId = "airports_key",
            Label = "airports",
            Description = "An airport identified by an IATA code.",
            Provenance = new Provenance { SourceSystem = "Databricks", SourceTable = "airline.ops.airports" },
            Dimensions = new() { Dim("city", "string"), Dim("state", "string") },
        };
        var airportCols = new List<ColumnVertex> { Col("iata_code", "string", "IATA code", pk: true), Col("city", "string"), Col("state", "string"), Col("opened", "date") };

        return new OssieModelInput
        {
            Name = "Airline Operations 360",
            Description = "Flights, carriers and airports",
            ProductId = 295,
            Kit = "360",
            Tables = new()
            {
                new OssieTableInput { View = flights, Columns = flightCols, TableName = "flights" },
                new OssieTableInput { View = carriers, Columns = carrierCols, TableName = "carriers" },
                new OssieTableInput { View = airports, Columns = airportCols, TableName = "airports" },
            },
        };
    }

    private static OssieImportOptions Options() => new() { EngineForTableKey = _ => "Databricks" };

    // ------------------------------------------------------------------ export

    [Fact]
    public void Export_is_a_valid_Ossie_document()
    {
        var yaml = OssieMapper.ToYaml(Airline());

        var result = OssieValidator.Validate(yaml);

        result.Issues.Where(i => i.Severity == OssieIssue.Error).Should().BeEmpty(yaml);
        yaml.Should().StartWith("version: 0.3.0.dev0\nname: Airline Operations 360\n");
    }

    [Fact]
    public void Export_maps_tables_columns_measures_and_joins()
    {
        var doc = OssieMapper.ToOssie(Airline());

        doc.Datasets.Select(d => d.Name).Should().Equal("flights", "carriers", "airports");
        var flights = doc.Datasets[0];
        flights.Source.Should().Be("airline.ops.flights");
        flights.PrimaryKey.Should().Equal("flight_id");
        flights.AiContext!["instructions"]!.GetValue<string>().Should().Be("One row per scheduled flight leg");

        var date = flights.Fields!.Single(f => f.Name == "flight_date");
        date.Dimension!.IsTime.Should().BeTrue();
        date.DataType.Should().Be("Date");
        flights.Fields!.Single(f => f.Name == "Gate_Number").Expression.Sql.Should().Be("\"Gate Number\"");
        // a person-certified column description is the portable description
        flights.Fields!.Single(f => f.Name == "dep_delay").Description.Should().Be("Departure delay in minutes (negative = early)");

        var avg = flights.Metrics!.Single(m => m.Name == "avg_departure_delay");
        avg.Expression.Sql.Should().Be("AVG(dep_delay)");
        avg.Expression.Dialects.Should().BeNull();
        avg.DisplayName.Should().Be("Average departure delay");
        avg.AiContext!["synonyms"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Equal("avg delay", "mean departure delay");

        // engine-specific SQL is tagged with the connection's dialect instead of claiming to be portable
        var rate = flights.Metrics!.Single(m => m.Name == "cancellation_rate");
        rate.Expression.Sql.Should().BeNull();
        rate.Expression.Dialects!.Single().Dialect.Should().Be("DATABRICKS");
        flights.Fields!.Single(f => f.Name == "delay_bucket").Expression.Dialects!.Single().Dialect.Should().Be("DATABRICKS");

        // a measure named like a column is renamed (fields and metrics share one namespace)
        flights.Metrics!.Should().Contain(m => m.Name == "dep_delay_metric");

        var rels = doc.Relationships!;
        rels.Should().HaveCount(2);
        var toCarriers = rels.Single(r => r.To == "carriers");
        toCarriers.From.Should().Be("flights");
        toCarriers.FromColumns.Should().Equal("carrier_code");
        toCarriers.ToColumns.Should().Equal("code");
        toCarriers.Cardinality.Should().Be("ManyToOne");
        // written "airports.iata_code = flights.origin": sides are put the right way round
        var toAirports = rels.Single(r => r.To == "airports");
        toAirports.FromColumns.Should().Equal("origin");
        toAirports.ToColumns.Should().Equal("iata_code");

        var vp = flights.Extensions!.Single(e => e.VendorName == "VALUEPULSE").Data;
        vp["table_id"]!.GetValue<string>().Should().Be("flights_key");
        vp["dialect"]!.GetValue<string>().Should().Be("DATABRICKS");
        vp["unmapped_relationships"]!.AsArray().Should().HaveCount(1); // the aircraft join leaves the product
        doc.Extensions!.Single().Data["product_id"]!.GetValue<long>().Should().Be(295);
    }

    // ------------------------------------------------------------------ round trip

    [Fact]
    public void Round_trip_keeps_measures_dimensions_joins_and_keys()
    {
        var input = Airline();
        var yaml = OssieMapper.ToYaml(input);

        var imported = OssieMapper.FromYaml(yaml, Options());

        imported.Issues.Should().BeEmpty();
        imported.Datasets.Select(d => d.TableKey).Should().Equal("flights_key", "carriers_key", "airports_key");
        for (var i = 0; i < input.Tables.Count; i++)
        {
            var before = input.Tables[i].View;
            var after = imported.Datasets[i].View;
            after.Description.Should().Be(before.Description);
            after.RowGranularity.Should().Be(before.RowGranularity);
            after.Measures.Select(m => (m.Name, m.Expression, m.Label, m.Description, string.Join("|", m.Synonyms), m.DataType))
                .Should().Equal(before.Measures.Select(m => (m.Name, m.Expression, m.Label, m.Description, string.Join("|", m.Synonyms), m.DataType)));
            // dimensions come back in column order
            after.Dimensions.Select(d => (d.Name, d.Expression, d.IsTimeHierarchy, d.DataType, d.Label, d.DerivationType, string.Join("|", d.Synonyms)))
                .Should().BeEquivalentTo(before.Dimensions.Select(d => (d.Name, d.Expression, d.IsTimeHierarchy, d.DataType, d.Label, d.DerivationType, string.Join("|", d.Synonyms))));
            after.Relationships.Select(r => (r.Name, r.TargetTableId, r.JoinExpression, r.Confidence, r.Cardinality, r.OverlapScore, r.Description))
                .Should().BeEquivalentTo(before.Relationships.Select(r => (r.Name, r.TargetTableId, r.JoinExpression, r.Confidence, r.Cardinality, r.OverlapScore, r.Description)));
            after.UniqueKey.Should().Equal(before.UniqueKey);
        }
        imported.Datasets[0].View.Kpis.Single().Title.Should().Be("On-time performance");

        // and exporting what was imported gives the same document
        var again = OssieMapper.ToYaml(new OssieModelInput
        {
            Name = input.Name, Description = input.Description, ProductId = input.ProductId, Kit = input.Kit,
            Tables = imported.Datasets.Select((d, i) => new OssieTableInput { View = d.View, Columns = input.Tables[i].Columns, TableName = input.Tables[i].TableName }).ToList(),
        });
        again.Should().Be(yaml);
    }

    [Fact]
    public void Other_vendors_extensions_and_dialects_survive_a_round_trip()
    {
        const string yaml = """
            version: 0.3.0.dev0
            name: flights_from_dbt
            ai_context:
              instructions: Use for on-time performance questions
            datasets:
              - name: flights
                source: airline.ops.flights
                primary_key: [id]
                fields:
                  - name: id
                    expression:
                      sql: id
                  - name: dep_delay
                    expression:
                      sql: dep_delay
                    nonportable_extensions:
                      - vendor_name: DBT
                        data:
                          meta: {owner: ops}
                  - name: carrier
                    expression:
                      sql: carrier_code
                      nonportable_dialects:
                        - dialect: SNOWFLAKE
                          expression: carrier_code::VARCHAR
                metrics:
                  - name: avg_dep_delay
                    expression:
                      sql: AVG(dep_delay)
                    nonportable_extensions:
                      - vendor_name: THOUGHTSPOT
                        data:
                          format: "0.0"
                nonportable_extensions:
                  - vendor_name: DBT
                    data:
                      materialized: table
                      tags: [ops, "yes"]
                      ratio: 0.5
                      nothing: null
              - name: carriers
                source: airline.ops.carriers
                fields:
                  - name: code
                    expression:
                      sql: code
                metrics:
                  - name: carrier_count
                    expression:
                      sql: COUNT(code)
            relationships:
              - name: flights_to_carriers
                from: flights
                to: carriers
                from_columns: [carrier]
                to_columns: [code]
                nonportable_extensions:
                  - vendor_name: DBT
                    data: {test: relationships}
            metrics:
              - name: delay_per_carrier
                expression:
                  sql: AGG(flights.avg_dep_delay) / COUNT(DISTINCT carriers.code)
            nonportable_extensions:
              - vendor_name: SNOWFLAKE
                data:
                  warehouse: ANALYTICS_WH
            """;
        OssieValidator.Validate(yaml).Issues.Where(i => i.Severity == OssieIssue.Error).Should().BeEmpty();

        var keys = new Dictionary<string, string> { ["airline.ops.flights"] = "f", ["airline.ops.carriers"] = "c" };
        var imported = OssieMapper.FromYaml(yaml, new OssieImportOptions { ResolveTableKey = (_, source) => keys.GetValueOrDefault(source), EngineForTableKey = _ => "Databricks" });
        imported.Issues.Should().BeEmpty();
        var flights = imported.Datasets[0].View;
        flights.Measures.Should().Contain(m => m.Name == "delay_per_carrier" && m.Ossie!.Scope == "model");
        flights.Relationships.Single().JoinExpression.Should().Be("LEFT JOIN airline.ops.carriers ON airline.ops.flights.carrier_code = airline.ops.carriers.code");
        flights.UniqueKey.Should().Equal("id");

        var exported = OssieMapper.ToOssie(new OssieModelInput
        {
            Name = "flights_from_dbt",
            Tables = imported.Datasets.Select(d => new OssieTableInput { View = d.View, TableKey = d.TableKey, Source = d.Source }).ToList(),
        });
        var text = OssieYaml.ToYaml(exported);
        OssieValidator.Validate(text).Issues.Where(i => i.Severity == OssieIssue.Error).Should().BeEmpty(text);

        var ds = exported.Datasets[0];
        var dbt = ds.Extensions!.Single(e => e.VendorName == "DBT").Data;
        dbt["materialized"]!.GetValue<string>().Should().Be("table");
        dbt["tags"]!.AsArray()[1]!.GetValue<string>().Should().Be("yes"); // still a string, not a boolean
        dbt["ratio"]!.GetValue<double>().Should().Be(0.5);
        dbt.ContainsKey("nothing").Should().BeTrue();
        ds.Fields!.Single(f => f.Name == "dep_delay").Extensions!.Should().Contain(e => e.VendorName == "DBT");
        ds.Fields!.Single(f => f.Name == "carrier").Expression.Dialects!.Should().Contain(d => d.Dialect == "SNOWFLAKE" && d.Expression == "carrier_code::VARCHAR");
        ds.Metrics!.Single(m => m.Name == "avg_dep_delay").Extensions!.Should().Contain(e => e.VendorName == "THOUGHTSPOT");
        exported.Relationships!.Single().Extensions!.Should().Contain(e => e.VendorName == "DBT");
        exported.Metrics!.Single().Name.Should().Be("delay_per_carrier");
        exported.Extensions!.Should().Contain(e => e.VendorName == "SNOWFLAKE" && e.Data["warehouse"]!.GetValue<string>() == "ANALYTICS_WH");
        exported.AiContext!["instructions"]!.GetValue<string>().Should().Be("Use for on-time performance questions");
    }

    [Fact]
    public void Edits_made_in_yaml_reach_the_imported_semantics()
    {
        var yaml = OssieMapper.ToYaml(Airline())
            .Replace("sql: AVG(dep_delay)", "sql: AVG(arr_delay)")
            .Replace("to_columns: [iata_code]", "to_columns: [city]")
            .Replace("Average departure delay", "Average arrival delay");

        var flights = OssieMapper.FromYaml(yaml, Options()).Datasets[0].View;

        var m = flights.Measures.Single(x => x.Name == "avg_departure_delay");
        m.Expression.Should().Be("AVG(arr_delay)");
        m.Label.Should().Be("Average arrival delay");
        flights.Relationships.Single(r => r.TargetTableId == "Table/airports_key").JoinExpression
            .Should().Be("LEFT JOIN airline.ops.airports ON airline.ops.flights.origin = airline.ops.airports.city");
    }

    [Fact]
    public void Ambiguous_strings_are_quoted_so_they_stay_strings()
    {
        var input = Airline();
        input.Tables[1].View.Description = "yes";
        input.Tables[2].View.Description = "2024-01-01";

        var yaml = OssieMapper.ToYaml(input);
        var back = OssieMapper.FromYaml(yaml, Options());

        yaml.Should().Contain("description: \"yes\"").And.Contain("description: \"2024-01-01\"");
        back.Datasets[1].View.Description.Should().Be("yes");
        back.Datasets[2].View.Description.Should().Be("2024-01-01");
    }

    // ------------------------------------------------------------------ validator

    [Fact]
    public void Validator_reports_broken_references_with_paths()
    {
        var yaml = OssieMapper.ToYaml(Airline())
            .Replace("sql: AVG(dep_delay)", "sql: AVG(departure_delay)")
            .Replace("to_columns: [code]", "to_columns: [carrier_code]");

        var issues = OssieValidator.Validate(yaml).Issues;

        issues.Should().Contain(i => i.Severity == "error" && i.Path == "datasets[0].metrics[0].expression.sql" && i.Message.Contains("'departure_delay'"));
        issues.Should().Contain(i => i.Severity == "error" && i.Path.StartsWith("relationships[0].to_columns[0]") && i.Message.Contains("'carrier_code' isn't a field of dataset 'carriers'"));
    }

    [Fact]
    public void Validator_checks_model_metrics_keys_and_relationship_datasets()
    {
        const string yaml = """
            version: 0.3.0.dev0
            name: broken
            datasets:
              - name: flights
                source: airline.ops.flights
                primary_key: [id, ID]
                fields:
                  - name: id
                    expression: {sql: id}
                  - name: carrier_code
                    expression: {sql: carrier_code}
                metrics:
                  - name: carrier_code
                    expression: {sql: COUNT(id)}
                  - name: per_carrier
                    expression: {sql: COUNT(id) / COUNT(DISTINCT carriers.code)}
            relationships:
              - name: flights_to_carriers
                from: flights
                to: carriers
                from_columns: [carrier_code]
                to_columns: [code, name]
            metrics:
              - name: total
                expression: {sql: SUM(id)}
              - name: agg_wrong
                expression: {sql: AGG(flights.id)}
            """;

        var issues = OssieValidator.Validate(yaml).Issues;

        issues.Should().Contain(i => i.Path == "datasets[0].primary_key[1]" && i.Message.Contains("more than once"));
        issues.Should().Contain(i => i.Path == "datasets[0].metrics[0].name" && i.Message.Contains("same name as a field"));
        issues.Should().Contain(i => i.Path == "datasets[0].metrics[1].expression.sql" && i.Message.Contains("Move it to the model-level metrics"));
        issues.Should().Contain(i => i.Path == "relationships[0].to" && i.Message.Contains("unknown dataset 'carriers'"));
        issues.Should().Contain(i => i.Path == "relationships[0]" && i.Message.Contains("must pair up"));
        issues.Should().Contain(i => i.Path == "metrics[0].expression.sql" && i.Message.Contains("write dataset.field"));
        issues.Should().Contain(i => i.Path == "metrics[1].expression.sql" && i.Message.Contains("must name a metric"));
    }

    [Fact]
    public void Validator_applies_the_vendored_schema()
    {
        const string yaml = """
            version: 0.2.0.dev0
            name: old
            datasets:
              - name: flights
                fields:
                  - name: id
                    expression: {sql: id}
                    dimension: {is_time: "no"}
                custom_extensions: []
            """;

        var issues = OssieValidator.Validate(yaml).Issues;

        issues.Should().Contain(i => i.Path == "version" && i.Message.StartsWith("[Schema]"));
        issues.Should().Contain(i => i.Path == "datasets[0]" && i.Message.Contains("source"));
        issues.Should().Contain(i => i.Path == "datasets[0].fields[0].dimension.is_time");
        issues.Should().Contain(i => i.Message.Contains("custom_extensions") || i.Path.Contains("custom_extensions"));
    }

    [Fact]
    public void Validator_reports_yaml_syntax_errors_with_a_line()
    {
        var issues = OssieValidator.Validate("version: 0.3.0.dev0\nname: x\ndatasets:\n  - name: a\n   source: [unclosed\n").Issues;

        issues.Should().ContainSingle().Which.Message.Should().Contain("line");
    }

    [Fact]
    public void Validator_warns_about_columns_the_table_does_not_have()
    {
        var yaml = OssieMapper.ToYaml(Airline());
        var ctx = new OssieValidationContext();
        ctx.ColumnsBySource["airline.ops.carriers"] = new(StringComparer.OrdinalIgnoreCase) { "code" }; // "name" was dropped

        var issues = OssieValidator.Validate(yaml, ctx).Issues;

        issues.Should().Contain(i => i.Severity == "warning" && i.Message.Contains("'name', which isn't a column of airline.ops.carriers"));
        issues.Should().NotContain(i => i.Severity == "error");
    }

    // ------------------------------------------------------------------ dialects & types

    [Theory]
    [InlineData("Databricks", "DATABRICKS")]
    [InlineData("databricks", "DATABRICKS")]
    [InlineData("Spark", "DATABRICKS")]
    [InlineData("Snowflake", "SNOWFLAKE")]
    [InlineData("BigQuery", "BIGQUERY")]
    [InlineData("PostgreSQL", "POSTGRES")]
    [InlineData("postgres", "POSTGRES")]
    [InlineData("MySQL", "MYSQL")]
    [InlineData("SQL Server", "TSQL")]
    [InlineData("SQLServer", "TSQL")]
    [InlineData("Oracle", "ORACLE")]
    [InlineData("Redshift", "REDSHIFT")]
    [InlineData("Trino", "TRINO")]
    [InlineData("DuckDB", "DUCKDB")]
    [InlineData("Unknown", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Engine_maps_to_an_Ossie_dialect(string? engine, string? dialect) =>
        OssieMapper.DialectForEngine(engine).Should().Be(dialect);

    [Theory]
    [InlineData("bigint", "Integer")]
    [InlineData("NUMBER(38,0)", "Integer")]
    [InlineData("NUMBER(10,2)", "Decimal")]
    [InlineData("decimal(18,2)", "Decimal")]
    [InlineData("double", "Float")]
    [InlineData("varchar(20)", "String")]
    [InlineData("STRING", "String")]
    [InlineData("date", "Date")]
    [InlineData("timestamp", "DateTime")]
    [InlineData("TIMESTAMP_NTZ", "DateTime")]
    [InlineData("TIMESTAMP_TZ", "DateTimeTz")]
    [InlineData("timestamp with time zone", "DateTimeTz")]
    [InlineData("boolean", "Boolean")]
    [InlineData("ARRAY<STRING>", "Opaque")]
    public void Column_types_map_to_Ossie_datatypes(string raw, string expected) =>
        OssieMapper.MapDataType(raw).Should().Be(expected);

    [Fact]
    public void A_portable_aggregate_stays_in_sql_and_engine_sql_goes_to_the_dialect()
    {
        var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "dep_delay", "flight_id" };
        OssieMapper.IsPortableAggregate("AVG(dep_delay)", fields).Should().BeTrue();
        OssieMapper.IsPortableAggregate("COUNT(DISTINCT flight_id)", fields).Should().BeTrue();
        OssieMapper.IsPortableAggregate("COUNT(*)", fields).Should().BeTrue();
        OssieMapper.IsPortableAggregate("SUM(dep_delay) / COUNT(flight_id)", fields).Should().BeTrue();
        OssieMapper.IsPortableAggregate("AVG(`dep delay`)", fields).Should().BeFalse();
        OssieMapper.IsPortableAggregate("APPROX_COUNT_DISTINCT(flight_id)", fields).Should().BeFalse();
        OssieMapper.IsPortableAggregate("AVG(arr_delay)", fields).Should().BeFalse(); // not a declared field
    }
}
