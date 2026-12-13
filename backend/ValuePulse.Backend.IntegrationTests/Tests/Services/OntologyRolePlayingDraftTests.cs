using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentAssertions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A draft ontology: one generic HAS_COLOUR edge with no declared join columns, over three colour foreign keys. A plan
/// that doesn't name the column must still count on the one the question names, not stop or OR them.
/// </summary>
public class OntologyRolePlayingDraftTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public;
    private static readonly Type Svc = typeof(OntologyGraphExplorerService);

    private static object New(string nested, params (string Prop, object Value)[] props)
    {
        var o = Activator.CreateInstance(Svc.GetNestedType(nested, Any)!, nonPublic: true)!;
        foreach (var (p, v) in props) o.GetType().GetProperty(p, Any)!.SetValue(o, v);
        return o;
    }

    private static object Get(object o, string prop) => o.GetType().GetProperty(prop, Any)!.GetValue(o)!;

    private static ColumnVertex Col(string name, string type, string? refTable = null) => new()
    {
        Name = name, DataType = type, IsForeignKey = refTable != null, ReferencedTable = refTable,
        ReferencedColumn = refTable != null ? "id" : null, SemanticProfile = new SemanticProfile { DisplayName = name },
    };

    private static object Entity(string table, params ColumnVertex[] cols) => New("CatalogEntity",
        ("Entity", new BusinessEntity { Id = table, ShortId = table, Name = table }),
        ("TableId", "Table/" + table), ("TableName", table), ("Columns", cols.ToList()), ("Pk", "id"));

    private static object DraftCatalog()
    {
        var colour = Entity("colour", Col("id", "INT"), Col("colour", "STRING"));
        var hero = Entity("superhero", Col("id", "INT"),
            Col("skin_colour_id", "INT", "colour"), Col("hair_colour_id", "INT", "colour"), Col("eye_colour_id", "INT", "colour"));
        var catalog = New("Catalog");
        var entities = (System.Collections.IList)Get(catalog, "Entities");
        entities.Add(colour);
        entities.Add(hero);
        ((System.Collections.IList)Get(catalog, "Links")).Add(New("CatalogLink", ("From", hero), ("To", colour), ("Verb", "HAS_COLOUR"),
            ("Rel", new SemanticEdge { SourceEntityId = "superhero", TargetEntityId = "colour", RelationshipVerb = "HAS_COLOUR" })));
        return catalog;
    }

    /// <summary>The superhero step's SQL (null when the plan was rejected) and the errors.</summary>
    private static (string? Sql, object Plan, List<string> Errors) Compile(string question, string? via)
    {
        var json = JsonSerializer.Serialize(new
        {
            steps = new object[]
            {
                new { entity = "colour", filters = new[] { new { column = "colour", op = "=", value = "Blue" } } },
                new { entity = "superhero", via },
            },
        });
        var plan = JsonSerializer.Deserialize(json, Svc.GetNestedType("InvestigationPlan", Any)!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        plan.GetType().GetProperty("Question", Any)!.SetValue(plan, question);
        var errors = new List<string>();
        var compiled = Svc.GetMethod("Compile", Any)!.Invoke(RuntimeHelpers.GetUninitializedObject(Svc),
            new[] { plan, DraftCatalog(), "postgres", errors });
        if (compiled == null) return (null, plan, errors);
        var last = ((System.Collections.IList)Get(compiled, "Steps"))[1]!;
        var with = (string)Get(last, "With");
        return (with[with.IndexOf("s1 AS", StringComparison.Ordinal)..], plan, errors);
    }

    [Theory]
    [InlineData("How many superheroes have blue eyes?", null, "eye_colour_id")]
    [InlineData("How many superheroes have blue eyes?", "HAS_COLOUR", "eye_colour_id")]
    [InlineData("How many blue-eyed superheroes are there?", "", "eye_colour_id")]
    [InlineData("How many superheroes have blue hair?", "HAS_COLOUR", "hair_colour_id")]
    [InlineData("How many superheroes have green skin?", null, "skin_colour_id")]
    public void The_question_names_the_column_on_a_generic_edge(string question, string? via, string column)
    {
        var (sql, plan, errors) = Compile(question, via);

        errors.Should().BeEmpty();
        sql.Should().Contain($"\"{column}\" IN (SELECT");
        foreach (var other in new[] { "eye_colour_id", "hair_colour_id", "skin_colour_id" }.Where(c => c != column))
            sql.Should().NotContain(other);
        // kept in the plan, so a saved answer compiles the same way without the question
        var step = ((System.Collections.IList)Get(plan, "Steps"))[1]!;
        Get(step, "Via").Should().Be(column);
    }

    [Theory]
    [InlineData("How many superheroes are blue?")]
    [InlineData("How many superheroes have blue eyes or blue hair?")]
    public void A_question_naming_no_single_column_is_still_an_error(string question)
    {
        var (sql, _, errors) = Compile(question, null);

        sql.Should().BeNull();
        errors.Should().ContainSingle().Which.Should().Contain("skin_colour_id, hair_colour_id, eye_colour_id");
    }

    [Fact]
    public void A_word_used_by_another_column_names_nothing() =>
        OntologyGraphExplorerService.RoleColumnFromText(
            new[] { "departure_airport", "arrival_airport" }, new[] { "departure_delay" },
            "departure delay of flights arriving at DEN").Should().BeNull();
}
