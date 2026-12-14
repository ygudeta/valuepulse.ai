using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// MCP ask: "How many superheroes have blue eyes?" answered 239 (PulseIQ: 234) because superhero.skin_colour_id, hair_colour_id and
/// eye_colour_id all reference colour.id and the investigation joined through every pair, ORed together.
/// </summary>
public class OntologyRolePlayingJoinTests
{
    private static List<(string LeftCol, string RightCol)> SuperheroColourPairs() => new()
    {
        ("skin_colour_id", "id"), ("hair_colour_id", "id"), ("eye_colour_id", "id"),
    };

    [Fact]
    public void Blue_eyes_joins_on_eye_colour_only()
    {
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(SuperheroColourPairs(), "HAS_EYE_COLOUR  ", any: false);
        error.Should().BeNull();
        pairs.Should().Equal(("eye_colour_id", "id"));
    }

    [Theory]
    [InlineData("HAS_HAIR_COLOUR", "hair_colour_id")]
    [InlineData("HAS_SKIN_COLOUR", "skin_colour_id")]
    public void Hair_and_skin_each_keep_their_own_column(string verb, string column)
    {
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(SuperheroColourPairs(), verb, any: false);
        error.Should().BeNull();
        pairs.Should().Equal((column, "id"));
    }

    [Fact]
    public void Role_columns_on_the_other_side_are_narrowed_too()
    {
        // Colour -> Superhero: the colour id is shared, the superhero columns differ
        var reversed = SuperheroColourPairs().Select(p => (p.RightCol, p.LeftCol)).ToList();
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(reversed, "HAS_EYE_COLOUR", any: false);
        error.Should().BeNull();
        pairs.Should().Equal(("id", "eye_colour_id"));
    }

    [Fact]
    public void Several_columns_and_no_matching_verb_is_an_error_naming_them_not_an_or()
    {
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(SuperheroColourPairs(), "HAS_COLOUR", any: false);
        error.Should().Contain("skin_colour_id").And.Contain("hair_colour_id").And.Contain("eye_colour_id");
        pairs.Should().HaveCount(3); // untouched: the caller refuses to compile, nothing runs
    }

    [Fact]
    public void The_explicit_any_flag_keeps_the_or()
    {
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(SuperheroColourPairs(), "HAS_COLOUR", any: true);
        error.Should().BeNull();
        pairs.Should().HaveCount(3);
    }

    [Fact]
    public void A_single_foreign_key_is_unchanged()
    {
        var one = new List<(string LeftCol, string RightCol)> { ("publisher_id", "id") };
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(one, "PUBLISHED_BY", any: false);
        error.Should().BeNull();
        pairs.Should().Equal(one);
    }

    [Fact]
    public void A_composite_key_is_not_treated_as_role_playing()
    {
        var composite = new List<(string LeftCol, string RightCol)> { ("order_id", "order_id"), ("line_no", "line_no") };
        var (pairs, error) = OntologyGraphExplorerService.NarrowRolePairs(composite, "HAS_LINE", any: false);
        error.Should().BeNull();
        pairs.Should().Equal(composite);
    }
}
