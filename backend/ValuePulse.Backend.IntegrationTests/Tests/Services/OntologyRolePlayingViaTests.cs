using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A generic HAS_COLOUR edge joins superhero to colour through three columns; the plan's via names the one meant.</summary>
public class OntologyRolePlayingViaTests
{
    [Theory]
    [InlineData("eye_colour_id")]
    [InlineData("eye colour")]
    public void The_plans_via_can_name_the_linking_column(string via)
    {
        var pairs = new List<(string LeftCol, string RightCol)> { ("skin_colour_id", "id"), ("hair_colour_id", "id"), ("eye_colour_id", "id") };
        var (narrowed, error) = OntologyGraphExplorerService.NarrowRolePairs(pairs, via, any: false);
        error.Should().BeNull();
        narrowed.Should().Equal(("eye_colour_id", "id"));
    }
}
