using FluentAssertions;
using Valuepulse.Backend.Agents.Tools.Helpers;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests
{
    public class GeoWidgetsClauseTests
    {
        [Fact]
        public void Finds_the_route_map_clause_of_a_multi_tab_request()
        {
            var msg = "An Overview tab with flights. Then detail tabs: Airports (a map of airports by average departure delay, the worst 10 airports), Network (a map of the 50 busiest routes drawn as arcs from origin to destination, coloured by average arrival delay, and flights by airline), and Aircraft.";
            var c = GeoWidgets.PathClause(msg);
            c.Should().Contain("50 busiest routes").And.Contain("coloured by average arrival delay").And.NotContain("worst 10");
        }
    }
}
