using FluentAssertions;
using Valuepulse.Backend.Agents.Tools.Helpers;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests
{
    public class MetricViewsParseTests
    {
        [Fact]
        public void Parses_a_BigLake_join_whose_project_id_has_hyphens()
        {
            var p = MetricViews.Parse("LEFT JOIN braided-haiku-462121-i1.vp_decisioniq.airline_ops.airport ON braided-haiku-462121-i1.vp_decisioniq.airline_ops.flight.origin = braided-haiku-462121-i1.vp_decisioniq.airline_ops.airport.iata_code");
            p.Should().NotBeNull();
            p!.Value.target.Should().Be("braided-haiku-462121-i1.vp_decisioniq.airline_ops.airport");
            p.Value.baseTable.Should().Be("braided-haiku-462121-i1.vp_decisioniq.airline_ops.flight");
            p.Value.baseCol.Should().Be("origin");
            p.Value.targetCol.Should().Be("iata_code");
        }

        [Fact]
        public void Qualifies_BigQuery_columns_by_table_name()
        {
            MetricViews.Ref("braided-haiku-462121-i1.vp_decisioniq.airline_ops.flight").Should().Be("flight");
            MetricViews.Ref("cat.sch.flight").Should().Be("cat.sch.flight");
        }

        [Fact]
        public void Still_parses_a_three_part_join()
        {
            var p = MetricViews.Parse("LEFT JOIN cat.sch.airport ON cat.sch.flight.dest = cat.sch.airport.iata_code");
            p!.Value.baseCol.Should().Be("dest");
        }
    }
}
