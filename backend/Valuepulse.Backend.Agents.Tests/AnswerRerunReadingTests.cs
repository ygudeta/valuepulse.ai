using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>
    /// The reader picks the other reading of a ranking ("Which did you mean?" → "Number of rows"): the server rebuilds the
    /// answer's SQL for that reading from the SQL it kept, and the rebuilt query must pass the same checks as the answer
    /// itself (product tables only, no protected column) so the rerun runs and comes back headed by what it now holds.
    /// The SQL is the one PulseIQ generated for "Which 5 publishers have the highest total superhero weight?".
    /// </summary>
    public class AnswerRerunReadingTests
    {
        private const string Generated =
            "SELECT p.publisher_name, SUM(s.weight_kg) AS total_weight_kg FROM superhero s JOIN publisher p ON s.publisher_id = p.id " +
            "GROUP BY p.id, p.publisher_name ORDER BY total_weight_kg DESC, p.id ASC LIMIT 5";

        private static readonly IReadOnlyDictionary<string, IReadOnlyCollection<string>> Product = new Dictionary<string, IReadOnlyCollection<string>>
        {
            ["superhero"] = Array.Empty<string>(),
            ["publisher"] = new[] { "contact_email" },
        };

        private static readonly TimeSpan Budget = TimeSpan.FromSeconds(3);

        private static Task<ReadingsResult?> Readings() =>
            AnswerAssumptions.ReadingsAsync(Generated, (q, _) =>
                Task.FromResult<string?[]?>(q.Contains("COUNT(*)") ? new[] { "Marvel Comics", "387" } : new[] { null, "99000083" }), Budget);

        [Fact]
        public async Task The_card_offers_two_readings_and_the_other_one_has_a_key_the_server_knows()
        {
            var r = await Readings();
            r!.Ask.Should().BeTrue();
            r.Readings.Select(x => x.Key).Should().Equal(AnswerAssumptions.Current, "count_rows");
            r.Readings.Select(x => x.Label).Should().Equal("Total of weight kg", "Number of rows");
        }

        [Fact]
        public async Task Choosing_the_other_reading_rebuilds_on_the_server_the_query_the_card_probed()
        {
            var other = (await Readings())!.Readings.Single(x => !x.Current);
            var (sql, label) = AnswerAssumptions.SqlForReading(Generated, other.Key);
            sql.Should().Be(other.Sql, "the rerun runs exactly the reading the card showed");
            label.Should().Be("Number of rows");
            sql.Should().Contain("COUNT(*) AS total_weight_kg").And.Contain("ORDER BY total_weight_kg DESC, p.id ASC LIMIT 5").And.NotContain("SUM(");
        }

        [Fact]
        public void The_rebuilt_query_passes_the_same_access_rule_as_the_answer()
        {
            AnswerProvenanceBuilder.MayShowQuery(Generated, Product).Should().BeTrue();
            var (sql, _) = AnswerAssumptions.SqlForReading(Generated, "count_rows");
            // COUNT(*) is not a wildcard read of the protected column
            AnswerProvenanceBuilder.MayShowQuery(sql, Product).Should().BeTrue();
            // and still refused when the product does not hold one of its tables (fail closed)
            AnswerProvenanceBuilder.MayShowQuery(sql, new Dictionary<string, IReadOnlyCollection<string>> { ["superhero"] = Array.Empty<string>() }).Should().BeFalse();
        }

        [Fact]
        public void A_reading_key_the_server_does_not_offer_builds_nothing()
        {
            AnswerAssumptions.SqlForReading(Generated, "count_distinct").Sql.Should().BeNull("a sum has no distinct reading");
            AnswerAssumptions.SqlForReading(Generated, "DROP TABLE superhero").Sql.Should().BeNull();
            AnswerAssumptions.SqlForReading(Generated, null).Sql.Should().BeNull();
            AnswerAssumptions.SqlForReading("not sql", "count_rows").Sql.Should().BeNull();
        }

        [Fact]
        public void The_rerun_heads_the_measure_by_the_reading_not_by_the_old_alias()
        {
            var (sql, label) = AnswerAssumptions.SqlForReading(Generated, "count_rows");
            AnswerAssumptions.ReadingColumns(sql, label, new[] { "publisher_name", "total_weight_kg" })
                .Should().Equal("publisher_name", "Number of rows");
            AnswerAssumptions.ReadingColumns(sql, null, new[] { "publisher_name", "total_weight_kg" })
                .Should().Equal("publisher_name", "total_weight_kg");
            AnswerAssumptions.ReadingColumns("not sql", label, new[] { "a" }).Should().Equal("a");
        }

        [Fact]
        public async Task A_top_five_ranking_over_a_lookup_join_has_no_second_method_so_no_badge()
        {
            // grouped with a LIMIT: the shown parts are not every group, so they can't be added up against the total; the
            // join is to the publisher lookup (superhero.publisher_id), which can't repeat heroes; a grouped number is no plain total
            var asked = new List<string>();
            var r = await AnswerCheck.RunAsync(Generated, (q, _) => { asked.Add(q); return Task.FromResult<double?[]?>(new double?[] { 1 }); }, Budget);
            r.Status.Should().Be("none");
            asked.Should().BeEmpty();
        }
    }
}
