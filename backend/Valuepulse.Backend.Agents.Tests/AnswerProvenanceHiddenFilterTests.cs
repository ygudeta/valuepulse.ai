using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>A query can filter outside its WHERE; the list of filters must then not claim to be the whole story.</summary>
    public class AnswerProvenanceHiddenFilterTests
    {
        [Theory]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin AND a.state = 'TX'")]
        [InlineData("SELECT COUNT(*) FROM flights f LEFT JOIN airports a ON a.code = f.origin AND f.cancelled = 1 WHERE f.year = 2025")]
        [InlineData("SELECT origin, COUNT(*) FROM flights GROUP BY origin HAVING COUNT(*) > 100")]
        [InlineData("SELECT COUNT(*) FROM flights_2024 UNION ALL SELECT COUNT(*) FROM flights_2025")]
        [InlineData("SELECT COUNT(*) FROM flights WHERE year = 2025 EXCEPT SELECT COUNT(*) FROM diverted")]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON (a.code = f.origin) AND a.state = 'TX'")]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON (a.code = f.origin) OR a.hub = f.dest")]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin AND a.rate = 1.5")]
        [InlineData("SELECT origin, COUNT(*) FROM flights GROUP BY origin, day QUALIFY ROW_NUMBER() OVER (ORDER BY day) = 1")]
        public void A_condition_outside_the_where_makes_the_filters_incomplete(string sql)
        {
            AnswerProvenanceBuilder.Filters(sql).Known.Should().BeFalse();
        }

        [Theory]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON a.code = f.origin")]
        [InlineData("SELECT COUNT(*) FROM flights f JOIN airports a ON (a.code = f.origin AND a.year = f.year) WHERE f.year = 2025")]
        [InlineData("SELECT COUNT(*) FROM flights f INNER JOIN \"airports\" a ON \"a\".\"code\" = f.origin GROUP BY a.state")]
        [InlineData("SELECT COUNT(*) FROM flights WHERE note = 'having a union on board'")]
        public void A_join_on_matching_columns_is_not_a_filter(string sql)
        {
            AnswerProvenanceBuilder.Filters(sql).Known.Should().BeTrue();
        }
    }
}
