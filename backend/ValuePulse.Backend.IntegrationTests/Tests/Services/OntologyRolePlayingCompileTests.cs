using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentAssertions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The compile path of the investigation (link choice, role-playing narrowing, matched-on text), on the superhero shape:
/// superhero.skin_colour_id / hair_colour_id / eye_colour_id all reference colour.id. "How many superheroes have blue eyes?"
/// answered 239 (skin OR hair OR eye) where PulseIQ answers 234 (eye only). The count itself needs the live data; here the
/// SQL that would run is checked: it must filter on eye_colour_id only.
/// </summary>
public class OntologyRolePlayingCompileTests
{
    private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public;
    private static readonly Type Svc = typeof(OntologyGraphExplorerService);

    private static Type Nested(string name) => Svc.GetNestedType(name, NonPublic)!;

    private static object New(string nested, params (string Prop, object? Value)[] props)
    {
        var o = Activator.CreateInstance(Nested(nested), nonPublic: true)!;
        foreach (var (p, v) in props) o.GetType().GetProperty(p, NonPublic)!.SetValue(o, v);
        return o;
    }

    private static ColumnVertex Col(string name, string type = "STRING", string? refTable = null, string? refCol = null) => new()
    {
        Name = name, DataType = type, IsForeignKey = refTable != null, ReferencedTable = refTable, ReferencedColumn = refCol,
        SemanticProfile = new SemanticProfile { DisplayName = name },
    };

    private static object Entity(string id, string table, List<ColumnVertex> cols) => New("CatalogEntity",
        ("Entity", new BusinessEntity { Id = id, ShortId = id, Name = id }),
        ("TableId", "Table/" + table), ("TableName", table), ("Columns", cols), ("Pk", "id"));

    /// <summary>Catalog with colour, superhero (three colour FKs and a publisher FK) and publisher, linked by the given edges.</summary>
    private static object BuildCatalog(params (string From, string To, string Verb)[] edges)
    {
        var colour = Entity("colour", "colour", new() { Col("id", "INT"), Col("colour", "STRING") });
        var publisher = Entity("publisher", "publisher", new() { Col("id", "INT"), Col("publisher_name") });
        var hero = Entity("superhero", "superhero", new()
        {
            Col("id", "INT"), Col("superhero_name"),
            Col("skin_colour_id", "INT", "colour", "id"), Col("hair_colour_id", "INT", "colour", "id"),
            Col("eye_colour_id", "INT", "colour", "id"), Col("publisher_id", "INT", "publisher", "id"),
        });
        var catalog = New("Catalog");
        var entities = (System.Collections.IList)catalog.GetType().GetProperty("Entities", NonPublic)!.GetValue(catalog)!;
        var links = (System.Collections.IList)catalog.GetType().GetProperty("Links", NonPublic)!.GetValue(catalog)!;
        foreach (var e in new[] { colour, publisher, hero }) entities.Add(e);
        object ById(string id) => entities.Cast<object>().First(e =>
            ((BusinessEntity)e.GetType().GetProperty("Entity", NonPublic)!.GetValue(e)!).Id == id);
        foreach (var (from, to, verb) in edges)
            links.Add(New("CatalogLink", ("From", ById(from)), ("To", ById(to)), ("Verb", verb),
                ("Rel", new SemanticEdge { SourceEntityId = from, TargetEntityId = to, RelationshipVerb = verb })));
        return catalog;
    }

