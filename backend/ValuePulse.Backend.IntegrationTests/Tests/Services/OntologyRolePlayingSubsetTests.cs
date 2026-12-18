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
/// Saved view joins written with table aliases can't be oriented, so they arrive beside the declared keys with their
/// columns swapped (colour.eye_colour_id = superhero.id). And "any" must OR only the columns asked for.
/// </summary>
public class OntologyRolePlayingSubsetTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public;
    private static readonly Type Svc = typeof(OntologyGraphExplorerService);
    private static readonly string[] Roles = { "eye_colour_id", "hair_colour_id", "skin_colour_id" };

    private static object New(string nested, params (string Prop, object? Value)[] props)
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

    private static object Entity(string table, SemanticViewVertex? view, params ColumnVertex[] cols) => New("CatalogEntity",
        ("Entity", new BusinessEntity { Id = table, ShortId = table, Name = table }),
        ("TableId", "Table/" + table), ("TableName", table), ("View", view), ("Columns", cols.ToList()), ("Pk", "id"));

    /// <param name="declaredKeys">false: the tables declare no foreign keys, only the (swapped) view joins say how they link.</param>
    private static object Catalog(bool declaredKeys)
    {
        var view = new SemanticViewVertex
        {
            Relationships = Roles.SelectMany(r => new[]
            {
                new Relationship { TargetTableId = "Table/colour", JoinExpression = $"c.id = s.{r}" },
                new Relationship { TargetTableId = "Table/colour", JoinExpression = $"s.{r} = c.id" },
            }).ToList(),
        };
        var colour = Entity("colour", null, Col("id", "INT"), Col("colour", "STRING"));
        var hero = Entity("superhero", view, new[] { Col("id", "INT"), Col("superhero_name", "STRING") }
            .Concat(Roles.Reverse().Select(r => Col(r, "INT", declaredKeys ? "colour" : null))).ToArray());
        var catalog = New("Catalog");
        var entities = (System.Collections.IList)Get(catalog, "Entities");
        entities.Add(colour);
        entities.Add(hero);
        ((System.Collections.IList)Get(catalog, "Links")).Add(New("CatalogLink", ("From", hero), ("To", colour), ("Verb", "HAS_COLOUR"),
            ("Rel", new SemanticEdge { SourceEntityId = "superhero", TargetEntityId = "colour", RelationshipVerb = "HAS_COLOUR" })));
        return catalog;
    }

    /// <summary>The second step's WHERE clause (null when the plan was rejected) and the errors.</summary>
    private static (string? Where, List<string> Errors) Compile(bool fromColour, string question, object? via = null, bool any = false, bool declaredKeys = true)
    {
        var first = fromColour
            ? new { entity = "colour", filters = new[] { new { column = "colour", op = "=", value = "Blue" } } }
            : new { entity = "superhero", filters = new[] { new { column = "superhero_name", op = "=", value = "Abe Sapien" } } };
        var json = JsonSerializer.Serialize(new { steps = new object[] { first, new { entity = fromColour ? "superhero" : "colour", via, any } } });
        var plan = JsonSerializer.Deserialize(json, Svc.GetNestedType("InvestigationPlan", Any)!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        plan.GetType().GetProperty("Question", Any)!.SetValue(plan, question);
        var errors = new List<string>();
        var compiled = Svc.GetMethod("Compile", Any)!.Invoke(RuntimeHelpers.GetUninitializedObject(Svc),
            new[] { plan, Catalog(declaredKeys), "postgres", errors });
        if (compiled == null) return (null, errors);
        var with = (string)Get(((System.Collections.IList)Get(compiled, "Steps"))[1]!, "With");
        var second = with[with.IndexOf("s1 AS", StringComparison.Ordinal)..];
        return (second[second.IndexOf(" WHERE ", StringComparison.Ordinal)..], errors);
    }

    private static string[] Joins(string where) =>
        Regex.Matches(where, "\"(\\w+)\" IN \\(SELECT \"(\\w+)\"").Select(m => $"{m.Groups[1].Value}={m.Groups[2].Value}").OrderBy(x => x).ToArray();

    [Theory]
    [InlineData("What colour are Abe Sapien's eyes?", null, "eye_colour_id")]
    [InlineData("What is the hair colour of the superhero Abe Sapien?", "HAS_COLOUR", "hair_colour_id")]
    [InlineData("Which colour?", "skin_colour_id", "skin_colour_id")]
    public void Superhero_to_colour_joins_one_real_column(string question, string? via, string column)
    {
        var (where, errors) = Compile(fromColour: false, question, via);

        errors.Should().BeEmpty();
        Joins(where!).Should().Equal($"id={column}");
    }

    [Fact]
    public void Superhero_to_colour_naming_nothing_lists_only_the_real_columns()
    {
        var (where, errors) = Compile(fromColour: false, "What colour is Abe Sapien?");

        where.Should().BeNull();
        errors.Should().ContainSingle().Which.Should().Contain("(skin_colour_id, hair_colour_id, eye_colour_id)");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Swapped_view_joins_are_turned_the_right_way_round(bool fromColour, bool declaredKeys)
    {
        var (where, errors) = Compile(fromColour, "How many have blue eyes?", declaredKeys: declaredKeys);

        errors.Should().BeEmpty();
        Joins(where!).Should().Equal(fromColour ? "eye_colour_id=id" : "id=eye_colour_id");
    }

    [Theory]
    [InlineData("How many superheroes have blue eyes or blue hair?", null)]
    [InlineData("How many superheroes have blue eyes or blue hair?", "HAS_COLOUR")]
    [InlineData("", "eye_colour_id, hair_colour_id")]
    [InlineData("", "eye_colour_id or hair_colour_id")]
    public void Any_ors_only_the_columns_asked_for(string question, string? via)
    {
        var (where, errors) = Compile(fromColour: true, question, via, any: true);

        errors.Should().BeEmpty();
        Joins(where!).Should().Equal("eye_colour_id=id", "hair_colour_id=id");
    }

    [Fact]
    public void Via_written_as_a_list_is_read()
    {
        var (where, errors) = Compile(fromColour: true, "", via: new[] { "eye_colour_id", "hair_colour_id" }, any: true);

        errors.Should().BeEmpty();
        Joins(where!).Should().Equal("eye_colour_id=id", "hair_colour_id=id");
    }

    [Fact]
    public void Any_naming_no_column_still_ors_all_of_them()
    {
        var (where, errors) = Compile(fromColour: true, "How many superheroes are blue somewhere?", any: true);

        errors.Should().BeEmpty();
        Joins(where!).Should().Equal("eye_colour_id=id", "hair_colour_id=id", "skin_colour_id=id");
    }

    [Fact]
    public void Two_columns_without_any_is_an_error_not_an_or()
    {
        var (where, errors) = Compile(fromColour: true, "How many superheroes have blue eyes or blue hair?", via: "eye_colour_id, hair_colour_id");

        where.Should().BeNull();
        errors.Should().ContainSingle().Which.Should().Contain("\"any\": true");
    }
}
