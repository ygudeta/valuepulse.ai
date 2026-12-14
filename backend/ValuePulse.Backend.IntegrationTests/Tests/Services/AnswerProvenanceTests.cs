using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.API.Hubs.Mapper;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The number popover's data: built from the answer's own SQL, assets, definitions and access, with no model call.</summary>
public class AnswerProvenanceTests
{
    private const string Sql = "SELECT COUNT(*) AS n FROM flights f WHERE f.year = 2025 AND f.cancelled = 1";

    private static (AnswerContext Answer, OrchestrationContext Context, HashSet<string> Used) Setup(params ColumnVertex[] columns)
    {
        var answer = new AnswerContext
        {
            ProductName = "US Airline Operations 360",
            Assets = new List<AnswerAsset>
            {
                new() { Id = 1, Name = "Flights", TableKey = "t1", Table = "flights", Used = true },
                new() { Id = 2, Name = "Crew", TableKey = "t2", Table = "crew", Used = false },
            },
        };
        var context = new OrchestrationContext
        {
            ScopedMetadata = new List<TableEmbeddingDto>
            {
                new() { TableVertex = new TableVertex { Key = "t1", Name = "flights" }, ColumnVertices = columns.ToList() },
            },
            AnswerBasis = new AnswerBasis { Shown = 1, Figures = new AnswerFigures { Rows = 1, Total = 4821 } },
        };
        return (answer, context, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "t1" });
    }

    [Fact]
    public void Names_only_the_tables_the_sql_read_with_filters_and_row_count()
    {
        var (answer, context, used) = Setup();
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Equal(new[] { "flights" }, p.Tables);
        Assert.Equal(new[] { "year = 2025", "cancelled = 1" }, p.Filters);
        Assert.Equal(4821, p.RowCount);
    }

    [Fact]
    public void A_count_star_kpi_has_its_row_count_from_the_one_row_result_when_no_figures_exist()
    {
        // the real pipeline: a one-row KPI answer has no Figures; the number comes from the result (AnswerBasis.SingleValue)
        var (answer, context, used) = Setup();
        context.AnswerBasis = new AnswerBasis { Shown = 1, SingleValue = 3066 };
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Equal(3066, p.RowCount);
        Assert.Equal("rows aggregated", p.RowCountLabel);
    }

    [Fact]
    public void A_count_star_kpi_has_its_row_count_even_when_the_sql_step_gave_no_basis()
    {
        var (answer, context, used) = Setup();
        context.AnswerBasis = null;
        context.ResultSingleValue = 3066;
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Equal(3066, p.RowCount);
    }

    [Fact]
    public void A_one_row_kpi_result_gives_the_row_count_even_when_other_figures_are_on_the_basis()
    {
        // the result itself (one row, one number) wins over key figures that describe something else
        var (answer, context, used) = Setup();
        context.AnswerBasis = new AnswerBasis { Shown = 25, Figures = new AnswerFigures { Rows = 25, Total = 99 } };
        context.ResultRows = 1;
        context.ResultSingleValue = 3066;
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Equal(3066, p.RowCount);
        Assert.Equal("rows aggregated", p.RowCountLabel);
    }

    [Fact]
    public void A_distinct_count_of_the_tables_id_gives_the_row_count_but_another_column_does_not()
    {
        var (answer, context, used) = Setup(new ColumnVertex { Name = "id" }, new ColumnVertex { Name = "tail_number" });
        context.AnswerBasis = null;
        context.ResultRows = 1;
        context.ResultSingleValue = 3066;
        var byId = ChatAnswerContextService.BuildProvenance(answer, "SELECT COUNT(DISTINCT f.id) FROM flights f WHERE f.cancelled = 1", null, context, used, null);
        Assert.Equal(3066, byId.RowCount);
        var byOther = ChatAnswerContextService.BuildProvenance(answer, "SELECT COUNT(DISTINCT f.tail_number) FROM flights f WHERE f.cancelled = 1", null, context, used, null);
        Assert.Null(byOther.RowCount);
    }

    [Fact]
    public void An_owner_only_key_attribute_is_hidden_from_filters_and_sql()
    {
        var (answer, context, used) = Setup(new ColumnVertex { Name = "cancelled" });
        var k = new DashboardBusinessKnowledge();
        k.Ontology = new BusinessOntology
        {
            Entities = new List<BusinessEntity>
            {
                new()
                {
                    Name = "Flight", MappedTableIds = new List<string> { "t1" },
                    KeyAttributes = new List<EntityAttribute> { new() { Name = "Cancelled", Column = "cancelled", Access = "owners" } },
                },
            },
        };
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, k, context, used, null);
        Assert.DoesNotContain(p.Filters, f => f.Contains("cancelled"));
        Assert.False(p.FiltersKnown);
        Assert.Null(p.Sql);
    }

    [Fact]
    public void Certified_state_comes_from_the_saved_kpi_and_is_absent_without_one()
    {
        var (answer, context, used) = Setup();
        var k = new DashboardBusinessKnowledge();
        k.SavedKpis.Add(new KPIVertex { Title = "Cancelled flights", Certified = true });
        var defs = new TraceDefinitions
        {
            Metrics = new List<TraceMetric>
            {
                new() { Name = "Cancelled flights", Kind = "business", Formula = "COUNT(*)" },
                new() { Name = "Other", Kind = "composed", Formula = "COUNT(*)" },
            },
        };
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, k, context, used, defs);
        Assert.Equal("Certified", p.Metrics[0].Certification);
        Assert.Null(p.Metrics[1].Certification);
    }

    [Fact]
    public void A_restricted_column_is_not_named_in_filters_or_sql()
    {
        var (answer, context, used) = Setup(new ColumnVertex { Name = "cancelled", Classification = new DataClassification { Sensitivity = "restricted" } });
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Empty(p.Filters);
        Assert.False(p.FiltersKnown);
        Assert.Null(p.Sql);
        Assert.DoesNotContain("cancelled", string.Join(" ", p.Tables.Concat(p.Filters)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_table_without_column_metadata_withholds_the_query(int columnCount)
    {
        var (answer, context, used) = Setup();
        var columns = columnCount < 0
            ? Array.Empty<ChatAnswerContextService.TableColumns>()
            : new[] { new ChatAnswerContextService.TableColumns("t1", "flights", columnCount, new()) };
        var p = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null, columns);
        Assert.Null(p.Sql);
        Assert.Empty(p.Filters);
        Assert.False(p.FiltersKnown);
    }

    [Fact]
    public void A_protected_column_missing_from_the_session_metadata_still_withholds_the_query()
    {
        var (answer, context, used) = Setup();
        var safe = new[] { new ChatAnswerContextService.TableColumns("t1", "flights", 3, new()) };
        Assert.Equal(Sql, ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null, safe).Sql);
        var secret = new[] { new ChatAnswerContextService.TableColumns("t1", "flights", 3, new() { "cancelled" }) };
        Assert.Null(ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null, secret).Sql);
    }

    [Fact]
    public void A_table_the_sql_read_outside_the_products_assets_is_named_too()
    {
        // an answer over two sources: "airports" is in the session's metadata but is not one of this product's assets
        var (answer, context, used) = Setup();
        context.ScopedMetadata!.Add(new() { TableVertex = new TableVertex { Key = "t9", Name = "airports" } });
        used.Add("t9");
        var p = ChatAnswerContextService.BuildProvenance(answer, "SELECT COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin", null, context, used, null);
        Assert.Equal(new[] { "flights", "airports" }, p.Tables);
    }

    [Fact]
    public void An_answer_that_read_an_owner_only_table_outside_the_products_assets_has_no_popover()
    {
        var (answer, context, used) = Setup();
        context.ScopedMetadata!.Add(new() { TableVertex = new TableVertex { Key = "t9", Name = "salaries" } });
        used.Add("t9");
        var k = new DashboardBusinessKnowledge
        {
            Ontology = new BusinessOntology { Entities = new List<BusinessEntity> { new() { Name = "Pay", Access = "owners", MappedTableIds = new List<string> { "t9" } } } },
        };
        Assert.Null(ChatAnswerContextService.BuildProvenance(answer, "SELECT COUNT(*) FROM flights f JOIN salaries s ON s.id = f.id", k, context, used, null));
    }

    [Fact]
    public void An_answer_that_read_an_owner_only_product_table_has_no_popover_and_others_keep_theirs()
    {
        var (answer, context, used) = Setup();
        DashboardBusinessKnowledge Owned(string table) => new()
        {
            Ontology = new BusinessOntology { Entities = new List<BusinessEntity> { new() { Name = "Pay", Access = "owners", MappedTableIds = new List<string> { table } } } },
        };
        Assert.Null(ChatAnswerContextService.BuildProvenance(answer, Sql, Owned("t1"), context, used, null));
        // an owner-only table this answer did not read changes nothing
        Assert.NotNull(ChatAnswerContextService.BuildProvenance(answer, Sql, Owned("t9"), context, used, null));
    }

    [Fact]
    public void Building_it_needs_no_model_call()
    {
        // BuildProvenance is a static function of the answer already in hand: it takes no model client or service,
        // so the answer's model call count cannot change (the signature is the guarantee).
        var m = typeof(ChatAnswerContextService).GetMethod(nameof(ChatAnswerContextService.BuildProvenance))!;
        Assert.True(m.IsStatic);
        Assert.All(m.GetParameters(), p => Assert.DoesNotContain("Model", p.ParameterType.Name));
        // only plain data goes in: no service or client interface (which could reach a model) is a parameter
        Assert.All(m.GetParameters(), p => Assert.False(p.ParameterType.IsInterface && !p.ParameterType.Name.StartsWith("IEnumerable") && !p.ParameterType.Name.StartsWith("IReadOnly") && !p.ParameterType.Name.StartsWith("ICollection") && !p.ParameterType.Name.StartsWith("IList") && !p.ParameterType.Name.StartsWith("ISet") && !p.ParameterType.Name.StartsWith("IDictionary"), p.ParameterType.Name));
    }

    [Fact]
    public void The_services_that_build_it_hold_no_model_client()
    {
        // A15: provenance adds no model call. None of the types that build it (the answer-context service and the business
        // context it reads) has a model or LLM client among its dependencies, so no call can be made from here.
        static IEnumerable<Type> Deps(Type t) => t.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType)
            .Concat(t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).Select(f => f.FieldType));
        var types = Deps(typeof(ChatAnswerContextService)).Concat(Deps(typeof(DashboardBusinessContextService))).Concat(Deps(typeof(AnswerProvenanceBuilder))).Distinct().ToList();
        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.DoesNotMatch(@"(?i)(llm|chatclient|completion|anthropic|openai|kernel|modelclient|generat(e|ion)service|agent)", t.Name));
    }

    [Fact]
    public void Building_it_twice_gives_the_same_answer_without_any_outside_call()
    {
        // pure function of its inputs: the same data in gives the same provenance out, so nothing outside (a model) is consulted
        var (answer, context, used) = Setup();
        var a = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        var b = ChatAnswerContextService.BuildProvenance(answer, Sql, null, context, used, null);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(a), System.Text.Json.JsonSerializer.Serialize(b));
    }
}