    private static (string? Sql, string? MatchedOn, List<string> Errors) Compile(object catalog, string planJson)
    {
        var plan = JsonSerializer.Deserialize(planJson, Nested("InvestigationPlan"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var service = RuntimeHelpers.GetUninitializedObject(Svc);
        var errors = new List<string>();
        var compiled = Svc.GetMethod("Compile", NonPublic)!.Invoke(service, new[] { plan, catalog, "postgres", errors });
        if (compiled == null) return (null, null, errors);
        var steps = (System.Collections.IList)compiled.GetType().GetProperty("Steps", NonPublic)!.GetValue(compiled)!;
        var last = steps[^1]!;
        return ((string?)last.GetType().GetProperty("With", NonPublic)!.GetValue(last),
                (string?)last.GetType().GetProperty("MatchedOn", NonPublic)!.GetValue(last), errors);
    }

    private static string BluePlan(string heroStep) => """
        {"steps":[
          {"entity":"colour","purpose":"blue","filters":[{"column":"colour","op":"=","value":"Blue"}]},
        """ + heroStep + "]}";

    [Theory]
    [InlineData("""{"entity":"superhero","via":"HAS_EYE_COLOUR","purpose":"eyes"}""")]
    [InlineData("""{"entity":"superhero","via":"eye_colour_id","purpose":"eyes"}""")]
    public void Blue_eyes_filters_on_eye_colour_only(string heroStep)
    {
        var (sql, matchedOn, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_EYE_COLOUR")), BluePlan(heroStep));
        errors.Should().BeEmpty();
        sql.Should().Contain("eye_colour_id").And.NotContain("skin_colour_id").And.NotContain("hair_colour_id").And.NotContain(" OR ");
        matchedOn.Should().Contain("eye_colour_id").And.NotContain("skin_colour_id").And.NotContain("hair_colour_id");
    }

    [Fact]
    public void A_generic_edge_with_a_column_via_still_resolves_the_column()
    {
        // the catalog edge is HAS_COLOUR: only the plan's column name says which role is meant
        var (sql, _, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_COLOUR")),
            BluePlan("""{"entity":"superhero","via":"hair_colour_id","purpose":"hair"}"""));
        errors.Should().BeEmpty();
        sql.Should().Contain("hair_colour_id").And.NotContain("eye_colour_id").And.NotContain("skin_colour_id");
    }

    [Fact]
    public void Column_via_picks_the_link_when_several_edges_join_the_same_tables()
    {
        var (sql, _, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_COLOUR"), ("superhero", "colour", "IS_DRAWN_IN")),
            BluePlan("""{"entity":"superhero","via":"eye_colour_id","purpose":"eyes"}"""));
        errors.Should().BeEmpty();
        sql.Should().Contain("eye_colour_id").And.NotContain("skin_colour_id").And.NotContain("hair_colour_id");
    }

    [Fact]
    public void No_via_on_a_generic_edge_is_a_plan_error_naming_the_columns_not_an_or()
    {
        var (sql, _, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_COLOUR")),
            BluePlan("""{"entity":"superhero","purpose":"eyes"}"""));
        sql.Should().BeNull();
        errors.Should().ContainSingle().Which.Should()
            .Contain("skin_colour_id").And.Contain("hair_colour_id").And.Contain("eye_colour_id").And.Contain("via");
    }

    [Fact]
    public void Several_edges_with_different_verbs_and_no_via_is_a_plan_error()
    {
        var (sql, _, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_COLOUR"), ("superhero", "colour", "IS_DRAWN_IN")),
            BluePlan("""{"entity":"superhero","purpose":"eyes"}"""));
        sql.Should().BeNull();
        errors.Should().ContainSingle().Which.Should().Contain("HAS_COLOUR").And.Contain("IS_DRAWN_IN");
    }

    [Fact]
    public void The_explicit_any_flag_keeps_the_or_and_the_text_names_every_column()
    {
        var (sql, matchedOn, errors) = Compile(BuildCatalog(("superhero", "colour", "HAS_COLOUR")),
            BluePlan("""{"entity":"superhero","any":true,"purpose":"any colour"}"""));
        errors.Should().BeEmpty();
        sql.Should().Contain("skin_colour_id").And.Contain("hair_colour_id").And.Contain("eye_colour_id").And.Contain(" OR ");
        matchedOn.Should().Contain("skin_colour_id").And.Contain("hair_colour_id").And.Contain("eye_colour_id");
    }

    [Fact]
    public void A_single_foreign_key_join_is_unchanged()
    {
        var (sql, matchedOn, errors) = Compile(BuildCatalog(("superhero", "publisher", "PUBLISHED_BY")), """
            {"steps":[{"entity":"publisher","purpose":"p","filters":[{"column":"publisher_name","op":"=","value":"Marvel Comics"}]},
                      {"entity":"superhero","purpose":"heroes"}]}
            """);
        errors.Should().BeEmpty();
        sql.Should().Contain("publisher_id").And.NotContain(" OR ");
        matchedOn.Should().Contain("publisher_id");
    }
}
