using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests
{
    public class AnswerProvenanceRowCountTests
    {
        private static AnswerProvenanceDto Build(string sql) =>
            AnswerProvenanceBuilder.Build(sql, "P", new[] { "flight" }, Array.Empty<ProvenanceMetricDto>(), 1, 3066, null, null, null, Array.Empty<string>());

        [Fact]
        public void A_count_of_the_tables_id_column_says_what_it_counted_without_a_key_in_the_metadata()
        {
            var p = Build("SELECT COUNT(flight_id) AS n FROM `p`.`d`.`flight` WHERE cancelled = 1");
            p.RowCount.Should().Be(3066);
            p.RowCountLabel.Should().Be("non-null flight_id values");
        }

        [Theory]
        [InlineData("SELECT COUNT(tail_number) FROM flight")]
        [InlineData("SELECT COUNT(f.flight_id) FROM flight f JOIN airport a ON a.id = f.origin")]
        [InlineData("SELECT SUM(flight_id) FROM flight")]
        public void No_row_count_is_claimed_for_other_columns_joins_or_sums(string sql)
        {
            Build(sql).RowCount.Should().BeNull();
        }
    }
}
