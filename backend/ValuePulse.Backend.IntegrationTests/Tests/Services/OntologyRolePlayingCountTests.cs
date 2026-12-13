using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// "How many superheroes have blue eyes?" counted from the join condition in the compiled SQL. The rows are synthetic (not
/// the warehouse data), shaped like the reported bug: 234 heroes with blue eyes, plus 5 whose hair or skin is blue but
/// whose eyes are not. Eye colour only gives 234; ORing all three colour columns gives 239. No SQL engine runs here: the
/// test accepts only the one clause shape the compiler emits for this join and applies it to the rows.
/// </summary>
public class OntologyRolePlayingCountTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public;
    private static readonly Type Svc = typeof(OntologyGraphExplorerService);
    private const int Blue = 1, Brown = 2;

    private static object New(string nested, params (string Prop, object Value)[] props)
    {
        var o = Activator.CreateInstance(Svc.GetNestedType(nested, Any)!, nonPublic: true)!;
        foreach (var (p, v) in props) o.GetType().GetProperty(p, Any)!.SetValue(o, v);
        return o;
    }

    private static ColumnVertex Col(string name, string type, string? refTable = null) => new()
    {
        Name = name, DataType = type, IsForeignKey = refTable != null, ReferencedTable = refTable,
        ReferencedColumn = refTable != null ? "id" : null, SemanticProfile = new SemanticProfile { DisplayName = name },
    };

    private static object Entity(string table, params ColumnVertex[] cols) => New("CatalogEntity",
        ("Entity", new BusinessEntity { Id = table, ShortId = table, Name = table }),
        ("TableId", "Table/" + table), ("TableName", table), ("Columns", cols.ToList()), ("Pk", "id"));

    private static object SuperheroCatalog()
    {
        var colour = Entity("colour", Col("id", "INT"), Col("colour", "STRING"));
        var hero = Entity("superhero", Col("id", "INT"),
            Col("skin_colour_id", "INT", "colour"), Col("hair_colour_id", "INT", "colour"), Col("eye_colour_id", "INT", "colour"));
        var catalog = New("Catalog");
        var entities = (System.Collections.IList)catalog.GetType().GetProperty("Entities", Any)!.GetValue(catalog)!;
        var links = (System.Collections.IList)catalog.GetType().GetProperty("Links", Any)!.GetValue(catalog)!;
        entities.Add(colour);
        entities.Add(hero);
        links.Add(New("CatalogLink", ("From", hero), ("To", colour), ("Verb", "HAS_EYE_COLOUR"),
            ("Rel", new SemanticEdge { SourceEntityId = "superhero", TargetEntityId = "colour", RelationshipVerb = "HAS_EYE_COLOUR" })));
        return catalog;
    }

    private static string CompileBlueEyes()
    {
        var plan = JsonSerializer.Deserialize("""
            {"steps":[
              {"entity":"colour","purpose":"blue","filters":[{"column":"colour","op":"=","value":"Blue"}]},
              {"entity":"superhero","via":"HAS_EYE_COLOUR","purpose":"eyes"}]}
            """, Svc.GetNestedType("InvestigationPlan", Any)!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var errors = new List<string>();
        var compiled = Svc.GetMethod("Compile", Any)!.Invoke(RuntimeHelpers.GetUninitializedObject(Svc),
            new[] { plan, SuperheroCatalog(), "postgres", errors });
        errors.Should().BeEmpty();
        var steps = (System.Collections.IList)compiled!.GetType().GetProperty("Steps", Any)!.GetValue(compiled)!;
        var last = steps[^1]!;
        return (string)last.GetType().GetProperty("With", Any)!.GetValue(last)!;
    }

    [Fact]
    public void Blue_eyes_counts_234_on_eye_colour_only()
    {
        var sql = CompileBlueEyes();

        const string term = """
            "(\w+)" IN \(SELECT "id" FROM s0 WHERE "id" IS NOT NULL\)
            """;
        var clause = Regex.Match(sql, $"""s1 AS \(SELECT \* FROM "superhero" WHERE \({term.Trim()}(?: OR {term.Trim()})*\)\)$""");
        clause.Success.Should().BeTrue("the superhero step should be a join on colour columns only, but was: {0}", sql);
        var joined = clause.Groups[1].Captures.Concat(clause.Groups[2].Captures).Select(c => c.Value).ToList();

        static Dictionary<string, int> Hero(int skin, int hair, int eye) => new()
            { ["skin_colour_id"] = skin, ["hair_colour_id"] = hair, ["eye_colour_id"] = eye };
        var heroes = Enumerable.Repeat(Hero(Brown, Brown, Blue), 234)
            .Concat(Enumerable.Repeat(Hero(Blue, Brown, Brown), 2))
            .Concat(Enumerable.Repeat(Hero(Brown, Blue, Brown), 3))
            .Append(Hero(Brown, Brown, Brown));

        heroes.Count(h => joined.Any(column => h[column] == Blue)).Should().Be(234);
        joined.Should().Equal("eye_colour_id");
    }
}
